using Microsoft.UI.Xaml.Hosting;
using System.Numerics;
using Windows.UI;

namespace HQ;

internal sealed partial class MainWindow
{
    readonly MeterHistory _metrics = new();
    SystemFace? _systemFace;
    bool SystemMotion => CardMotion && _draft == null && AppWindow.IsVisible
        && AppWindow.Presenter is not Microsoft.UI.Windowing.OverlappedPresenter
            { State: Microsoft.UI.Windowing.OverlappedPresenterState.Minimized };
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
    readonly Grid _powerLayers = new();
    PowerEdge? _powerEdge;
    PowerInk? _powerInk;
    Border? _cursor;
    static string Percent(double d) => double.IsFinite(d) ? $"{d:0}%" : "N/A";
    static string Rate(double n) => !double.IsFinite(n) ? "N/A" : n >= 100 ? $"{n:0}" : $"{n:0.0}";
    void Sample(Metrics m)
    {
        _metrics.Add(m);
        UpdateMeters(true);
    }

    void MetersTile()
    {
        _systemFace?.Dispose(); _systemFace = null;
        var c = _panels[5]; c.Children.Clear(); Array.Clear(_plots); Array.Clear(_numbers); _rateUnit = null;
        if (!_boxes.TryGetValue(5, out var b)) return;
        if (!_compact) SystemHeading(c, b.Width);
        if (_prefs.MeterStyle != MeterStyle.Classic)
        {
            _systemFace = new(c, _prefs.MeterStyle, _compact, _prefs.Meters);
            _systemFace.AllowMotion(SystemMotion);
        }
        else if (_compact) MeterStrip(c, b, _prefs.Meters, _plots, _numbers, out _rateUnit);
        else SharedTimeline(c, b);
        UpdateMeters(false);
    }

    static void TraceKey(Canvas c, double x, double mid, double width, string color, bool dashed)
    {
        if (!dashed) c.At(Round(color, 1.5), x, mid - 1.5, width, 3);
        else for (int k = 0; k < 4; k++)
                c.At(Round(color, .8), x + k * (width + 2) / 4, mid - 1.5, (width - 6) / 4, 3);
    }

    void SystemHeading(Canvas c, int width)
    {
        int seconds = _prefs.MeterSeconds;
        int nextSeconds = MeterRanges.Next(seconds);
        c.Heading(Mark.Performance, Layout.Titles[5], width, 112);
        var time = c.At(Btn(MeterRanges.Label(seconds), () =>
        {
            _prefs.MeterSeconds = nextSeconds; Save(); MetersTile();
            var next = _panels[5].Children.OfType<Button>().First();
            if (Motion) Bounce(next);
            if (FocusManager.GetFocusedElement(_root.XamlRoot) == null) next.Focus(FocusState.Programmatic);
        }, "\uE81C", 18, Clear, Muted), width - 106, 7, 94, 52);
        time.Named($"Show {MeterRanges.Description(nextSeconds)} of history");
        ToolTipService.SetToolTip(time, $"Last {MeterRanges.Description(seconds)}. Tap for {MeterRanges.Description(nextSeconds)}.");
    }

