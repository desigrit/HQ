using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace HQ;

internal sealed record AzureDirectory(Guid Id, string Name);
internal sealed record AzureSubscription(Guid Id, string Name, string State = "Enabled", AzureDirectory? Directory = null)
{
    public string Label => State == "Enabled" ? Name : $"{Name} ({(State == "PastDue" ? "Past due" : State)})";
}

internal sealed record AzureDiscovery(AzureSubscription[] Subscriptions, AzureDirectory[] NeedsSignIn, bool Partial);

internal readonly record struct AzureMoney(decimal Amount, string Currency)
{
    public override string ToString() => Currency == "USD"
        ? Amount.ToString("C2", CultureInfo.GetCultureInfo("en-US"))
        : FormattableString.Invariant($"{Currency} {Amount:N2}");
}

internal sealed record AzureProject(string Name, decimal[] Daily);
internal sealed record AzureStatement(DateOnly Month, AzureMoney? Current, decimal?[] Daily, AzureMoney? Previous, bool Invoiced)
{
    public AzureProject[] Projects { get; init; } = [];
}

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
            ct.ThrowIfCancellationRequested();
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
                if (Value(item, "state") is "Enabled" or "Warned" or "PastDue" or "Disabled" &&
                    Guid.TryParse(Value(item, "subscriptionId"), out var id) && id != Guid.Empty)
                    list.Add(new(id, Value(item, "displayName") ?? id.ToString(), Value(item, "state")!));
        return list.DistinctBy(s => s.Id).OrderBy(s => s.Name).ToArray();
    }

    // Personal Microsoft accounts can sign in to a directory that owns no
    // Azure resources. Each Azure directory requires its own ARM access token.
    public async Task<AzureDiscovery> Discover(Guid home,
        Func<Guid, CancellationToken, Task<AzureBilling?>> openDirectory, CancellationToken ct)
    {
        var tenants = new Dictionary<Guid, AzureDirectory> { [home] = new(home, "Sign-in directory") };
        bool partial = false;
        try
        {
            await foreach (var page in Pages("/tenants?api-version=2022-12-01", null, ct))
            foreach (var item in page.GetProperty("value").EnumerateArray())
            {
                if (!Guid.TryParse(Value(item, "tenantId"), out var id) || id == Guid.Empty) continue;
                tenants[id] = new(id, Value(item, "displayName") ?? Value(item, "defaultDomain") ?? id.ToString());
            }
        }
        catch (Exception e) when (!ct.IsCancellationRequested && e is HttpRequestException or TaskCanceledException)
        {
            partial = true;
        }

        using var limit = new SemaphoreSlim(3);
        async Task<(AzureSubscription[] Found, AzureDirectory? Login, bool Failed)> Search(AzureDirectory tenant)
        {
            await limit.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var api = tenant.Id == home ? this : await openDirectory(tenant.Id, ct).ConfigureAwait(false);
                if (api == null) return ([], tenant, false);
                var subs = await api.Subscriptions(ct).ConfigureAwait(false);
                return (subs.Select(s => s with { Directory = tenant }).ToArray(), null, false);
            }
            catch (HttpRequestException e) when (e.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                return ([], tenant, false);
            }
            catch (Exception e) when (!ct.IsCancellationRequested && e is HttpRequestException or TaskCanceledException)
            {
                return ([], null, true);
            }
            finally { limit.Release(); }
        }
        var results = await Task.WhenAll(tenants.Values.Select(Search)).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        return new(results.SelectMany(r => r.Found).DistinctBy(s => s.Id).OrderBy(s => s.State != "Enabled")
                .ThenBy(s => s.Name).ToArray(),
            results.Select(r => r.Login).OfType<AzureDirectory>().ToArray(), partial || results.Any(r => r.Failed));
    }

    public async Task<AzureStatement> Read(Guid subscription, DateOnly today, CancellationToken ct)
    {
        var month = today.AddDays(1 - today.Day);
        var previous = month.AddMonths(-1);
        var groups = new[] { new { type = "Dimension", name = "ResourceGroup" }, new { type = "TagKey", name = "Project" } };
        AzureStatement costs;
        // Some subscriptions do not expose tags or the requested dimension.
        // Each attempt starts fresh, even if a later page failed.
        for (int count = groups.Length; ; count--)
        {
            try { costs = await Usage(subscription, today, month, previous, groups.Take(count).ToArray(), ct); break; }
            catch (HttpRequestException e) when (count > 0 && e.StatusCode == HttpStatusCode.BadRequest) { }
        }
        AzureMoney? bill = null;
        try { bill = await Invoice(subscription, previous, today, ct); }
        catch (Exception e) when (!ct.IsCancellationRequested && e is HttpRequestException or TaskCanceledException
            or JsonException or InvalidDataException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            // Billing access is separate from Cost Management. Keep the cost comparison usable.
        }
        return bill.HasValue ? costs with { Previous = bill, Invoiced = true } : costs;

    }

    async Task<AzureStatement> Usage(Guid subscription, DateOnly today, DateOnly month, DateOnly previous,
        object[] grouping, CancellationToken ct)
    {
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
                grouping,
                aggregation = new { totalCost = new { name = "PreTaxCost", function = "Sum" } }
            }
        };
        string url = $"/subscriptions/{subscription:D}/providers/Microsoft.CostManagement/query?api-version=2025-03-01";
        decimal?[] daily = new decimal?[DateTime.DaysInMonth(month.Year, month.Month)];
        var projects = new Dictionary<string, decimal[]>(StringComparer.OrdinalIgnoreCase);
        AzureMoney? current = null, prior = null;
        await foreach (var page in Pages(url, query, ct))
        {
            var columns = page.GetProperty("columns").EnumerateArray().Select(c => Value(c, "name")).ToArray();
            int date = Array.IndexOf(columns, "UsageDate"), currency = Array.IndexOf(columns, "Currency");
            int cost = Array.FindIndex(columns, c => c is "PreTaxCost" or "Cost" or "totalCost");
            int tag = Array.FindIndex(columns, c => c is "TagValue" or "Project");
            int group = Array.FindIndex(columns, c => c is "ResourceGroup" or "ResourceGroupName");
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
                    string? Field(int index) => index >= 0 && row[index].ValueKind == JsonValueKind.String
                        ? row[index].GetString()?.Trim() : null;
                    var name = Field(tag);
                    if (string.IsNullOrEmpty(name)) name = Field(group);
                    if (string.IsNullOrEmpty(name)) name = "Unassigned";
                    if (!projects.TryGetValue(name, out var series)) projects[name] = series = new decimal[daily.Length];
                    series[day.Day - 1] += amount;
                }
            }
        }
        return new(month, current, daily, prior, false)
        {
            Projects = projects.Where(p => p.Value.Any(v => v != 0))
                .OrderBy(p => Array.FindIndex(p.Value, v => v != 0))
                .ThenBy(p => p.Key, StringComparer.OrdinalIgnoreCase)
                .Select(p => new AzureProject(p.Key, p.Value)).ToArray()
        };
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
