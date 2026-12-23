using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HQ;

internal record Contribution(DateOnly Day, int Count);
internal record Account(string Name, string[] Repositories, Contribution[] Calendar);
internal record Build(string Repo, long Id, string Workflow, string Branch, string Status, DateTimeOffset Created)
{
    public bool Building => Status == "in_progress";
    public bool Active => Status is "in_progress" or "queued" or "waiting" or "pending" or "requested";
    public bool Failed => Status is "failure" or "timed_out";
    public string Label => Status switch
    {
        "success" => "Passed",
        "in_progress" => "Building",
        "failure" => "Failed",
        "cancelled" => "Canceled",
        "timed_out" => "Timeout",
        "action_required" => "Action",
        "skipped" => "Skipped",
        "neutral" => "Neutral",
        "queued" or "pending" or "requested" => "Queued",
        "waiting" => "Waiting",
        _ => "Stopped"
    };
    public Uri Link => new($"https://github.com/{Repo}/actions/runs/{Id}");
}
internal record BuildMonitor(Account User, Build[] Runs, bool Partial);

internal sealed partial class GitHub
{
    internal const int CalendarWeeks = 12;
    // Include the current (possibly partial) week as the rightmost column.
    internal static DateOnly CalendarStart(DateOnly latest) =>
        latest.AddDays(-(int)latest.DayOfWeek - 7 * (CalendarWeeks - 1));

    const string Query = "query { viewer { login repositories(first: 6, ownerAffiliations:[OWNER], orderBy:{field:PUSHED_AT,direction:DESC}, isArchived:false) { nodes { nameWithOwner } } contributionsCollection { contributionCalendar { weeks { contributionDays { date contributionCount } } } } } }";
    static readonly Regex Repository = new(@"^[a-z0-9][a-z0-9-]{0,38}/[a-z0-9_.-]{1,100}\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    internal static bool Valid(string path) => Repository.IsMatch(path) && path.Split('/')[1] is not ("." or "..");
    Account? _account;
    DateTimeOffset _nextCalendar;

    static string Executable()
    {
        var directories = new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "GitHub CLI"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","GitHub CLI") }
            .Concat((Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator));
        foreach (string dir in directories)
        {
            if (!Path.IsPathFullyQualified(dir)) continue;
            string exe = Path.Combine(dir, "gh.exe");
            if (File.Exists(exe)) return exe;
        }
        throw new FileNotFoundException("GitHub CLI");
    }

    static async Task<string> Fetch(string exe, CancellationToken token, params string[] args)
    {
        var start = new ProcessStartInfo(exe)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            WorkingDirectory = AppContext.BaseDirectory
        };
        start.Environment["GH_PROMPT_DISABLED"] = "1";
        start.Environment["GH_NO_UPDATE_NOTIFIER"] = "1";
        foreach (string arg in new[] { "api", "--hostname", "github.com" }.Concat(args)) start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new IOException();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(16));
        try
        {
            var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token);
            string result = await stdout, error = await stderr;
            if (process.ExitCode == 0) return result;
            if (error.Contains("auth login", StringComparison.OrdinalIgnoreCase) || error.Contains("HTTP 401"))
                throw new UnauthorizedAccessException();
            throw new IOException();
        }
        finally { try { if (!process.HasExited) process.Kill(); } catch (InvalidOperationException) { } }
    }

    internal static Account ParseAccount(string body)
    {
        using var doc = JsonDocument.Parse(body);
        var viewer = doc.RootElement.GetProperty("data").GetProperty("viewer");
        var names = viewer.GetProperty("repositories").GetProperty("nodes").EnumerateArray()
            .Select(r => r.GetProperty("nameWithOwner").GetString() ?? "").Where(Valid).Distinct().ToArray();
        var history = viewer.GetProperty("contributionsCollection").GetProperty("contributionCalendar")
            .GetProperty("weeks").EnumerateArray().SelectMany(w => w.GetProperty("contributionDays").EnumerateArray())
            .Select(d => new Contribution(d.GetProperty("date").Deserialize<DateOnly>(), d.GetProperty("contributionCount").GetInt32()))
            .OrderBy(d => d.Day).ToArray();
        return new(viewer.GetProperty("login").GetString() ?? "", names, history);
    }
    internal static Build[] ParseRuns(string repo, string body)
    {
        if (!Valid(repo)) throw new ArgumentException(nameof(repo));
        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.GetProperty("workflow_runs").EnumerateArray().Select(r =>
        {
            string Field(string k) => r.TryGetProperty(k, out var prop) ? prop.GetString() ?? "" : "";
            return new Build(repo, r.GetProperty("id").GetInt64(), Field("name"), Field("head_branch"),
                Field("status") == "completed" ? Field("conclusion") : Field("status"), r.GetProperty("created_at").GetDateTimeOffset());
        }).ToArray();
    }
    // A newer queued run can share its branch with the build still in progress.
    internal static Build[] Latest(IEnumerable<Build> builds) => builds.OrderByDescending(b => b.Building)
        .ThenByDescending(b => b.Created).DistinctBy(b => (b.Repo, b.Workflow, b.Branch))
        .OrderByDescending(b => b.Building).ThenByDescending(b => b.Active).Take(6).ToArray();

    // Only play a result for a transition observed on the same run. A missing run
    // (or a repository disappearing from the list) tells us nothing about its result.
    internal static Build? Finished(Build[] previous, Build[] current)
    {
        if (current.Any(b => b.Building)) return null;
        return current.Where(b => b.Failed || b.Status == "success")
            .Where(b => previous.Any(old => old.Building && old.Repo == b.Repo && old.Id == b.Id))
            .OrderByDescending(b => b.Failed).FirstOrDefault();
    }

    public async Task<BuildMonitor> Read(string pinned, CancellationToken token)
    {
        string exe = Executable();
        if (_account == null || DateTimeOffset.UtcNow >= _nextCalendar)
        {
            _account = ParseAccount(await Fetch(exe, token, "graphql", "-f", "query=" + Query));
            _nextCalendar = DateTimeOffset.UtcNow.AddMinutes(10);
        }
        var repos = string.IsNullOrEmpty(pinned) ? _account.Repositories :
            Valid(pinned) ? new[] { pinned } : throw new ArgumentException(nameof(pinned));
        var builds = new List<Build>();
        int missed = 0;
        foreach (string repo in repos)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var data = await Fetch(exe, token, $"repos/{repo}/actions/runs?per_page=6", "--jq",
                    "{workflow_runs:[.workflow_runs[]|{name,id,head_branch,status,conclusion,created_at}]}");
                builds.AddRange(ParseRuns(repo, data));
            }
            catch (IOException) { missed++; }
        }
        return new(_account, Latest(builds), missed > 0);
    }
}
