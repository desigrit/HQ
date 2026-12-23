using System.Text.Json;

namespace HQ;

// GitHub's usage API combines public builds and plan discounts. A reading
// from Billing can reconcile earlier charges after a visibility change.
public sealed record GitHubCheckpoint(string Login, DateOnly Month, decimal Measured, decimal Used);

internal sealed record GitHubAllowance(string Login, DateOnly Month, decimal Limit, decimal Measured)
{
    internal double Remaining(GitHubCheckpoint? checkpoint)
    {
        decimal used = Measured;
        if (checkpoint != null && IsFor(checkpoint.Login, checkpoint.Month) &&
            checkpoint.Measured >= 0 && checkpoint.Used >= 0 && checkpoint.Used <= Limit)
            used = checkpoint.Used + (Measured - checkpoint.Measured);
        return (double)Math.Clamp(1 - used / Limit, 0, 1);
    }

    internal bool IsFor(string login, DateOnly day) =>
        Login.Equals(login, StringComparison.OrdinalIgnoreCase) && Month == day.AddDays(1 - day.Day);

    internal static GitHubAllowance Parse(string login, DateOnly day, decimal limit, string privateRepos, string body)
    {
        var owned = privateRepos.Split(['\r', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        using var report = JsonDocument.Parse(body);
        var month = day.AddDays(1 - day.Day);
        decimal used = 0;
        foreach (var item in report.RootElement.GetProperty("usageItems").EnumerateArray())
        {
            var product = item.GetProperty("product").GetString();
            var sku = item.GetProperty("sku").GetString() ?? "";
            bool sandbox = sku.Contains("sandbox", StringComparison.OrdinalIgnoreCase) &&
                (sku.Contains("compute", StringComparison.OrdinalIgnoreCase) || sku.Contains("memory", StringComparison.OrdinalIgnoreCase));
            if (!sandbox)
            {
                if (!string.Equals(product, "actions", StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(item.GetProperty("unitType").GetString(), "minutes", StringComparison.OrdinalIgnoreCase) ||
                    sku.Contains("self-hosted", StringComparison.OrdinalIgnoreCase)) continue;
                var name = item.GetProperty("repositoryName").GetString() ?? "";
                if (!name.Contains('/')) name = login + "/" + name;
                if (!owned.Contains(name)) continue;
            }
            var date = DateOnly.FromDateTime(item.GetProperty("date").GetDateTimeOffset().UtcDateTime);
            if (date < month || date > day) continue;
            used += item.GetProperty("grossAmount").GetDecimal();
        }
        return new(login, month, limit, Math.Max(0, used));
    }
}

internal sealed partial class GitHub
{
    internal static async Task<GitHubAllowance> ReadAllowance(CancellationToken token)
    {
        string exe = Executable();
        using var profile = JsonDocument.Parse(await Fetch(exe, token, "user", "--jq", "{login,plan:.plan.name}"));
        var login = profile.RootElement.GetProperty("login").GetString()!;
        decimal limit = profile.RootElement.GetProperty("plan").GetString() switch
        {
            "free" => 12m,
            "pro" => 18m,
            _ => throw new InvalidDataException("No supported personal plan")
        };
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var names = await Fetch(exe, token, "user/repos?affiliation=owner&visibility=private&per_page=100",
            "--paginate", "--jq", ".[].full_name");
        var report = await Fetch(exe, token,
            $"users/{login}/settings/billing/usage?year={today.Year}&month={today.Month}");
        return GitHubAllowance.Parse(login, today, limit, names, report);
    }
}
