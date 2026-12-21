using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace HQ;

internal sealed record AzureSubscription(Guid Id, string Name);

internal readonly record struct AzureMoney(decimal Amount, string Currency)
{
    public override string ToString() => Currency == "USD"
        ? Amount.ToString("C2", CultureInfo.GetCultureInfo("en-US"))
        : FormattableString.Invariant($"{Currency} {Amount:N2}");
}

internal sealed record AzureStatement(DateOnly Month, AzureMoney? Current, decimal?[] Daily, AzureMoney? Previous, bool Invoiced);

// The query is scoped to one subscription and spans two UTC calendar months.
// Keep monetary values in the currency supplied by Azure throughout.
internal sealed class AzureBilling(HttpClient client, string token)
{
    const string Root = "https://management.azure.com";

    async IAsyncEnumerable<JsonElement> Pages(string url, object? query,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        var first = new Uri(Root + url);
        var next = first;
        for (int page = 0; page < 100; page++)
        {
            if (next.Scheme != "https" || !next.IsDefaultPort || next.Host != first.Host ||
                !next.AbsolutePath.Equals(first.AbsolutePath, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Unexpected Azure continuation.");
            using var request = new HttpRequestMessage(query == null ? HttpMethod.Get : HttpMethod.Post, next);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            if (query != null) request.Content = JsonContent.Create(query);
            using var response = await client.SendAsync(request, ct).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            if (response.StatusCode == HttpStatusCode.NoContent) yield break;
            var data = await response.Content.ReadFromJsonAsync<JsonElement>(ct).ConfigureAwait(false);
            if (query != null) data = data.GetProperty("properties");
            yield return data;
            if (Value(data, "nextLink") is not { Length: > 0 } link) yield break;
            next = new Uri(first, link);
        }
        throw new InvalidDataException("Too many Azure result pages.");
    }

    static string? Value(JsonElement e, string key) =>
        e.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    public async Task<AzureSubscription[]> Subscriptions(CancellationToken ct)
    {
        var list = new List<AzureSubscription>();
        await foreach (var page in Pages("/subscriptions?api-version=2022-12-01", null, ct))
            foreach (var item in page.GetProperty("value").EnumerateArray())
                if (Value(item, "state") == "Enabled" && Guid.TryParse(Value(item, "subscriptionId"), out var id))
                    list.Add(new(id, Value(item, "displayName") ?? id.ToString()));
        return list.DistinctBy(s => s.Id).OrderBy(s => s.Name).ToArray();
    }

    public async Task<AzureStatement> Read(Guid subscription, DateOnly today, CancellationToken ct)
    {
        var month = today.AddDays(1 - today.Day);
        var previous = month.AddMonths(-1);
        var query = new
        {
            type = "ActualCost", timeframe = "Custom",
            timePeriod = new
            {
                from = previous.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "T00:00:00Z",
                to = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "T23:59:59Z"
            },
            dataset = new
            {
                granularity = "Daily",
                aggregation = new { totalCost = new { name = "PreTaxCost", function = "Sum" } }
            }
        };
        string url = $"/subscriptions/{subscription:D}/providers/Microsoft.CostManagement/query?api-version=2025-03-01";
        decimal?[] daily = new decimal?[DateTime.DaysInMonth(month.Year, month.Month)];
        AzureMoney? current = null, prior = null;
        await foreach (var page in Pages(url, query, ct))
        {
            var columns = page.GetProperty("columns").EnumerateArray().Select(c => Value(c, "name")).ToArray();
            int date = Array.IndexOf(columns, "UsageDate"), currency = Array.IndexOf(columns, "Currency");
            int cost = Array.FindIndex(columns, c => c is "PreTaxCost" or "Cost" or "totalCost");
            foreach (var row in page.GetProperty("rows").EnumerateArray())
            {
                if (date < 0 || currency < 0 || cost < 0 ||
                    !DateOnly.TryParseExact(row[date].ToString(), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
                    throw new InvalidDataException("Unexpected Azure cost columns.");
                if (day < previous || day > today) continue;
                var amount = row[cost].GetDecimal();
                var unit = row[currency].GetString();
                if (day < month) prior = Add(prior, amount, unit);
                else
                {
                    current = Add(current, amount, unit);
                    daily[day.Day - 1] = (daily[day.Day - 1] ?? 0) + amount;
                }
            }
        }
        AzureMoney? bill = null;
        try { bill = await Invoice(subscription, previous, today, ct); }
        catch (Exception e) when (!ct.IsCancellationRequested && e is HttpRequestException or TaskCanceledException
            or JsonException or InvalidDataException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            // Billing access is separate from Cost Management. Keep the cost comparison usable.
        }
        return new(month, current, daily, bill ?? prior, bill.HasValue);
    }

    static AzureMoney Add(AzureMoney? sum, decimal value, string? currency)
    {
        if (currency is not { Length: 3 } || currency.Any(c => c is < 'A' or > 'Z') ||
            (sum.HasValue && sum.Value.Currency != currency))
            throw new InvalidDataException("Inconsistent Azure billing currency.");
        return new((sum?.Amount ?? 0) + value, currency);
    }

    async Task<AzureMoney?> Invoice(Guid subscription, DateOnly previous, DateOnly today, CancellationToken ct)
    {
        string url = $"/providers/Microsoft.Billing/billingAccounts/default/billingSubscriptions/{subscription:D}/invoices" +
            FormattableString.Invariant($"?api-version=2024-04-01&periodStartDate={previous:yyyy-MM-dd}&periodEndDate={today:yyyy-MM-dd}");
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        AzureMoney? total = null;
        await foreach (var page in Pages(url, null, ct))
        foreach (var item in page.GetProperty("value").EnumerateArray())
        {
            var p = item.GetProperty("properties");
            if (Value(p, "status") is "Void" or "Draft" || Value(p, "documentType") is "CreditNote" or "VoidNote" ||
                (Value(p, "subscriptionId") is string id && (!Guid.TryParse(id, out var sub) || sub != subscription)) ||
                !DateTimeOffset.TryParse(Value(p, "invoicePeriodEndDate"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var end) ||
                end.Year != previous.Year || end.Month != previous.Month) continue;
            if (Value(item, "id") is string key && !seen.Add(key)) continue;
            // A paid invoice can have zero outstanding balance. Never use amountDue.
            if (!p.TryGetProperty("totalAmount", out var money) || money.ValueKind != JsonValueKind.Object)
                money = p.GetProperty("billedAmount");
            total = Add(total, money.GetProperty("value").GetDecimal(), Value(money, "currency"));
        }
        return total;
    }
}
