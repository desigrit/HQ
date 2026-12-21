using Microsoft.UI.Xaml.Hosting;
using System.Numerics;
using Windows.UI;

namespace HQ;

internal sealed partial class MainWindow
{
    readonly List<Metrics> _metrics = [];
    readonly Canvas?[] _plots = new Canvas?[3];
    readonly TextBlock?[] _numbers = new TextBlock?[5];
    History _history = new();
    DateTimeOffset _lastGood;
    DateTimeOffset? _inspecting;
    string _powerMessage = "";
    TextBlock? _watt, _readingTime;
    Canvas? _powerPlot;
    Border? _cursor;
    DateTimeOffset _lastMetrics;
    static string Percent(double d) => double.IsFinite(d) ? $"{d:0}%" : "N/A";
    static string Rate(double n) => !double.IsFinite(n) ? "N/A" : n >= 1000 ? $"{n / 1000:0.#}G" : n >= 100 ? $"{n:0}" : $"{n:0.0}";
    void Sample(Metrics m)
    {
        if (_metrics.Count > 0 && _metrics[^1].Adapter != m.Adapter)
            for (int i = 0; i < _metrics.Count; i++) _metrics[i] = _metrics[i] with { Gpu = double.NaN, Vram = double.NaN };
        if (DateTimeOffset.UtcNow - _lastMetrics > TimeSpan.FromSeconds(4)) _metrics.Clear();
        _lastMetrics = DateTimeOffset.UtcNow;
        _metrics.Add(m); if (_metrics.Count > 32) _metrics.RemoveAt(0);
        UpdateMeters(true);
    }
    void MetersTile()
    {
        var c = _panels[5]; c.Children.Clear(); Array.Clear(_plots); Array.Clear(_numbers);
        if (!_boxes.TryGetValue(5, out var b)) return;
        int count = _prefs.Meters.Count(x => x);
        double margin = _compact ? 9 : 23, top = _compact ? 3 : 55;
        if (!_compact) c.Label("Performance", margin, 9, b.Width - 2 * margin, 42, 25, Ink, true);
        double w = (b.Width - 2 * margin) / (_compact ? count : 1), h = (b.Height - top - (_compact ? 3 : 14)) / (_compact ? 1 : count);
        int idx = 0;
        for (int i = 0; i < 3; i++)
        {
            if (!_prefs.Meters[i]) continue;
            double x = margin + (_compact ? idx * w : 0), y = top + (_compact ? 0 : idx * h);
            bool mini = w < 430;
            double legend = mini ? 136 : _compact ? 180 : 202;
            var line = c.At(new Canvas(), x, y, w, h);
            if (i == 0)
            {
                line.Label("CPU", 0, 0, 60, h, mini ? 19 : 22, Muted, true);
                _numbers[0] = line.Label("...", 47, 0, legend - 52, h, mini ? 26 : 34, Ink, true, TextAlignment.Right);
            }
            else if (i == 1)
            {
                for (int j = 0; j < 2; j++)
                {
                    double py = h / 2 + (j == 0 ? -31 : 0);
                    string color = j == 0 ? Purple : Teal;
                    line.At(Round(color, 2), 0, py + 14, j == 0 ? 22 : 9, 4);
                    if (j == 1) line.At(Round(color, 2), 13, py + 14, 9, 4);
                    line.Label(j == 0 ? "GPU" : "VRAM", 29, py, 72, 32, mini ? 15 : 18, Muted, true);
                    _numbers[1 + j] = line.Label("...", mini ? 77 : 92, py, legend - (mini ? 82 : 97), 32, mini ? 18 : 23, Ink, true, TextAlignment.Right);
                }
            }
            else
            {
                line.Label("Network", 0, h / 2 - 30, legend, 28, mini ? 16 : 18, Muted, true);
                line.Label("Mbps", 0, h / 2 - 30, legend - 5, 28, 16, Muted, false, TextAlignment.Right);
                for (int j = 0; j < 2; j++)
                {
                    double at = j * legend / 2;
                    string color = j == 0 ? Blue : Orange;
                    line.At(Icon(j == 0 ? "\uE74B" : "\uE74A", mini ? 14 : 18, color), at, h / 2 + 2, 18, 27);
                    _numbers[3 + j] = line.Label("...", at + 18, h / 2, legend / 2 - 18, 30, mini ? 17 : 22, color, true);
                }
            }
            _plots[i] = line.At(new Canvas(), legend + 13, 6, w - legend - (_compact ? 36 : 16), h - 12);
            idx++;
        }
        UpdateMeters(false);
    }
    void UpdateMeters(bool animate)
    {
        if (_metrics.Count == 0 || !_boxes.ContainsKey(5)) return;
        var m = _metrics[^1];
        string[] values = [Percent(m.Cpu), Percent(m.Gpu), Percent(m.Vram), Rate(m.Down), Rate(m.Up)];
        for (int i = 0; i < 5; i++) if (_numbers[i] != null) _numbers[i]!.Text = values[i];
        var speed = Math.Max(1, _metrics.SelectMany(v => new[] { v.Down, v.Up }).Where(double.IsFinite).DefaultIfEmpty(0).Max() * 1.12);
        for (int i = 0; i < 3; i++)
        {
            if (_plots[i] is not { } plot) continue;
            double step = plot.Width / 27;
            plot.Clip = new RectangleGeometry { Rect = new Rect(0, 0, plot.Width, plot.Height) };
            plot.Children.Clear();
            var moving = plot.At(new Canvas(), 0, 0, plot.Width + step, plot.Height);
            void Line(Func<Metrics, double> value, string color, bool dash = false)
            {
                var points = _metrics.Select((sample, n) => new Point(plot.Width + step * (n - _metrics.Count + 2),
                    plot.Height - 3 - value(sample) / (i == 2 ? speed : 100) * (plot.Height - 6)));
                Draw(moving, points, color, dash, true);
            }
            if (i == 0) Line(x => x.Cpu, Teal);
            if (i == 1) { Line(x => x.Gpu, Purple); Line(x => x.Vram, Teal, true); }
            if (i == 2) { Line(x => x.Down, Blue); Line(x => x.Up, Orange); }
            var visual = ElementCompositionPreview.GetElementVisual(moving);
            if (Motion && animate && _metrics.Count > 1)
            {
                var slide = visual.Compositor.CreateScalarKeyFrameAnimation();
                var linear = visual.Compositor.CreateLinearEasingFunction();
                slide.InsertKeyFrame(0, 0, linear); slide.InsertKeyFrame(1, -(float)step, linear);
                slide.Duration = TimeSpan.FromSeconds(1);
                visual.StartAnimation("Offset.X", slide);
            }
            else visual.Offset = new Vector3(-(float)step, 0, 0);
        }
    }