    void SharedTimeline(Canvas c, Box b)
    {
        bool narrow = b.Width < 445;
        double margin = narrow ? 18 : 24, width = b.Width - 2 * margin;
        bool net = _prefs.Meters[2];
        int[] series = _prefs.Meters[0] ? _prefs.Meters[1] ? [0, 1, 2] : [0] : _prefs.Meters[1] ? [1, 2] : [];
        double bottom = b.Height - 18;
        if (series.Length > 0)
        {
            double y = 58, legend = narrow ? 54 : 39;
            string[] titles = ["CPU", "GPU", "VRAM"];
            string[] colors = [Teal, Purple, MemoryColor];
            double cell = width / series.Length;
            for (int n = 0; n < series.Length; n++)
            {
                int id = series[n];
                double size = narrow ? 15 : b.Width < 525 ? 16 : 18;
                double number = narrow ? 22 : b.Width < 525 ? 21 : 26;
                double mark = narrow ? 14 : 17;
                double title = id == 2 ? size * 2.89 : size * 2.16;
                double span = (id == 2 ? 2.93 : 2.55) * number;
                double offset = mark + 7 + title + 5;
                bool stacked = narrow;
                double used = stacked ? Math.Max(span, offset - 7) : offset + span;
                double left = margin + n * cell + (series.Length == 1 ? 0 : (cell - used) * n / (series.Length - 1));
                double lineH = stacked ? 22 : legend;
                TraceKey(c, left, y + lineH / 2 + 1, mark, colors[id], id == 2);
                c.Label(titles[id], left + mark + 7, y, title + 3, lineH, size, colors[id], true);
                _numbers[id] = c.Label("...", left + (stacked ? 0 : offset), y + (stacked ? 22 : 0), span,
                    stacked ? 30 : legend, number, Ink, true).Tabular();
            }
            double split = net ? bottom - Math.Clamp(b.Height * .225, narrow ? 64 : 54, 100) : bottom;
            double plotY = y + legend + 5;
            // CPU and GPU share a single percentage axis. Memory is plotted as a fraction of installed VRAM.
            _plots[0] = c.At(new Canvas(), margin, plotY, width, split - plotY - 8);
            _plots[0]!.Named("Processor and video memory history");
            if (!net) return;
            c.At(Round(EdgeColor, 0), margin, split, width, 1);
            Network(c, margin, split + 8, width, bottom - split - 8, false);
        }
        else Network(c, margin, 62, width, bottom - 62, true);
    }

    void Network(Canvas c, double x, double y, double w, double h, bool alone)
    {
        bool mini = w < 452;
        double name = mini ? 63 : 84, size = mini ? 15 : 19, cell = mini ? 63 : 83;
        double unit = mini ? 40 : 49, right = x + w - unit;
        bool stacked = alone || w < 380;
        double row = alone ? 44 : stacked ? 23 : h;
        c.Label("Network", x, y, name + 2, row, mini ? 15 : 18, Muted, true);
        _rateUnit = c.Label("Mbps", right, y, unit, row, mini ? 14 : 17, Muted, false, TextAlignment.Right);
        for (int k = 0; k < 2; k++)
        {
            string color = k == 0 ? Blue : Orange;
            double at = right - cell * (2 - k);
            c.At(Icon(k == 0 ? "\uE74B" : "\uE74A", size - 1, color), at, y, size, row);
            _numbers[3 + k] = c.Label("...", at + size + 2, y, cell - size - 2, row, size, color, true).Tabular();
        }
        _plots[2] = stacked ? c.At(new Canvas(), x, y + row + 4, w, h - row - 4)
            : c.At(new Canvas(), x + name + 10, y + 4, w - unit - 2 * cell - name - 19, h - 8);
        _plots[2]!.Named("Network history");
    }

