using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Streams;
using Windows.UI;

namespace HQ;

internal sealed partial class MainWindow
{
    bool _days, _weatherStale;
    Forecast? _forecast;
    string _weatherStatus = "Refreshing forecast";
    void Empty(Canvas c, Box b, string title, string action, int page, string glyph)
    {
        double y = b.Height / 2 - 62;
        c.At(Icon(glyph, 38, Muted), b.Width / 2 - 26, y, 52, 48);
        c.Label(title, 10, y + 51, b.Width - 20, 39, 21, Muted, false, TextAlignment.Center);
        c.At(Btn(action, () => Settings(page), size: 20), b.Width / 2 - 113, y + 104, 226, 55);
    }

    // Original artwork uses a 120 by 100 view box shared by current conditions and the four slots.
    static Viewbox Sky(int code, double width)
    {
        var c = new Canvas { Width = 120, Height = 100 };
        bool rain = code is >= 51 and < 71 or >= 80 and < 85 or >= 95;
        bool snow = code is >= 71 and <= 77 or 85 or 86;
        bool fog = code is 45 or 48;
        static LinearGradientBrush Shade(string first, string last, string? middle = null)
        {
            var brush = new LinearGradientBrush { StartPoint = new(.25, 0), EndPoint = new(.6, 1) };
            brush.GradientStops.Add(new GradientStop { Color = Brush(first).Color, Offset = 0 });
            if (middle != null) brush.GradientStops.Add(new GradientStop { Color = Brush(middle).Color, Offset = .54 });
            brush.GradientStops.Add(new GradientStop { Color = Brush(last).Color, Offset = 1 });
            return brush;
        }
        void Stroke(double x, double y, double a, double b, double thick, string color) =>
            c.Children.Add(new Line { X1 = x, Y1 = y, X2 = a, Y2 = b, Stroke = Brush(color),
                StrokeThickness = thick, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
        void Cloud(double x, double y, double scale, bool back)
        {
            var bank = new PathFigure { StartPoint = new(27, 84), IsClosed = true };
            void Arc(double r, double ax, double ay, bool large = false) => bank.Segments.Add(new ArcSegment
            {
                Size = new(r, r), Point = new(ax, ay), SweepDirection = SweepDirection.Clockwise, IsLargeArc = large
            });
            Arc(19, 25, 46); Arc(26.5, 76, 50); Arc(17, 79, 84, true);
            c.Children.Add(new Microsoft.UI.Xaml.Shapes.Path
            {
                Data = new PathGeometry { Figures = { bank } },
                Fill = back ? Shade("D2DEEF", "869EBB") : Dark ? Shade("FFFFFF", "BDCDE2", "E6EEF8") : Shade("E2EEFC", "89A6C5"),
                RenderTransform = new CompositeTransform { ScaleX = scale, ScaleY = scale, TranslateX = x, TranslateY = y }
            });
        }
        if (code < 3)
        {
            double x = code == 0 ? 60 : 78, y = code == 0 ? 50 : 39, s = code == 0 ? 1.02 : .84;
            for (int i = 0; i < 8; i++)
            {
                double angle = i * Math.PI / 4, dx = Math.Cos(angle) * s, dy = Math.Sin(angle) * s;
                Stroke(x + dx * 34, y + dy * 34, x + dx * 42, y + dy * 42, 5 * s, "FBB732");
            }
            c.At(new Ellipse { Fill = Shade("FFDF71", "FF9F26") }, x - s * 27, y - s * 27, s * 54, s * 54);
            if (code > 0) Cloud(0, 0, 1, false);
        }
        else if (rain || snow || fog)
        {
            Cloud(33, -5, .8, true); Cloud(3, -7, .92, false);
            if (fog) { Stroke(27, 79, 94, 79, 5, Muted); Stroke(36, 91, 83, 91, 5, Muted); }
            else for (int k = 0; k < 3; k++)
            {
                double x = 34 + 20 * k;
                if (snow) c.At(new Ellipse { Fill = Brush(Blue) }, x - 5, k == 1 ? 87 : 79, 9, 9);
                else Stroke(x, 79, x - (k == 1 ? 6 : 4), k == 1 ? 94 : 89, 6, "509DDA");
            }
        }
        else { Cloud(35, -3, .8, true); Cloud(0, 3, 1, false); }
        return new Viewbox { Width = width, Height = width * 5 / 6, Child = c, IsHitTestVisible = false };
    }

    static Viewbox RainDrop()
    {
        var drop = new PathFigure { StartPoint = new(6, 0), IsClosed = true };
        drop.Segments.Add(new BezierSegment { Point1 = new(6, 0), Point2 = new(0, 7), Point3 = new(0, 10) });
        drop.Segments.Add(new ArcSegment { Size = new(6, 6), Point = new(12, 10), SweepDirection = SweepDirection.Counterclockwise });
        drop.Segments.Add(new BezierSegment { Point1 = new(12, 7), Point2 = new(6, 0), Point3 = new(6, 0) });
        return new Viewbox { Width = 10, Height = 14, Child = new Microsoft.UI.Xaml.Shapes.Path
            { Data = new PathGeometry { Figures = { drop } }, Fill = Brush(Blue) } };
    }
    void WeatherTile()
    {
        var c = _panels[4]; c.Children.Clear();
        if (!_boxes.TryGetValue(4, out var b)) return;
        double w = b.Width, h = b.Height;
        var place = _prefs.Location;
        if (place == null || _forecast == null)
        {
            c.Heading(Mark.Cloud, "Weather", w);
            Empty(c, b, place == null ? "Choose your forecast location" : _weatherStatus, place == null ? "Choose city" : "Weather settings", 2, "\uE753");
            return;
        }
        var f = _forecast;
        bool small = w < 485, shortCard = h < 284, tall = h >= 460;
        double bottom = tall ? 172 : shortCard ? 103 : small ? 120 : 111, y = h - bottom - (shortCard ? 8 : 13);
        c.Heading(Mark.Pin, place.Name.Split(',')[0], w, small ? 144 : 180);
        var range = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5,
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        for (int i = 0; i < 2; i++)
        {
            range.Children.Add(Icon(i == 0 ? "\uE74A" : "\uE74B", small ? 14 : 17, Muted));
            range.Children.Add(Text($"{(i == 0 ? f.High : f.Low)}°", small ? 17 : 22, Muted));
        }
        c.At(new Grid { Children = { range } }, w - 164, 13, 140, 40);
        double center = (y + 53) / 2, size = Math.Min(tall ? 222 : small ? 102 : 134, (y - 54) * 1.13);
        double degrees = Math.Min(tall ? 105 : small ? 60 : 76, y - 84);
        double sumHeight = Math.Min(y - 54, degrees + 30);
        c.Label(f.Degrees + "°", 21, center - sumHeight / 2 - 5, w - size - 40, sumHeight - 22, degrees, Ink, true).Type(550, -35);
        c.Label(_weatherStale ? "Last forecast" : Forecast.Description(f.Code), 23, center + sumHeight / 2 - 30, w - size - 30,
            30, small || shortCard ? 18 : 22, Ink, true);
        c.At(Sky(f.Code, size), w - size - 22, center - size * 5 / 12, size, size * 5 / 6);
        var forecast = new Canvas { Width = w - 32, Height = bottom };
        var strip = c.At(Btn(_days ? "Show the next four hours" : "Show the next four days", () =>
        {
            _days = !_days;
            WeatherTile();
            if (c.Children.Last() is Button updated) Arrive(updated, _days ? 12 : -12);
        }, bg: Clear), 16, y, w - 32, bottom);
        strip.CornerRadius = new(18); strip.Content = forecast;
        AutomationProperties.SetHelpText(strip, "Forecast by Open-Meteo");
        ToolTipService.SetToolTip(strip, _days ? "Switch to hours" : "Switch to days");
        forecast.At(Round(EdgeColor, 1), 8, 0, w - 48, 1);
        var items = _days ? f.Days : f.Hours;
        double unit = (w - 32) / 4;
        // Pick one format for the entire strip. The longest temperature pair
        // determines whether icons fit alongside the values at this width.
        double iconWidth = unit >= 140 ? 44 : 32;
        double valueSize = _days ? 17 : unit < 120 ? 18 : 21;
        string Value(Outlook item) => item.Low == null ? $"{item.High}°" : $"{item.High}° {item.Low}°";
        bool paired = items.All(item =>
        {
            var value = Text(Value(item), valueSize, Ink, true);
            value.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return value.DesiredSize.Width + iconWidth + 14 <= unit;
        });
        for (int i = 0; i < 4; i++)
        {
            var o = items[i]; double left = unit * i;
            string degree = Value(o);
            double mid = bottom / 2, step = Math.Min(32, (bottom - 6) / 4);
            forecast.Label(o.When, left, paired ? mid - 48 : mid - 2 * step, unit, paired ? 26 : step, small ? 16 : 18, Muted, true, TextAlignment.Center);
            if (paired)
            {
                var pair = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                pair.Children.Add(Sky(o.Code, iconWidth));
                pair.Children.Add(Text(degree, valueSize, Ink, true));
                forecast.At(new Grid { Children = { pair } }, left, mid - 21, unit, 42);
            }
            else
            {
                double icon = Math.Min(32, (step - 2) * 1.2);
                forecast.At(Sky(o.Code, icon), left + (unit - icon) / 2, mid - step + 1, icon, icon * 5 / 6);
                // A down-only Viewbox arranges short values at its origin. Give
                // the text a full column and center it on the icon's axis.
                var value = forecast.Label(degree, left + 2, mid, unit - 4, step,
                    small ? 16 : 18, Ink, true, TextAlignment.Center);
                value.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                if (value.DesiredSize.Width > unit - 6)
                    value.FontSize *= (unit - 6) / value.DesiredSize.Width;
            }
            if (o.Rain >= 0)
            {
                var rain = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                rain.Children.Add(RainDrop());
                rain.Children.Add(Text(o.Rain + "%", small ? 16 : 17, Blue).Type(550, -12));
                forecast.At(new Grid { Children = { rain } }, left, paired ? mid + 23 : mid + step, unit, paired ? 26 : step);
            }
        }
    }

    Track? _track;
    DateTimeOffset _trackUpdated;
    bool _seeking;
    TextBlock? _elapsed;
    Canvas? _timeline;
    Border? _played;
    Ellipse? _thumb;
    static string TimeLabel(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Clamp(seconds, 0, 3600000));
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }
    async Task Artwork(Image image, byte[] bytes)
    {
        try
        {
            using var file = new InMemoryRandomAccessStream();
            using var writer = new DataWriter(file);
            writer.WriteBytes(bytes); await writer.StoreAsync(); writer.DetachStream(); file.Seek(0);
            var bmp = new BitmapImage { DecodePixelWidth = 256 }; await bmp.SetSourceAsync(file); image.Source = bmp;
        }
        catch { image.Show(false); }
    }
    // The reference cover is the fallback only. Windows artwork replaces it when available.
    static Viewbox Landscape()
    {
        var sky = new Canvas { Width = 100, Height = 100, IsHitTestVisible = false };
        var evening = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(.22, 1) };
        evening.GradientStops.Add(new GradientStop { Color = Brush("8275A1").Color, Offset = 0 });
        evening.GradientStops.Add(new GradientStop { Color = Brush("F59E80").Color, Offset = .52 });
        evening.GradientStops.Add(new GradientStop { Color = Brush("FFDF98").Color, Offset = 1 });
        sky.Background = evening;
        sky.At(new Ellipse { Fill = Brush("FFEDC2") }, 49, 21, 26, 26);
        void Shape(string fill, params Point[] points)
        {
            var polygon = new Polygon { Fill = Brush(fill), Points = new PointCollection() };
            foreach (var point in points) polygon.Points.Add(point);
            sky.Children.Add(polygon);
        }
        Shape("9E6480", new(0, 43), new(14, 39), new(25, 45), new(32, 44), new(44, 51), new(60, 49),
            new(76, 43), new(81, 45), new(100, 35), new(100, 100), new(0, 100));
        Shape("67557E", new(0, 42), new(16, 47), new(29, 54), new(46, 59), new(62, 56), new(85, 49),
            new(100, 49), new(100, 100), new(0, 100));
        var water = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(0, 1) };
        water.GradientStops.Add(new GradientStop { Color = Brush("FFC493").Color, Offset = 0 });
        water.GradientStops.Add(new GradientStop { Color = Brush("6C679D").Color, Offset = 1 });
        sky.At(new Border { Background = water }, 0, 60, 100, 40);
        foreach (var (x, y, length) in new[] { (56, 60, 13), (59, 63, 15), (54, 67, 12), (62, 71, 9), (53, 74, 16) })
            Shape("FFE4A7", new(x, y), new(x + length, y), new(x + length - 4, y + 1), new(x + 1, y + 1));
        Shape("403B62", new(0, 53), new(16, 56), new(31, 64), new(50, 70), new(39, 72), new(60, 75), new(20, 81), new(0, 81));
        Shape("292C4B", new(100, 62), new(73, 77), new(40, 83), new(14, 87), new(0, 85), new(0, 100), new(100, 100));
        return new Viewbox { Child = sky };
    }

    static Canvas TransportMark(int side, bool playing)
    {
        var glyph = new Canvas { Width = 32, Height = 32, IsHitTestVisible = false };
        if (side == 0 && playing)
        {
            glyph.At(Round(Black, 2), 6, 4, 7, 24);
            glyph.At(Round(Black, 2), 19, 4, 7, 24);
        }
        else
        {
            string color = side == 0 ? Black : Ink;
            var shape = new Polygon { Fill = Brush(color), Stroke = Brush(color), StrokeThickness = 3, StrokeLineJoin = PenLineJoin.Round };
            shape.Points = side == 0 ? new PointCollection { new(9, 5), new(26, 16), new(9, 27) }
                : new PointCollection { new(6, 7), new(20, 16), new(6, 25) };
            glyph.Children.Add(shape);
            if (side != 0) glyph.At(Round(color, 2), 22, 5, 4, 22);
            if (side < 0) glyph.RenderTransform = new ScaleTransform { CenterX = 16, ScaleX = -1 };
        }
        return glyph;
    }
    void MediaTile()
    {
        var c = _panels[2]; c.Children.Clear(); _timeline = null; _seeking = false;
        if (!_boxes.TryGetValue(2, out var b)) return;
        double w = b.Width, h = b.Height;
        double appWidth = w < 448 ? 111 : 164;
        c.Heading(Mark.Playback, _track == null ? "Now playing" : _track.Playing ? "Playing" : "Paused", w, _track == null ? 24 : appWidth + 34);
        if (_track is not { } t)
        {
            c.At(Icon("\uEC4F", 59, Muted), w / 2 - 40, h / 2 - 55, 80, 78);
            c.Label("Play something on your PC", 12, h / 2 + 23, w - 24, 51, 22, Muted, false, TextAlignment.Center);
            return;
        }
        c.Label(t.App, w - appWidth - 24, 13, appWidth, 40, 19, Muted, false, TextAlignment.Right);
        bool tall = h >= 500, wide = w >= 570 && !tall, tight = !wide && h < 276;
        bool column = tall && w < 560;
        double artSize = column ? Math.Clamp(h - 410, 90, 172) : tall ? 164 : wide ? Math.Min(h - 158, 108) : tight ? 62 : 76;
        double y = column ? 64 : wide ? (h - artSize) / 2 - 11 : tall ? Math.Min(100, h - 433) : 55;
        var art = c.At(Round(Pad, 16), column ? (w - artSize) / 2 : 24, y, artSize, artSize);
        var stack = new Grid { Children = { Landscape() } }; art.Child = stack;
        if (t.Art != null)
        {
            var image = new Image { Stretch = Stretch.UniformToFill }; stack.Children.Add(image); _ = Artwork(image, t.Art);
        }
        double x = column ? 24 : artSize + 40, end = wide ? w - 253 : w - 24;
        double mid = wide ? w - 135 : w / 2, ty = wide ? y + artSize / 2 : column ? h - 176 : tall ? h - 204 : tight ? h - 96 : h - 53;
        var align = column ? TextAlignment.Center : TextAlignment.Left;
        var title = Text(t.Title, column ? 30 : tall ? 38 : wide ? 32 : 24, Ink, true, align);
        if (column) { title.TextWrapping = TextWrapping.Wrap; title.MaxLines = 2; }
        string artist = string.IsNullOrWhiteSpace(t.Artist) ? (t.Playing ? "Playing" : "Paused") : t.Artist;
        var lines = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center,
            Children = { title, Text(artist, column ? 21 : tall ? 26 : wide ? 22 : 18, Muted, false, align) } };
        c.At(new Grid { Children = { lines } }, x, column ? y + artSize : y + artSize / 2 - 44,
            end - x, column ? ty - 54 - y - artSize : 88);
        double delta = wide ? 81 : 93;
        void TransportButton(string name, int side, bool allowed, Transport action)
        {
            double d = side == 0 ? (wide ? 80 : tall ? 102 : tight ? 56 : 62) : 58;
            var button = c.At(Btn(name, () => _ = SendMedia(action), bg: side == 0 ? Accent : Clear, color: side == 0 ? Black : Ink, iconOnly: true), mid + side * delta - d / 2, ty - d / 2, d, d);
            button.CornerRadius = new(d / 2);
            button.Content = TransportMark(side, t.Playing);
            button.IsEnabled = allowed;
            button.Opacity = allowed ? 1 : .38;
        }
        TransportButton("Previous", -1, t.Previous, Transport.Previous);
        TransportButton(t.Playing ? "Pause" : "Play", 0, t.Toggle, Transport.Toggle);
        TransportButton("Next", 1, t.Next, Transport.Next);
        double trackY = wide ? h - 80 : column ? h - 92 : tall ? h - 119 : tight ? h - 66 : (h - 276) * .5 + 128, width = w - 56;
        if (t.Seek && t.Length > 0)
        {
            var seek = c.At(Btn("Seek forward five seconds", () => Step(5), bg: Clear, iconOnly: true), 28, trackY, width, 47);
            AutomationProperties.SetHelpText(seek, "Use Left or Right to seek five seconds.");
            void Step(int delta)
            {
                if (_track is not { Seek: true } current) return;
                var now = current.Position + (current.Playing ? (DateTimeOffset.UtcNow - _trackUpdated).TotalSeconds : 0);
                _ = SendMedia(Transport.Seek, Math.Clamp(now + delta, 0, current.Length));
            }
            seek.KeyDown += (_, e) =>
            {
                if (e.Key is not (VirtualKey.Left or VirtualKey.Right)) return;
                Step(e.Key == VirtualKey.Left ? -5 : 5); e.Handled = true;
            };
        }
        var line = c.At(new Canvas { Background = Brush(Clear), ManipulationMode = ManipulationModes.None }, 28, trackY, width, 47);
        _timeline = line; line.At(Round(Dark ? "797F89" : "8C919B", 4), 0, 21, width, 5);
        _played = line.At(Round(Ink, 4), 0, 21, 0, 5);
        _thumb = line.At(new Ellipse { Fill = Brush(Ink) }, 0, 15.5, 16, 16); _thumb.Show(t.Seek);
        _elapsed = c.Label("", 28, trackY + 36, 132, 29, 18, Muted).Tabular();
        c.Label(t.Length > 0 ? TimeLabel(t.Length) : "Live", w - 160, trackY + 36, 132, 29, 18, Muted, false, TextAlignment.Right).Tabular();
        if (t.Seek)
        {
            double SeekAt(PointerRoutedEventArgs e) => Math.Clamp(e.GetCurrentPoint(line).Position.X / width, 0, 1) * t.Length;
            line.PointerPressed += (_, e) => { _seeking = true; line.CapturePointer(e.Pointer); MediaPosition(SeekAt(e)); Bounce(_thumb, .18f); };
            line.PointerMoved += (_, e) => { if (_seeking) MediaPosition(SeekAt(e)); };
            line.PointerReleased += (_, e) =>
            {
                if (!_seeking) return;
                _seeking = false; line.ReleasePointerCapture(e.Pointer); _ = SendMedia(Transport.Seek, SeekAt(e));
            };
            line.PointerCaptureLost += (_, _) => _seeking = false;
        }
        MediaPosition();
    }
    void MediaPosition(double? at = null)
    {
        if (_timeline == null || _track is not { } t || (_seeking && at == null)) return;
        var s = at ?? (t.Position + (t.Playing ? (DateTimeOffset.UtcNow - _trackUpdated).TotalSeconds : 0));
        var x = t.Length > 0 ? Math.Clamp(s / t.Length, 0, 1) * _timeline.Width : 0;
        _played!.Width = x;
        Canvas.SetLeft(_thumb!, Math.Clamp(x - 8, 0, _timeline.Width - 16));
        _elapsed!.Text = TimeLabel(t.Length > 0 ? Math.Min(t.Length, s) : s);
    }
    async Task SendMedia(Transport action, double seconds = 0)
    {
        try { await _media.Command(action, seconds); } catch { CardNotice(2, "Player unavailable. Try again."); }
    }
}
