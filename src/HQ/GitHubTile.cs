using Windows.UI.ViewManagement;

namespace HQ;

internal sealed partial class MainWindow
{
    readonly GitHub _git = new();
    readonly Grid _gitLayers = new();
    readonly UISettings _systemUi = new();
    BranchFlow? _branchFlow;
    readonly SemaphoreSlim _gitSignal = new(0, 1);
    BuildMonitor? _builds;
    string? _githubError;

    void SystemMotionChanged(UISettings sender, object args) => Post(() => GitHubTile());

    void StopBranchFlow()
    {
        _branchFlow?.Dispose();
        _branchFlow = null;
    }

    async Task GitHubRead()
    {
        if (!Tiles[Layout.GitHub].Enabled) return;
        string repo = _prefs.GitHubRepo;
        BuildMonitor? result = null;
        string? error = null;
        try { result = await Task.Run(() => _git.Read(repo, Lifetime), Lifetime); }
        catch (FileNotFoundException) { error = "Install GitHub CLI to see builds and contributions."; }
        catch (UnauthorizedAccessException) { error = "Sign in with gh auth login to see your GitHub activity."; }
        catch (Exception) { error = "GitHub is unavailable. Check your connection."; }
        if (_closed || repo != _prefs.GitHubRepo || !Tiles[Layout.GitHub].Enabled) return;
        ApplyBuilds(result, error);
    }

    void ApplyBuilds(BuildMonitor? result, string? error)
    {
        if (result != null && _builds != null && _githubError == error &&
            result.User == _builds.User && result.Partial == _builds.Partial && result.Runs.SequenceEqual(_builds.Runs)) return;
        var finished = _branchFlow != null && _builds != null && result != null
            ? GitHub.Finished(_builds.Runs, result.Runs) : null;
        _githubError = error;
        if (result != null || error?.StartsWith("Sign in") == true) _builds = result;
        GitHubTile(finished);
    }

    async Task OpenBuild(Build run)
    {
        if (App.Testing) return;
        try { if (await Launcher.LaunchUriAsync(run.Link)) return; }
        catch { }
        CardNotice(Layout.GitHub, "Could not open GitHub.");
    }

