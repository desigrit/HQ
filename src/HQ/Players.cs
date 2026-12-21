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

    static Canvas Sky(int code, double size)
    {
        var c = new Canvas { Width = size, Height = size };
        bool rain = code >= 51 && code < 71 || code >= 80 && code < 85 || code >= 95;
        bool snow = code is >= 71 and <= 77 or 85 or 86;
        void Disc(double x, double y, double d, string color) => c.At(new Ellipse { Fill = Brush(color) }, x * size, y * size, d * size, d * size);
        void Stroke(double x, double y, double a, double b, double thick, string color) => c.Children.Add(new Line
        {
            X1 = x * size,
            Y1 = y * size,
            X2 = a * size,
            Y2 = b * size,
            Stroke = Brush(color),
            StrokeThickness = Math.Max(1.8, size * thick),
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        });
        if (code < 3)
        {
            double x = code == 0 ? .5 : .63, y = code == 0 ? .5 : .39, r = code == 0 ? .267 : .20;
            for (int j = 0; j < 8; j++)
            {
                double angle = j * Math.PI / 4, dx = Math.Cos(angle), dy = Math.Sin(angle);
                Stroke(x + dx * (r + .078), y + dy * (r + .078), x + dx * (r + .16), y + dy * (r + .16), .049, "E9A42E");
            }
            Disc(x - r, y - r, r * 2, "FFC34C");
        }
        if (code > 0)
        {
            double y = rain || snow || code is 45 or 48 ? .06 : code < 3 ? .255 : .18;
            Point P(double x, double dy) => new(x * size, (y + dy) * size);
            var cloud = new PathFigure { StartPoint = P(.265, .62), IsClosed = true };
            void Curve(double ax, double ay, double bx, double by, double ex, double ey) =>
                cloud.Segments.Add(new BezierSegment { Point1 = P(ax, ay), Point2 = P(bx, by), Point3 = P(ex, ey) });
            Curve(-.004, .62, -.036, .26, .198, .21);
            Curve(.255, -.085, .698, -.051, .732, .235);
            Curve(1.02, .235, 1.018, .62, .752, .62);
            var mist = new LinearGradientBrush { StartPoint = new(.4, 0), EndPoint = new(.6, 1) };
            mist.GradientStops.Add(new GradientStop { Color = Brush(Dark ? "E2ECF5" : "B2C9DF").Color, Offset = 0 });
            mist.GradientStops.Add(new GradientStop { Color = Brush(Dark ? "A8BFD4" : "7798B7").Color, Offset = 1 });
            c.Children.Add(new Microsoft.UI.Xaml.Shapes.Path { Data = new PathGeometry { Figures = { cloud } }, Fill = mist });
            if (rain || snow)
                for (int j = 0; j < 3; j++)
                    if (snow) Disc(.23 + j * .23, .74 + (j % 2) * .09, .09, Blue);
                    else Stroke(.3 + j * .22, .75, .25 + j * .22, .88, .053, Blue);
            if (code is 45 or 48) { Stroke(.14, .77, .76, .77, .05, Muted); Stroke(.28, .89, .86, .89, .05, Muted); }
        }
        return c;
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
        bool small = w < 485;
        double bottom = h > 400 ? 168 : small ? 114 : 106, y = h - bottom - 15;
        c.Heading(Mark.Pin, place.Name.Split(',')[0], w, small ? 153 : 198);
        c.Label($"H {f.High}°   L {f.Low}°", w - 180, 13, 156, 40, small ? 17 : 19, Muted, false, TextAlignment.Right);
        double size = Math.Min(small ? 74 : 110, y - 65);
        var current = new StackPanel { Orientation = Orientation.Horizontal, Spacing = small ? 12 : 22,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        current.Children.Add(Sky(f.Code, size));
        current.Children.Add(Text(f.Degrees + "°", small ? 48 : Math.Min(76, size * .82), Ink, true));
        var condition = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center, MaxWidth = small ? 123 : 202 };
        var summary = Text(_weatherStale ? "Last forecast" : Forecast.Description(f.Code), small ? 16 : 22, Ink, true);
        summary.TextWrapping = TextWrapping.Wrap; summary.MaxLines = 2;
        condition.Children.Add(summary);
        condition.Children.Add(Text("Open-Meteo", small ? 14 : 16, Muted));
        current.Children.Add(condition);
        c.At(new Grid { Children = { current } }, 10, 53, w - 20, y - 58);
        var forecast = new Canvas { Width = w - 32, Height = bottom };
        var strip = c.At(Btn(_days ? "Show the next four hours" : "Show the next four days", () =>
        {
            _days = !_days;
            WeatherTile();
            if (Motion && c.Children.Last() is Button updated) Animate(updated, "Opacity", .52, 1, 210);
        }, bg: Clear), 16, y, w - 32, bottom);
        strip.CornerRadius = new(18); strip.Content = forecast;
        forecast.At(Round(EdgeColor, 1), 8, 0, w - 48, 1);
        var items = _days ? f.Days : f.Hours;
        double unit = (w - 32) / 4;
        for (int i = 0; i < 4; i++)
        {
            var o = items[i]; double left = unit * i;
            string degree = o.Low == null ? $"{o.High}°" : $"{o.High}° {o.Low}°";
            double mid = bottom / 2;
            forecast.Label(o.When, left, 4, unit, 26, small ? 15 : 18, Muted, true, TextAlignment.Center);
            if (unit >= 131)
            {
                var pair = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                pair.Children.Add(Sky(o.Code, Math.Min(43, bottom - 68)));
                pair.Children.Add(Text(degree, _days ? 17 : 23, Ink, true));
                forecast.At(new Grid { Children = { pair } }, left, mid - 24, unit, 48);
            }
            else
            {
                forecast.At(Sky(o.Code, 29), left + unit / 2 - 14, mid - 28, 29, 29);
                forecast.Label(degree, left, mid + 1, unit, 26, small ? 14 : 18, Ink, true, TextAlignment.Center);
            }
            forecast.Label(o.Rain < 0 ? "" : o.Rain + "%", left, bottom - 30, unit, 25, small ? 15 : 17, Blue, false, TextAlignment.Center);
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
        c.Heading(Mark.Music, "Now playing", w, w < 448 ? 136 : 210);
        if (_track is not { } t)
        {
            c.At(Icon("\uEC4F", 59, Muted), w / 2 - 40, h / 2 - 55, 80, 78);
            c.Label("Play something on your PC", 12, h / 2 + 23, w - 24, 51, 22, Muted, false, TextAlignment.Center);
            return;
        }
        double appWidth = w < 448 ? 111 : 180;
        c.Label(t.App, w - appWidth - 24, 13, appWidth, 40, 18, Muted, false, TextAlignment.Right);
        bool wide = w >= 570 && h < 400, tall = h >= 400;
        double artSize = tall ? Math.Min(w * .35, 164) : wide ? 106 : 63, y = wide ? (h - 86 - artSize) / 2 + 28 : tall ? 100 : 60;
        var art = c.At(Round(Pad, 18), 24, y, artSize, artSize);
        var stack = new Grid { Children = { Icon("\uE8D6", artSize * .36, Muted) } }; art.Child = stack;
        if (t.Art != null)
        {
            var image = new Image { Stretch = Stretch.UniformToFill }; stack.Children.Add(image); _ = Artwork(image, t.Art);
        }
        double x = artSize + 42, end = wide ? w - 242 : w - 20;
        c.Label(t.Title, x, y + artSize * .08, end - x, artSize * .5, tall ? 34 : wide ? 30 : 22, Ink, true);
        c.Label(string.IsNullOrWhiteSpace(t.Artist) ? (t.Playing ? "Playing" : "Paused") : t.Artist, x, y + artSize * .56, end - x, artSize * .36, wide ? 21 : 18, Muted);
        double mid = wide ? w - 125 : w / 2, ty = wide ? y + artSize / 2 : tall ? h - 204 : h - 53;
        double delta = wide ? 74 : 93;
        void TransportButton(string name, int side, bool allowed, Transport action)
        {
            double d = side == 0 ? (wide ? 75 : 64) : 58;
            var button = c.At(Btn(name, () => _ = SendMedia(action), bg: side == 0 ? Accent : Clear, color: side == 0 ? Black : Ink, iconOnly: true), mid + side * delta - d / 2, ty - d / 2, d, d);
            button.CornerRadius = new(d / 2);
            button.Content = TransportMark(side, t.Playing);
            button.IsEnabled = allowed;
            button.Opacity = allowed ? 1 : .38;
        }
        TransportButton("Previous", -1, t.Previous, Transport.Previous);
        TransportButton(t.Playing ? "Pause" : "Play", 0, t.Toggle, Transport.Toggle);
        TransportButton("Next", 1, t.Next, Transport.Next);
        double trackY = wide ? h - 86 : tall ? h - 119 : 125, width = w - 48;
        var line = c.At(new Canvas { Background = Brush(Clear), ManipulationMode = ManipulationModes.None }, 24, trackY, width, 47);
        _timeline = line; line.At(Round(Dark ? "50535C" : "D3D7DD", 4), 0, 21, width, 5);
        _played = line.At(Round(Ink, 4), 0, 21, 0, 5);
        _thumb = line.At(new Ellipse { Fill = Brush(Ink) }, 0, 15.5, 16, 16); _thumb.Show(t.Seek);
        _elapsed = c.Label("", 24, trackY + 36, 160, 29, 17, Muted);
        c.Label(t.Length > 0 ? TimeLabel(t.Length) : "Live", w - 172, trackY + 36, 148, 29, 17, Muted, false, TextAlignment.Right);
        if (t.Seek)
        {
            double SeekAt(PointerRoutedEventArgs e) => Math.Clamp(e.GetCurrentPoint(line).Position.X / width, 0, 1) * t.Length;
            line.PointerPressed += (_, e) => { _seeking = true; line.CapturePointer(e.Pointer); MediaPosition(SeekAt(e)); };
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
        try { await _media.Command(action, seconds); } catch { Notice("The player could not complete that action."); }
    }
}