    static void MeterStrip(Canvas c, Box b, bool[] enabled, Canvas?[] plots, TextBlock?[] numbers, out TextBlock? unit)
    {
        unit = null;
        int count = enabled.Count(x => x);
        const int gap = 12;
        double slot = (b.Width - gap * (count - 1)) / (double)count;
        double h = Math.Min(82, b.Height - 6);
        int idx = 0;
        for (int i = 0; i < 3; i++)
        {
            if (!enabled[i]) continue;
            double x = idx * (slot + gap), y = (b.Height - h) / 2;
            bool mini = slot < 408;
            double inset = mini ? 12 : 17;
            double w = slot - 2 * inset;
            c.At(Round(Card, 22), x, y, slot, h);
            var line = c.At(new Canvas(), x + inset, y, w, h);
            line.Named(i == 0 ? "CPU history" : i == 1 ? "GPU and VRAM history" : "Network history");
            double legend = mini ? 142 : 164;
            double mark = mini ? 16 : 20;
            double labelX = mark + (mini ? 6 : 9);
            if (i == 0)
            {
                double icon = mini ? 21 : 25;
                line.At(Art(new MotionArt.SystemMeter { Color_FFFFFF = Brush(Teal).Color }, icon, icon),
                    0, (h - icon) / 2, icon, icon);
                labelX = icon + 7;
                line.Label("CPU", labelX, 0, 52, h, mini ? 17 : 20, Teal, true);
                numbers[0] = line.Label("...", labelX + 44, 0, legend - labelX - 44, h,
                    mini ? 21 : 25, Ink, true, TextAlignment.Right).Tabular();
            }
            else if (i == 1)
            {
                double step = Math.Min(28, h / 2 - 2);
                for (int j = 0; j < 2; j++)
                {
                    double mid = h / 2 + (j == 0 ? -step : step) / 2;
                    string color = j == 0 ? Purple : MemoryColor;
                    TraceKey(line, 0, mid, mark, color, j == 1);
                    line.Label(j == 0 ? "GPU" : "VRAM", labelX, mid - 16, mini ? 58 : 68,
                        32, mini ? 17 : 20, color, true);
                    numbers[1 + j] = line.Label("...", legend - (mini ? 62 : 72), mid - 16, mini ? 62 : 72, 32,
                        mini ? 18 : 21, Ink, true, TextAlignment.Right).Tabular();
                }
            }
            else
            {
                line.Label("Network", 0, h / 2 - 29, legend - 45, 28, mini ? 16 : 18, Muted, true);
                unit = line.Label("Mbps", 0, h / 2 - 29, legend, 28, 16, Muted, false, TextAlignment.Right);
                for (int j = 0; j < 2; j++)
                {
                    double cell = legend / 2, at = j == 0 ? 0 : cell + 3;
                    string color = j == 0 ? Blue : Orange;
                    double arrow = mini ? 15 : 17;
                    line.At(Icon(j == 0 ? "\uE74B" : "\uE74A", arrow, color), at, h / 2 - 2, arrow, 31);
                    numbers[3 + j] = line.Label("...", at + arrow + 3, h / 2 - 2, cell - arrow - 3, 31, mini ? 17 : 20, color, true).Tabular();
                }
            }
            double chartH = h * .71, chartX = legend + (mini ? 12 : 16);
            plots[i] = line.At(new Canvas(), chartX, (h - chartH) / 2, w - chartX, chartH);
            idx++;
        }
    }
    void UpdateMeters(bool animate)
    {
        if (_metrics.Latest == null || !_boxes.ContainsKey(5)) return;
        var visible = _metrics.Window(_prefs.MeterSeconds);
        if (_systemFace != null)
            _systemFace.Update(visible, _prefs.MeterSeconds, animate);
        else
            UpdateClassic(visible, _prefs.MeterSeconds, _prefs.Meters, _plots, _numbers, _rateUnit, _compact, animate && SystemMotion);
    }

    readonly List<SystemFace> _systemPreviews = [];
    void DisposeSystemPreviews()
    {
        foreach (var preview in _systemPreviews) preview.Dispose();
        _systemPreviews.Clear();
    }

    void SystemPreview(Canvas host, MeterStyle style, bool compact)
    {
        // Use the real strip renderer. The preview stays still while settings are open.
        var visible = _metrics.Window(_prefs.MeterSeconds);
        if (visible.Length == 0) visible = [SystemFace.Unavailable];
        if (style == MeterStyle.Classic)
        {
            var plots = new Canvas?[3];
            var numbers = new TextBlock?[5];
            MeterStrip(host, new(0, 0, (int)host.Width, (int)host.Height), _prefs.Meters, plots, numbers, out var unit);
            UpdateClassic(visible, _prefs.MeterSeconds, _prefs.Meters, plots, numbers, unit, true, false);
        }
        else
        {
            var preview = new SystemFace(host, style, compact, _prefs.Meters);
            _systemPreviews.Add(preview);
            preview.Update(visible, _prefs.MeterSeconds, false);
        }
    }

