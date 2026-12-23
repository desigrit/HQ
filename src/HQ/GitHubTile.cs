using Windows.UI.ViewManagement;

namespace HQ;

internal sealed partial class MainWindow
{
    readonly GitHub _git = new();
    readonly Grid _gitLayers = new();
    readonly UISettings _systemUi = new();
    BranchFlow? _branchFlow;
    readonly SemaphoreSlim _gitSignal = new(0, 1);
    readonly SemaphoreSlim _allowanceSignal = new(0, 1);
    GitHubAllowance? _allowance;
    double? _lastRemaining;
    string? _lastOwner;
    BuildMonitor? _builds;
    string? _githubError;

    static int AllowanceInterval()
    {
        var now = DateTime.UtcNow;
        var reset = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(1);
        return (int)Math.Clamp((reset - now).TotalMilliseconds, 1000, 900000);
    }

    async Task ReadGitHubAllowance()
    {
        if (!_prefs.Tiles[Layout.GitHub].Enabled) return;
        GitHubAllowance? next;
        try { next = await Task.Run(() => GitHub.ReadAllowance(Lifetime), Lifetime); }
        catch (Exception) { next = null; } // Optional permission. Never block build monitoring.
        if (_closed || !_prefs.Tiles[Layout.GitHub].Enabled || next == _allowance) return;
        _allowance = next;
        GitHubTile();
    }

    void AllowanceLine(Canvas panel, double left, double right, GitHubAllowance data)
    {
        double width = right - left;
        if (width < 34) return;
        double fraction = data.Remaining(_prefs.GitHubCompute);
        double from = _lastOwner == data.Login && CardMotion && _draft == null ? _lastRemaining ?? fraction : fraction;
        _lastOwner = data.Login;
        _lastRemaining = fraction;
        var rail = panel.At(new Canvas { IsHitTestVisible = false, Tag = "Compute" }, left, 27, width, 12);
        rail.Named("Estimated remaining GitHub compute allowance");
        rail.At(Round(Dark ? "42464B" : "DCE0E4", 3), 0, 3, width, 6);
        if (fraction == 0 && from == 0) return;
        var green = Brush(Dark ? "68E29C" : "16824D").Color;
        var gold = Brush(Dark ? "FFD15C" : "B88000").Color;
        var ember = Brush(Dark ? "FF6345" : "CA3B16").Color;
        Windows.UI.Color ColorAt(double x) => x <= .4
            ? PowerTone.Mix(ember, gold, x / .4) : PowerTone.Mix(gold, green, (x - .4) / .6);
        var ink = new SolidColorBrush(ColorAt(fraction));
        var fill = rail.At(new Border { Background = ink, CornerRadius = new(3) }, 0, 3, width * fraction, 6);
        var dot = rail.At(new Ellipse { Fill = Brush(Card), Stroke = ink, StrokeThickness = 2.5 },
            width * fraction - 5.5, .5, 11, 11);
        if (from != fraction)
        {
            double longest = Math.Max(from, fraction);
            fill.Width = width * longest;
            var scale = new ScaleTransform { ScaleX = fraction / longest };
            fill.RenderTransform = scale;
            Animate(scale, "ScaleX", from / longest, fraction / longest, 440);
            var slide = new TranslateTransform();
            dot.RenderTransform = slide;
            Animate(slide, "X", (from - fraction) * width, 0, 440);
            if (fraction == 0 || from == 0) Animate(dot, "Opacity", from == 0 ? 0 : 1, fraction == 0 ? 0 : 1, 440);
            var change = new ColorAnimation { From = ColorAt(from), To = ColorAt(fraction),
                Duration = TimeSpan.FromMilliseconds(440), EnableDependentAnimation = true };
            Storyboard.SetTarget(change, ink); Storyboard.SetTargetProperty(change, "Color");
            new Storyboard { Children = { change } }.Begin();
        }
    }

    void SystemMotionChanged(UISettings sender, object args) => Post(RefreshCardMotion);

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

    static void BuildResultMark(Canvas line, string color, bool failed, bool animate)
    {
        // Draw each segment from its start point, including the short first leg of the check.
        void Segment(double x, double y, double endX, double endY, int delay, int duration)
        {
            var stroke = new Line { X1 = x, Y1 = y, X2 = animate ? x : endX, Y2 = animate ? y : endY,
                Stroke = Brush(color), StrokeThickness = 1.8, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
            line.At(stroke, 8, (line.Height - 20)/2, 20, 20);
            if (!animate) return;
            var draw = new Storyboard { BeginTime = TimeSpan.FromMilliseconds(delay) };
            foreach (var (property, value) in new[] { ("X2", endX), ("Y2", endY) })
            {
                var movement = new DoubleAnimation { To = value, Duration = TimeSpan.FromMilliseconds(duration), EnableDependentAnimation = true };
                Storyboard.SetTarget(movement, stroke); Storyboard.SetTargetProperty(movement, property);
                draw.Children.Add(movement);
            }
            draw.Begin();
        }
        if (failed) { Segment(5,5,15,15,0,160); Segment(15,5,5,15,150,170); }
        else { Segment(3,10,7.7,14.6,0,118); Segment(7.7,14.6,17.4,4.6,118,202); }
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
        var handle = c.Label(account, b.Width * .5, 13, b.Width * .5 - 24, 40, slim ? 16 : 18, Muted, false, TextAlignment.Right);
        if (_allowance is { } allowance && allowance.IsFor(data.User.Name, DateOnly.FromDateTime(DateTime.UtcNow)))
        {
            handle.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double space = slim ? 14 : 23;
            double handleWidth = Math.Min(handle.DesiredSize.Width + 2, b.Width - 24 - 134 - 2 * space - 34);
            double handleX = b.Width - 24 - handleWidth;
            ((Grid)handle.Parent).Place(handleX, 13, handleWidth, 40);
            AllowanceLine(c, 134 + space, handleX - space, allowance);
        }
        else _lastRemaining = null;
        int count = Math.Clamp((b.Height - 165) / 54, 1, 6);
        int rows = Math.Max(1, Math.Min(count, data.Runs.Length));
        double rowH = Math.Clamp((b.Height - 176d) / rows, 46, 54);
        double top = 57;
        bool animate = CardMotion && _draft == null &&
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
            string project = run.Repo.Split('/')[1];
            string description = $"{run.Repo}, {run.Workflow}, {run.Branch}, {run.Label}";
            var btn = c.At(Btn(description, () => _ = OpenBuild(run), bg: Clear), margin - 8, top + i * rowH, w + 16, rowH);
            btn.CornerRadius = new(14);
            var line = new Canvas { Width = w + 16, Height = rowH };
            double right = slim ? 86 : 103;
            if (animate && run.Building)
            {
                line.At(Art(new MotionArt.Building { Color_FFFFFF = Brush(color).Color }, 20, 20, true), 8, (rowH - 20)/2, 20, 20);
                line.At(new Ellipse { Fill = Brush(color) }, 15.6, rowH/2 - 2.4, 4.8, 4.8);
            }
            else if (run.Failed || run.Status == "success")
                BuildResultMark(line, color, run.Failed, animate && run == finished);
            else line.At(Icon(run.Active ? "\uE823" : "\uE946", slim ? 17 : 19, color), 6, 0, 24, rowH);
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