    static void Draw(Canvas plot, IEnumerable<Point> points, string color, bool dash = false, bool curve = false)
    {
        var geometry = new PathGeometry(); var area = new PathGeometry();
        PathFigure? edge = null, fill = null; Point last = default;
        void End()
        {
            if (fill == null) return;
            fill.Segments.Add(new LineSegment { Point = new(last.X, plot.Height) });
            fill.Segments.Add(new LineSegment { Point = new(fill.StartPoint.X, plot.Height) });
            fill.IsClosed = true; fill = null; edge = null;
        }
        foreach (var p in points)
        {
            if (!double.IsFinite(p.Y)) { End(); continue; }
            if (edge == null)
            {
                edge = new() { StartPoint = p }; fill = new() { StartPoint = p };
                geometry.Figures.Add(edge); area.Figures.Add(fill);
                edge.Segments.Add(new LineSegment { Point = new(p.X + .01, p.Y) });
            }
            else
            {
                PathSegment Segment() => curve ? new BezierSegment { Point1 = new((last.X + p.X) / 2, last.Y), Point2 = new((last.X + p.X) / 2, p.Y), Point3 = p } : new LineSegment { Point = p };
                edge.Segments.Add(Segment()); fill!.Segments.Add(Segment());
            }
            last = p;
        }
        End();
        if (!dash) plot.Children.Add(new Microsoft.UI.Xaml.Shapes.Path { Data = area, Fill = Brush("18" + color), IsHitTestVisible = false });
        var line = new Microsoft.UI.Xaml.Shapes.Path
        {
            Data = geometry,
            Stroke = Brush(color),
            StrokeThickness = dash ? 2.8 : 3.3,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            IsHitTestVisible = false
        };
        if (dash) line.StrokeDashArray = new DoubleCollection { 3, 2 };
        plot.Children.Add(line);
    }