    static void UpdateClassic(Metrics[] visible, int seconds, bool[] enabled, Canvas?[] plots,
        TextBlock?[] numbers, TextBlock? unit, bool compact, bool animate)
    {
        var m = visible[^1];
        bool gigabit = m.Down >= 1000 || m.Up >= 1000;
        if (unit != null) unit.Text = gigabit ? "Gbps" : "Mbps";
        double divisor = gigabit ? 1000 : 1;
        string[] values = [Percent(m.Cpu), Percent(m.Gpu), m.MemoryLabel, Rate(m.Down / divisor), Rate(m.Up / divisor)];
        for (int i = 0; i < 5; i++) if (numbers[i] != null) numbers[i]!.Text = values[i];
        double speed = SystemFace.NetworkScale(visible);
        for (int i = 0; i < 3; i++)
        {
            if (plots[i] is not { } plot) continue;
            double step = plot.Width / seconds;
            plot.Clip = new RectangleGeometry { Rect = new Rect(0, 0, plot.Width, plot.Height) };
            plot.Children.Clear();
            var moving = plot.At(new Canvas(), 0, 0, plot.Width + step, plot.Height);
            void Line(Func<Metrics, double> value, string color, bool dash = false, bool shade = true)
            {
                var points = visible.Select(sample => new Point(plot.Width - 3 + step * (1 - (m.At - sample.At).TotalSeconds),
                    plot.Height - 3 - value(sample) / (i == 2 ? speed : 100) * (plot.Height - 6))).ToArray();
                Draw(moving, points, color, dash, true, shade);
                if (points.Length > 0 && double.IsFinite(points[^1].Y))
                    moving.At(Round(color, 3), points[^1].X - 2.5, points[^1].Y - 2.5, 5, 5);
            }
            if (i == 0 && enabled[0]) Line(x => x.Cpu, Teal);
            if (enabled[1] && i == (compact ? 1 : 0))
            {
                Line(x => x.Gpu, Purple, shade: compact || !enabled[0]);
                Line(x => x.MemoryLoad, MemoryColor, true);
            }
            if (i == 2) { Line(x => x.Down, Blue); Line(x => x.Up, Orange, shade: false); }
            var visual = ElementCompositionPreview.GetElementVisual(moving);
            if (animate && visible.Length > 1)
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

    static void Draw(Canvas plot, IEnumerable<Point> points, string color, bool dash = false, bool curve = false, bool shade = true,
        LinearGradientBrush? stroke = null, LinearGradientBrush? wash = null)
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
        if (!dash && shade)
        {
            if (wash == null)
            {
                wash = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(0, 1) };
                wash.GradientStops.Add(new GradientStop { Color = Brush("23" + color).Color, Offset = 0 });
                wash.GradientStops.Add(new GradientStop { Color = Brush("02" + color).Color, Offset = 1 });
            }
            plot.Children.Add(new Microsoft.UI.Xaml.Shapes.Path { Data = area, Fill = wash, IsHitTestVisible = false });
        }
        var line = new Microsoft.UI.Xaml.Shapes.Path
        {
            Data = geometry,
            Stroke = stroke == null ? Brush(color) : stroke,
            StrokeThickness = dash ? 1.5 : curve ? 1.8 : 2,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            IsHitTestVisible = false
        };
        if (dash) line.StrokeDashArray = new DoubleCollection { 4, 3 };
        plot.Children.Add(line);
    }

    // Tint the end of the graph, leaving older readings and the Live indicator alone.
    sealed class PowerInk
    {
        readonly Color _base = Brush(Dark ? "DCDFE6" : "414752").Color;
        readonly GradientStop _middle = new() { Offset = .6 }, _end = new() { Offset = 1 }, _top = new();
        public readonly LinearGradientBrush Line = new() { StartPoint = new(.589,0), EndPoint = new(1,0) };
        public readonly LinearGradientBrush Wash = new() { StartPoint = new(0,0), EndPoint = new(0,1) };
        public readonly SolidColorBrush Marker = new(), Center = new();

