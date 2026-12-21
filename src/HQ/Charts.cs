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
    Microsoft.UI.Xaml.Documents.Run? _watt;
    TextBlock? _readingTime;
    Ellipse? _powerLive;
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
        double margin = _compact ? 10 : b.Width < 430 ? 18 : 24, top = _compact ? 3 : 59;
        if (!_compact) c.Heading(Mark.Pulse, "Performance", b.Width);
        double w = (b.Width - 2 * margin) / (_compact ? count : 1);
        double h = (b.Height - top - (_compact ? 3 : 14)) / (_compact ? 1 : count);
        int idx = 0;
        for (int i = 0; i < 3; i++)
        {
            if (!_prefs.Meters[i]) continue;
            double x = margin + (_compact ? idx * w : 0), y = top + (_compact ? 0 : idx * h);
            var line = c.At(new Canvas(), x, y, w, h);
            bool stacked = w < 415 || (!_compact && h > 155);
            bool small = _compact || w < 508;
            double legend = stacked ? w : small ? 219 : 246;
            double textH = stacked ? 34 : h;
            double labelSize = small ? 18 : 21;
            if (idx > 0 && !_compact) line.At(Round(EdgeColor, 0), 0, 0, w, 1);
            if (i < 2)
            {
                line.Label(i == 0 ? "CPU" : "GPU", 0, 0, 53, textH, labelSize, Muted, true);
                double px = small ? 48 : 57;
                _numbers[i] = line.Label("...", px, 0, small ? 67 : 78, textH, small ? 25 : 29, Ink, true);
                if (i == 1)
                {
                    // The dashed memory value is a secondary annotation on the same GPU reading.
                    double at = stacked ? w - 106 : small ? 116 : 139;
                    line.Label("VRAM", at, 1, 50, textH, small ? 15 : 16, Teal, true);
                    _numbers[2] = line.Label("...", at + (small ? 47 : 51), 0, 55, textH, small ? 17 : 18, Teal, true);
                }
            }
            else
            {
                double summary = stacked ? w - 159 : small ? 69 : 85;
                line.Label("Network", 0, stacked ? 0 : textH / 2 - 25, summary, stacked ? textH : 28, small ? 16 : 18, Muted, true);
                line.Label("Mbps", stacked ? 79 : 0, stacked ? 1 : textH / 2 + 1, 52, stacked ? textH : 23, 15, Muted);
                for (int j = 0; j < 2; j++)
                {
                    double cell = (legend - summary) / 2, at = summary + j * cell;
                    string color = j == 0 ? Blue : Orange;
                    line.At(Icon(j == 0 ? "\uE74B" : "\uE74A", 16, color), at, 0, 18, textH);
                    _numbers[3 + j] = line.Label("...", at + 21, 0, cell - 21, textH, small ? 18 : 20, color, true);
                }
            }
            _plots[i] = stacked ? line.At(new Canvas(), 0, 35, w, h - 41)
                : line.At(new Canvas(), legend + 9, 8, w - legend - (_compact ? 39 : 9), h - 16);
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
        if (!dash)
        {
            var wash = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(0, 1) };
            wash.GradientStops.Add(new GradientStop { Color = Brush("23" + color).Color, Offset = 0 });
            wash.GradientStops.Add(new GradientStop { Color = Brush("02" + color).Color, Offset = 1 });
            plot.Children.Add(new Microsoft.UI.Xaml.Shapes.Path { Data = area, Fill = wash, IsHitTestVisible = false });
        }
        var line = new Microsoft.UI.Xaml.Shapes.Path
        {
            Data = geometry,
            Stroke = Brush(color),
            StrokeThickness = dash ? 1.6 : 2,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            IsHitTestVisible = false
        };
        if (dash) line.StrokeDashArray = new DoubleCollection { 4, 3 };
        plot.Children.Add(line);
    }

    void PowerTile()
    {
        var c = _panels[3]; c.Children.Clear(); _watt = null; _inspecting = null; _powerPlot = null;
        if (!_boxes.TryGetValue(3, out var b)) return;
        double w = b.Width, h = b.Height;
        c.Heading(Mark.Plug, "Shelly power", w, 115);
        if (_prefs.Plug.Length == 0)
        {
            Empty(c, b, "Connect your smart plug", "Set up Shelly", 3, "\uE945");
            return;
        }
        double top = h > 400 ? 187 : 148;
        var reading = c.Label("", 24, 59, w - 48, top - 63, h > 400 ? 84 : w < 430 ? 53 : 62, Ink, true);
        _watt = new Microsoft.UI.Xaml.Documents.Run { Text = "..." };
        reading.Inlines.Add(_watt);
        reading.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = " W", FontSize = h > 400 ? 41 : 30, Foreground = Brush(Muted) });
        _readingTime = c.Label("", w - 142, 13, 118, 40, 18, Muted, false, TextAlignment.Right);
        _powerLive = c.At(new Ellipse { Fill = Brush(Sunno) }, w - 72, 29, 9, 9);
        _powerPlot = c.At(new Canvas { Background = Brush(Clear), ManipulationMode = ManipulationModes.None }, 24, top, w - 48, h - top - 48);
        _cursor = c.At(Round(Teal, 1), 0, top, 2, h - top - 48);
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
        _watt.Text = sample != null && double.IsFinite(sample.Watts) ? $"{sample.Watts:0.#}" : "···";
        bool live = _inspecting == null && _powerMessage.Length == 0 && sample != null;
        _powerLive!.Show(live);
        _readingTime!.Text = _inspecting?.ToString("t") ?? (live ? "Live" : _powerMessage.Length == 0 ? "Connecting" :
            _lastGood == default ? "Offline" : $"Last {_lastGood:t}");
        _readingTime.Named(_powerMessage.Length == 0 ? _readingTime.Text : _powerMessage);
    }
    void UpdatePower()
    {
        PowerNumber();
        if (_powerPlot == null) return;
        var graph = _powerPlot;
        graph.Children.Clear();
        var now = DateTimeOffset.Now;
        var samples = _history.Plot(now, graph.Width).ToArray();
        double max = Math.Max(1, samples.Select(p => p.Watts).Where(double.IsFinite).DefaultIfEmpty().Max() * 1.05);
        Draw(graph, samples.Select(p => new Point(graph.Width * (1 - (now - p.At).TotalHours),
            graph.Height - 3 - p.Watts / max * (graph.Height - 6))), Teal);
        if (samples.LastOrDefault() is { } last && double.IsFinite(last.Watts))
        {
            var point = graph.At(new Ellipse { Fill = Brush(Teal), Stroke = Brush(Card), StrokeThickness = 2 },
                graph.Width * (1 - (now - last.At).TotalHours) - 6, graph.Height - 9 - last.Watts / max * (graph.Height - 6), 12, 12);
            point.IsHitTestVisible = false;
        }
    }
}