    void GitHubTile(Build? finished = null)
    {
        var c = _panels[Layout.GitHub]; c.Children.Clear();
        if (!_boxes.TryGetValue(Layout.GitHub, out var b)) { StopBranchFlow(); return; }
        bool slim = b.Width < 430;
        double margin = slim ? 18 : 24, w = b.Width - 2 * margin;
        c.Heading(Mark.Branch, "GitHub", b.Width, b.Width * .48);
        if (_builds == null)
        {
            StopBranchFlow();
            var text = c.Label(_githubError ?? "Loading activity…", margin, b.Height / 2 - 48, w, 76,
                slim ? 18 : 21, Muted, false, TextAlignment.Center);
            text.TextWrapping = TextWrapping.Wrap;
            if (_githubError != null)
                c.At(Btn("Retry", () => { _githubError = null; GitHubTile(); Wake(_gitSignal); }, size: 19),
                    (b.Width - 120) / 2, b.Height / 2 + 38, 120, 50);
            return;
        }
        var data = _builds;
        string account = _githubError != null ? "Offline" : data.Partial && data.Runs.Length > 0 ? "Partial data" : "@" + data.User.Name;
        c.Label(account, b.Width * .5, 13, b.Width * .5 - 24, 40, slim ? 16 : 18, Muted, false, TextAlignment.Right);
        int count = Math.Clamp((b.Height - 165) / 54, 1, 6);
        int rows = Math.Max(1, Math.Min(count, data.Runs.Length));
        double rowH = Math.Clamp((b.Height - 176d) / rows, 46, 54);
        double top = 57;
        bool animate = Motion && (App.Testing || _systemUi.AnimationsEnabled) && _draft == null &&
            AppWindow.IsVisible && _githubError == null;
        if (animate && (data.Runs.Any(run => run.Building) || finished != null))
        {
            _branchFlow ??= new BranchFlow(_gitLayers, StopBranchFlow);
            int index = finished == null ? 0 : Array.IndexOf(data.Runs, finished);
            _branchFlow.Update(b, rows, rowH, Dark, finished, index < rows ? index : 0);
        }
        else StopBranchFlow();
        if (data.Runs.Length == 0)
        {
            var hint = c.Label(data.Partial ? "Check repository access in Settings" : "No recent builds",
                margin, top, w, rowH, 18, Muted);
            hint.TextWrapping = TextWrapping.Wrap;
        }
        for (int i = 0; i < Math.Min(rows, data.Runs.Length); i++)
        {
            var run = data.Runs[i];
            string color = run.Active ? MemoryColor : run.Status == "success" ? Teal :
                run.Failed ? (Dark ? "FF9B84" : Orange) : Muted;
            string glyph = run.Active ? "\uE823" : run.Status == "success" ? "\uE73E" :
                run.Status == "failure" ? "\uE711" : "\uE946";
            string project = run.Repo.Split('/')[1];
            string description = $"{run.Repo}, {run.Workflow}, {run.Branch}, {run.Label}";
            var btn = c.At(Btn(description, () => _ = OpenBuild(run), bg: Clear), margin - 8, top + i * rowH, w + 16, rowH);
            btn.CornerRadius = new(14);
            var line = new Canvas { Width = w + 16, Height = rowH };
            double right = slim ? 86 : 103;
            if (animate && run.Building)
                line.At(Art(new MotionArt.Building { Color_FFFFFF = Brush(color).Color }, 20, 20, true), 8, (rowH - 20)/2, 20, 20);
            else
            {
                var icon = line.At(Icon(glyph, slim ? 17 : 19, color), 6, 0, 24, rowH);
                if (animate && run == finished) Animate(icon, "Opacity", 0, 1, 320);
            }
            line.Label(project, 40, 0, w - right - 34, rowH - 19, slim ? 18 : 20, Ink, true);
            line.Label($"{run.Workflow} · {run.Branch}", 40, rowH - 25, w - right - 34, 22, slim ? 14 : 16, Muted);
            line.Label(run.Label, w + 8 - right, 0, right, rowH, slim ? 16 : 18, color, true, TextAlignment.Right);
            btn.Content = line; ToolTipService.SetToolTip(btn, description);
        }
        double split = top + rows * rowH + 5;
        c.At(Round(EdgeColor, 0), margin, split, w, 1);
        var days = data.User.Calendar;
        if (days.Length == 0) { c.Label("No contribution data", margin, split + 6, w, 36, 17, Muted); return; }
        const int weeks = GitHub.CalendarWeeks;
        var first = GitHub.CalendarStart(days[^1].Day);
        var shown = days.Where(d => d.Day >= first).ToArray();
        int total = shown.Sum(d => d.Count);
        // Keep the day cells square as the card resizes, with the total alongside.
        double mid = (split + b.Height) / 2;
        double step = Math.Floor(Math.Min((w - (slim ? 132 : 156)) / weeks, (b.Height - split - 24) / 7));
        double gap = step >= 20 ? 4 : 3, side = step - gap;
        double left = margin + w - weeks * step + gap;
        double start = Math.Round(mid - (7 * step - gap) / 2);
        double summary = left - margin - 16;
        c.Label($"{total:N0}", margin, mid - 44, summary, 40, slim ? 30 : 34, Ink, true).Tabular();
        c.Label(total == 1 ? "contribution" : "contributions", margin, mid - 4, summary, 23, slim ? 17 : 18, Ink);
        c.Label($"Last {weeks} weeks", margin, mid + 20, summary, 23, slim ? 15 : 16, Muted);
        string[] levels = Dark ? ["393D44", "205544", "267958", "36AC74", "68E29C"] :
            ["E5E8EA", "B5E8CD", "6EC994", "36A36A", "107447"];
        int high = Math.Max(1, shown.Max(d => d.Count));
        foreach (var day in shown)
        {
            int col = (day.Day.DayNumber - first.DayNumber) / 7, row = (int)day.Day.DayOfWeek;
            int index = day.Count == 0 ? 0 : Math.Clamp((int)Math.Ceiling(Math.Sqrt(day.Count / (double)high) * 4), 1, 4);
            var block = c.At(Round(levels[index], Math.Min(4, side * .22)), left + col * step,
                start + row * step, side, side);
            ToolTipService.SetToolTip(block, $"{day.Day:MMM d} · {day.Count:N0}");
        }
    }
}