        public PowerInk()
        {
            Line.GradientStops.Add(new GradientStop { Color = _base });
            Line.GradientStops.Add(_middle);
            Line.GradientStops.Add(_end);
            Wash.GradientStops.Add(_top);
            Wash.GradientStops.Add(new GradientStop { Offset = 1, Color = Color.FromArgb(0, _base.R, _base.G, _base.B) });
            Apply(PowerTone.At(0));
        }

        public void Apply(PowerTone tone)
        {
            var c = tone.Edge;
            double k = tone.Strength;
            _middle.Color = PowerTone.Mix(_base, c, k * .08);
            _end.Color = PowerTone.Mix(_base, c, k * .55);
            double warm = k * .056, opacity = warm + .13 * (1 - warm);
            var wash = PowerTone.Mix(_base, c, warm / opacity);
            _top.Color = Color.FromArgb((byte)Math.Round(opacity * 255), wash.R, wash.G, wash.B);
            Marker.Color = c;
            Center.Color = PowerTone.Mix(c, tone.Highlight, k * .36);
        }
    }

    void StopPowerEdge()
    {
        _powerEdge?.Dispose();
        _powerEdge = null;
    }

    void PowerTile()
    {
        var c = _panels[Layout.Shelly]; c.Children.Clear(); _watt = null; _inspecting = null; _powerPlot = null; _powerInk = null;
        if (!_boxes.TryGetValue(Layout.Shelly, out var b)) { StopPowerEdge(); return; }
        double w = b.Width, h = b.Height;
        c.Heading(Mark.Plug, "Shelly plug", w, 115);
        if (_prefs.Plug.Length == 0)
        {
            StopPowerEdge();
            Empty(c, b, "Connect your smart plug", "Set up Shelly", 3, "\uE945");
            return;
        }
        double top = h > 400 ? 184 : 118;
        double size = h > 400 ? Math.Min(108, (w - 116) / 3.5) : w < 430 ? 56 : 70;
        var reading = c.Label("", 22, 51, w - 46, h > 400 ? 143 : 77, size, Ink, true).Type(600, -7).Tabular();
        _watt = new Microsoft.UI.Xaml.Documents.Run { Text = "..." };
        reading.Inlines.Add(_watt);
        reading.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = "\u2004W", FontSize = Math.Min(49, size / 2),
            FontWeight = new() { Weight = 500 }, CharacterSpacing = -22, Foreground = Brush(Muted) });
        _readingTime = c.Label("", w - 142, 13, 118, 40, 18, Muted, false, TextAlignment.Right);
        _powerLive = c.At(new Ellipse { Fill = Brush(Accent) }, w - 71, 30, 8, 8);
        var history = c.At(Btn("Power history", End, bg: Clear, iconOnly: true), 24, top, w - 48, h - top - 48);
        AutomationProperties.SetHelpText(history, "Use Left and Right to move by a minute. Press Enter to return to live power.");
        _powerPlot = c.At(new Canvas { Background = Brush(Clear), ManipulationMode = ManipulationModes.None }, 24, top, w - 48, h - top - 48);
        _powerInk = new PowerInk();
        ToolTipService.SetToolTip(_powerPlot, "Drag to inspect a reading");
        _cursor = c.At(Round(Muted, 1), 0, top, 1.5, h - top - 48);
        _cursor.IsHitTestVisible = false; _cursor.Show(false);
        double axis = w < 430 ? 18 : 20;
        c.Label("1 hour ago", 24, h - 48, 142, 34, axis, Muted);
        c.Label("Now", w - 100, h - 48, 76, 34, axis, Muted, false, TextAlignment.Right);
        void Inspect(double x)
        {
            x = Math.Clamp(x, 6, _powerPlot.Width - 6);
            _inspecting = DateTimeOffset.Now.AddHours((x - 6) / (_powerPlot.Width - 12) - 1);
            _cursor.Show(true); Canvas.SetLeft(_cursor, 24 + x); PowerNumber();
        }
        void End() { _inspecting = null; _cursor?.Show(false); PowerNumber(); }
        history.KeyDown += (_, e) =>
        {
            if (e.Key is not (VirtualKey.Left or VirtualKey.Right)) return;
            var offset = (DateTimeOffset.Now - (_inspecting ?? DateTimeOffset.Now)).TotalMinutes;
            offset += e.Key == VirtualKey.Left ? 1 : -1;
            if (offset < .1) End(); else Inspect(6 + (_powerPlot.Width - 12) * (1 - offset / 60));
            e.Handled = true;
        };
        history.LostFocus += (_, _) => End();
        _powerPlot.PointerPressed += (_, e) => { _powerPlot.CapturePointer(e.Pointer); Inspect(e.GetCurrentPoint(_powerPlot).Position.X); Bounce(_readingTime); };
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
        bool live = _inspecting == null && _powerMessage.Length == 0 && sample != null && double.IsFinite(sample.Watts);
        _powerLive!.Show(live);
        _readingTime!.Text = _inspecting?.ToString("t") ?? (live ? "Live" : _powerMessage.Length == 0 ? "Connecting" :
            _lastGood == default ? "Offline" : $"Last {_lastGood:t}");
        _readingTime.Named(_powerMessage.Length == 0 ? _readingTime.Text : _powerMessage);
    }
    void UpdatePower()
    {
        PowerNumber();
        if (_powerPlot == null || _powerInk == null) return;
        var graph = _powerPlot;
        graph.Children.Clear();
        var now = DateTimeOffset.Now;
        var samples = _history.Plot(now, graph.Width - 12).ToArray();
        // The display buckets are averages. Drive the tip and edge from the exact live sample.
        var latest = _history.Samples.LastOrDefault();
        bool live = latest != null && double.IsFinite(latest.Watts) && _powerMessage.Length == 0 &&
            samples.Length > 0 && samples[^1].At == latest.At;
        if (live) samples[^1] = latest!;
        double max = Math.Max(1000, samples.Select(p => p.Watts).Where(double.IsFinite).DefaultIfEmpty().Max());
        Point PlotPoint(Reading p) => new(6 + (graph.Width - 12) * (1 - (now - p.At).TotalHours),
            graph.Height - 5 - Math.Max(0, p.Watts) / max * (graph.Height - 10));
        Draw(graph, samples.Select(PlotPoint), Dark ? "DCDFE6" : "414752", stroke: _powerInk.Line, wash: _powerInk.Wash);
        if (!live || _draft != null || !AppWindow.IsVisible || _closed)
        {
            StopPowerEdge();
            _powerInk.Apply(PowerTone.At(0));
            return;
        }
        Point end = PlotPoint(latest!);
        graph.At(new Ellipse { Fill = _powerInk.Marker, IsHitTestVisible = false }, end.X-5.75, end.Y-5.75, 11.5, 11.5);
        graph.At(new Ellipse { Fill = _powerInk.Center, IsHitTestVisible = false }, end.X-4.6, end.Y-4.6, 9.2, 9.2);
        bool animate = CardMotion;
        if (latest!.Watts <= PowerTone.Start && (_powerEdge == null || !animate))
        {
            StopPowerEdge();
            _powerInk.Apply(PowerTone.At(0));
            return;
        }
        var marker = new Vector2((float)(Canvas.GetLeft(graph)+end.X), (float)(Canvas.GetTop(graph)+end.Y));
        _powerEdge ??= new PowerEdge(_powerLayers, tone => _powerInk?.Apply(tone), StopPowerEdge);
        _powerEdge.Update(_boxes[Layout.Shelly], marker, latest.Watts, animate);
    }
}
