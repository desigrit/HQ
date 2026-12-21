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
    TextBlock? _readingTime, _rateUnit;
    Ellipse? _powerLive;
    Canvas? _powerPlot;
    Border? _cursor;
    DateTimeOffset _lastMetrics;
    static string Percent(double d) => double.IsFinite(d) ? $"{d:0}%" : "N/A";
    static string Rate(double n) => !double.IsFinite(n) ? "N/A" : n >= 100 ? $"{n:0}" : $"{n:0.0}";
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
        var c = _panels[5]; c.Children.Clear(); Array.Clear(_plots); Array.Clear(_numbers); _rateUnit = null;
        if (!_boxes.TryGetValue(5, out var b)) return;
        int count = _prefs.Meters.Count(x => x);
        double margin = _compact ? 10 : b.Width < 448 ? 18 : 24, top = _compact ? 3 : 56;
        if (!_compact) c.Heading(Mark.Performance, "PC performance", b.Width);
        double w = (b.Width - 2 * margin) / (_compact ? count : 1);
        double h = (b.Height - top - (_compact ? 3 : 18)) / (_compact ? 1 : count);
        int idx = 0;
        for (int i = 0; i < 3; i++)
        {
            if (!_prefs.Meters[i]) continue;
            double x = margin + (_compact ? idx * w : 0), y = top + (_compact ? 0 : idx * h);
            var line = c.At(new Canvas(), x, y, w, h);
            bool mini = w < 430;
            double legend = mini ? 148 : _compact ? 184 : 202;
            if (idx > 0 && !_compact) line.At(Round(EdgeColor, 0), 0, 0, w, 1);
            if (i == 0)
            {
                line.Label("CPU", 0, 0, 54, h, mini ? 18 : 21, Muted, true);
                _numbers[0] = line.Label("...", 48, 0, legend - 48, h, mini ? 26 : 32, Ink, true, TextAlignment.Right).Tabular();
            }
            else if (i == 1)
            {
                double step = Math.Min(29, h / 2 - 1);
                for (int j = 0; j < 2; j++)
                {
                    double mid = h / 2 + (j == 0 ? -step : step) / 2;
                    string color = j == 0 ? Purple : MemoryColor;
                    double mark = mini ? 16 : 25;
                    if (j == 0) line.At(Round(color, 0), 0, mid - 1.8, mark, 3.6);
                    else for (int k = 0; k < 4; k++) line.At(Round(color, 0), k * (mark + 2) / 4, mid - 1.8, (mark - 6) / 4, 3.6);
                    line.Label(j == 0 ? "GPU" : "VRAM", mark + (mini ? 5 : 9), mid - 16, mini ? 59 : 84,
                        32, mini ? 17 : _compact ? 20 : 21, color, true);
                    _numbers[1 + j] = line.Label("...", legend - (mini ? 56 : 74), mid - 16, mini ? 56 : 74, 32,
                        mini ? 19 : 23, Ink, true, TextAlignment.Right).Tabular();
                }
            }
            else
            {
                line.Label("Network", 0, h / 2 - 31, legend - 45, 28, mini ? 16 : 18, Muted, true);
                _rateUnit = line.Label("Mbps", 0, h / 2 - 31, legend, 28, 16, Muted, false, TextAlignment.Right);
                for (int j = 0; j < 2; j++)
                {
                    double cell = legend / 2, at = j == 0 ? 0 : cell + (mini ? 2 : 12);
                    string color = j == 0 ? Blue : Orange;
                    double arrow = mini ? 15 : 20;
                    line.At(Icon(j == 0 ? "\uE74B" : "\uE74A", arrow, color), at, h / 2 - 2, arrow, 33);
                    _numbers[3 + j] = line.Label("...", at + arrow + 3, h / 2 - 2, cell - arrow, 33, mini ? 17 : 22, color, true).Tabular();
                }
            }
            double chartH = Math.Min(h * .88, 132);
            _plots[i] = line.At(new Canvas(), legend + 16, (h - chartH) / 2, w - legend - (_compact ? 39 : 16), chartH);
            idx++;
        }
        UpdateMeters(false);
    }
    void UpdateMeters(bool animate)
    {
        if (_metrics.Count == 0 || !_boxes.ContainsKey(5)) return;
        var m = _metrics[^1];
        bool gigabit = m.Down >= 1000 || m.Up >= 1000;
        if (_rateUnit != null) _rateUnit.Text = gigabit ? "Gbps" : "Mbps";
        double divisor = gigabit ? 1000 : 1;
        string[] values = [Percent(m.Cpu), Percent(m.Gpu), Percent(m.Vram), Rate(m.Down / divisor), Rate(m.Up / divisor)];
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
            if (i == 1) { Line(x => x.Gpu, Purple); Line(x => x.Vram, MemoryColor, true); }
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
            StrokeThickness = dash ? 1.5 : curve ? 1.8 : 2,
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
        c.Heading(Mark.Plug, "Shelly plug", w, 115);
        if (_prefs.Plug.Length == 0)
        {
            Empty(c, b, "Connect your smart plug", "Set up Shelly", 3, "\uE945");
            return;
        }
        double top = h > 400 ? 208 : 142;
        var reading = c.Label("", 24, 52, w - 48, top - 65, h > 400 ? Math.Min(108, (w - 116) / 3.5) : w < 430 ? 56 : 68, Ink, true).Type(600, -35).Tabular();
        _watt = new Microsoft.UI.Xaml.Documents.Run { Text = "..." };
        reading.Inlines.Add(_watt);
        reading.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = "  W", FontSize = h > 400 ? 49 : 30, FontWeight = new() { Weight = 500 }, CharacterSpacing = -40, Foreground = Brush(Muted) });
        _readingTime = c.Label("", w - 142, 13, 118, 40, 18, Muted, false, TextAlignment.Right);
        _powerLive = c.At(new Ellipse { Fill = Brush(Accent) }, w - 71, 30, 8, 8);
        var history = c.At(Btn("Power history", End, bg: Clear, iconOnly: true), 24, top, w - 48, h - top - 48);
        AutomationProperties.SetHelpText(history, "Use Left and Right to move by a minute. Press Enter to return to live power.");
        _powerPlot = c.At(new Canvas { Background = Brush(Clear), ManipulationMode = ManipulationModes.None }, 24, top, w - 48, h - top - 48);
        ToolTipService.SetToolTip(_powerPlot, "Drag to inspect a reading");
        _cursor = c.At(Round(Muted, 1), 0, top, 1.5, h - top - 48);
        _cursor.IsHitTestVisible = false; _cursor.Show(false);
        c.Label("1 hour ago", 24, h - 47, 142, 34, 18, Muted);
        c.Label("Now", w - 102, h - 47, 76, 34, 18, Muted, false, TextAlignment.Right);
        void Inspect(double x)
        {
            x = Math.Clamp(x, 0, _powerPlot.Width);
            _inspecting = DateTimeOffset.Now.AddHours(x / _powerPlot.Width - 1);
            _cursor.Show(true); Canvas.SetLeft(_cursor, 24 + x); PowerNumber();
        }
        void End() { _inspecting = null; _cursor?.Show(false); PowerNumber(); }
        history.KeyDown += (_, e) =>
        {
            if (e.Key is not (VirtualKey.Left or VirtualKey.Right)) return;
            var offset = (DateTimeOffset.Now - (_inspecting ?? DateTimeOffset.Now)).TotalMinutes;
            offset += e.Key == VirtualKey.Left ? 1 : -1;
            if (offset < .1) End(); else Inspect(_powerPlot.Width * (1 - offset / 60));
            e.Handled = true;
        };
        history.LostFocus += (_, _) => End();
        _powerPlot.PointerPressed += (_, e) => { _powerPlot.CapturePointer(e.Pointer); Inspect(e.GetCurrentPoint(_powerPlot).Position.X); };
        _powerPlot.PointerMoved += (_, e) => { if (_inspecting != null && e.GetCurrentPoint(_powerPlot).IsInContact) Inspect(e.GetCurrentPoint(_powerPlot).Position.X); };
        _powerPlot.PointerReleased += (_, e) => { _powerPlot.ReleasePointerCapture(e.Pointer); End(); };
        _powerPlot.PointerCaptureLost += (_, _) => End();
        _powerPlot.PointerCanceled += (_, _) => End();
        UpdatePower();
    }
    void PowerNumber()
    {
        if (_watt == null) return;
        var sample = _inspecting is { } time ? _history.Inspect(time) : _history.Samples.LastOrDefault();
        _watt.Text = sample != null && double.IsFinite(sample.Watts) ?
            sample.Watts >= 1000 ? $"{sample.Watts:0}" : $"{sample.Watts:0.#}" : "···";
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
            graph.Height - 3 - p.Watts / max * (graph.Height - 6))), Dark ? "DBDEE5" : "414752");
        if (samples.LastOrDefault() is { } last && double.IsFinite(last.Watts))
        {
            var point = graph.At(new Ellipse { Fill = Brush(Accent) },
                graph.Width * (1 - (now - last.At).TotalHours) - 6, graph.Height - 9 - last.Watts / max * (graph.Height - 6), 12, 12);
            point.IsHitTestVisible = false;
        }
    }
}