    void PowerTile()
    {
        var c = _panels[3]; c.Children.Clear(); _watt = null; _inspecting = null; _powerPlot = null;
        if (!_boxes.TryGetValue(3, out var b)) return;
        double w = b.Width, h = b.Height;
        c.Label("Shelly power", 24, 10, w - 48, 42, 24, Ink, true);
        if (_prefs.Plug.Length == 0)
        {
            Empty(c, b, "Connect your smart plug", "Set up Shelly", 3, "\uE945");
            return;
        }
        _watt = c.Label("...", 24, 51, w - 48, 75, 56, Ink, true);
        _readingTime = c.Label("Reading plug", 25, 123, w - 50, 32, 19, Muted);
        _powerPlot = c.At(new Canvas { Background = Brush(Clear), ManipulationMode = ManipulationModes.None }, 24, 157, w - 48, h - 205);
        _cursor = c.At(Round(Teal, 1), 0, 157, 2, h - 205);
        _cursor.IsHitTestVisible = false; _cursor.Show(false);
        c.Label("1h ago", 24, h - 43, 110, 34, 17, Muted);
        c.Label("30m", w / 2 - 40, h - 43, 80, 34, 17, Muted, false, TextAlignment.Center);
        c.Label("Now", w - 100, h - 43, 76, 34, 17, Muted, false, TextAlignment.Right);
        void Inspect(PointerRoutedEventArgs e)
        {
            double x = Math.Clamp(e.GetCurrentPoint(_powerPlot).Position.X, 0, _powerPlot.Width);
            _inspecting = DateTimeOffset.Now.AddHours(x / _powerPlot.Width - 1);
            _cursor.Show(true); Canvas.SetLeft(_cursor, 24 + x); PowerNumber();
        }
        void End() { _inspecting = null; _cursor?.Show(false); PowerNumber(); }
        _powerPlot.PointerPressed += (_, e) => { _powerPlot.CapturePointer(e.Pointer); Inspect(e); };
        _powerPlot.PointerMoved += (_, e) => { if (_inspecting != null) Inspect(e); };
        _powerPlot.PointerReleased += (_, e) => { _powerPlot.ReleasePointerCapture(e.Pointer); End(); };
        _powerPlot.PointerCaptureLost += (_, _) => End();
        _powerPlot.PointerCanceled += (_, _) => End();
        UpdatePower();
    }
    void PowerNumber()
    {
        if (_watt == null) return;
        var sample = _inspecting is { } time ? _history.Inspect(time) : _history.Samples.LastOrDefault();
        _watt.Text = sample != null && double.IsFinite(sample.Watts) ? $"{sample.Watts:0.#} W" : "··· W";
        _readingTime!.Text = _inspecting?.ToString("t") ?? (_powerMessage.Length > 0 ? _powerMessage :
            sample == null ? "Connecting" : "Live   ·   Last hour");
    }
    void UpdatePower()
    {
        PowerNumber();
        if (_powerPlot == null) return;
        var graph = _powerPlot;
        graph.Children.Clear();
        var now = DateTimeOffset.Now;
        var buckets = new Dictionary<int, double>();
        DateTimeOffset? prev = null;
        // One point per pixel column keeps the cost bounded as the hour fills.
        foreach (var p in _history.Samples)
        {
            int col = (int)Math.Round(graph.Width * (1 - (now - p.At).TotalHours));
            if (col < 0 || col > graph.Width) continue;
            if (prev != null && (p.At - prev.Value).TotalSeconds > 8) buckets[col - 1] = double.NaN;
            buckets[col] = p.Watts; prev = p.At;
        }
        double max = Math.Max(1, buckets.Values.Where(double.IsFinite).DefaultIfEmpty().Max() * 1.05);
        Draw(graph, buckets.OrderBy(k => k.Key).Select(k => new Point(k.Key, graph.Height - 3 - k.Value / max * (graph.Height - 6))), Teal);
    }
}
