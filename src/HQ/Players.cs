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
            double x = code == 0 ? .5 : .63, y = code == 0 ? .5 : .39, r = code == 0 ? .267 : .217;
            for (int j = 0; j < 8; j++)
            {
                double angle = j * Math.PI / 4, dx = Math.Cos(angle), dy = Math.Sin(angle);
                Stroke(x + dx * (r + .078), y + dy * (r + .078), x + dx * (r + .16), y + dy * (r + .16), .049, "E9A42E");
            }
            Disc(x - r, y - r, r * 2, "FFC34C");
        }
        if (code > 0)
        {
            double y = rain || snow || code is 45 or 48 ? .08 : .22;
            var cloud = Dark ? "CBD8E5" : "9AB3C8";
            Disc(.07, y + .22, .35, cloud); Disc(.24, y, .53, cloud); Disc(.53, y + .18, .39, cloud);
            c.At(Round(cloud, 1), .235 * size, (y + .29) * size, .5 * size, .28 * size);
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
            c.Label("Weather", 24, 10, w - 48, 42, 24, Ink, true);
            Empty(c, b, place == null ? "Choose your forecast location" : _weatherStatus, place == null ? "Choose city" : "Weather settings", 2, "\uE753");
            return;
        }
        var f = _forecast;
        bool small = w < 485;
        double bottom = h > 400 ? 176 : 116, y = h - bottom - 14, scale = Math.Min(1.5, (y - 47) / 98);
        c.Label(place.Name.Split(',')[0], 21, 8, w - (small ? 172 : 200), 39, small ? 20 : 24, Ink, true);
        c.Label($"H {f.High}°   L {f.Low}°", w - 180, 10, 157, 35, small ? 17 : 20, Muted, false, TextAlignment.Right);
        double size = Math.Min(small ? 77 : 132, y - 48);
        var icon = Sky(f.Code, size);
        c.At(icon, 18, 45 + (y - 45 - size) / 2, size, size);
        double tx = 22 + size, ty = (y + 45) / 2, tw = Math.Min(175, w * .33);
        c.Label(f.Degrees + "°", tx, ty - 54, tw, 108, small ? 48 : Math.Min(78, 69 * scale), Ink, true, TextAlignment.Center);
        double extra = tx + tw;
        c.Label(_weatherStale ? "Last forecast" : Forecast.Description(f.Code), extra, ty - 31, w - extra - 8, 39, small ? 15 : 21, Muted, true);
        c.Label("Open-Meteo", extra, ty + 3, w - extra - 8, 28, small ? 14 : 17, Muted);
        var forecast = new Canvas { Width = w - 32, Height = bottom };
        var strip = c.At(Btn(_days ? "Show the next four hours" : "Show the next four days", () => { _days = !_days; WeatherTile(); }, bg: Pad), 16, y, w - 32, bottom);
        strip.CornerRadius = new(19); strip.Content = forecast;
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
                double s = Math.Min(47, bottom - 68);
                forecast.At(Sky(o.Code, s), left + unit * .09, mid - s / 2, s, s);
                forecast.Label(degree, left + unit * .42, mid - 20, unit * .58, 40, _days ? 17 : 22, Ink, true, TextAlignment.Center);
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
    void MediaTile()
    {
        var c = _panels[2]; c.Children.Clear(); _timeline = null; _seeking = false;
        if (!_boxes.TryGetValue(2, out var b)) return;
        double w = b.Width, h = b.Height;
        c.Label("Now playing", 24, 10, w - 175, 40, 24, Ink, true);
        if (_track is not { } t)
        {
            c.At(Icon("\uEC4F", 59, Muted), w / 2 - 40, h / 2 - 55, 80, 78);
            c.Label("Play something on your PC", 12, h / 2 + 23, w - 24, 51, 22, Muted, false, TextAlignment.Center);
            return;
        }
        c.Label(t.App, w - 175, 10, 151, 40, 20, Muted, true, TextAlignment.Right);
        bool wide = w >= 570 && h < 400, tall = h >= 400;
        double artSize = tall ? Math.Min(w * .35, 164) : wide ? 100 : 69, y = wide ? (h - 86 - artSize) / 2 + 24 : tall ? 100 : 51;
        var art = c.At(Round(Pad, 16), 22, y, artSize, artSize);
        var stack = new Grid { Children = { Icon("\uE8D6", artSize * .4, Muted) } }; art.Child = stack;
        if (t.Art != null)
        {
            var image = new Image { Stretch = Stretch.UniformToFill }; stack.Children.Add(image); _ = Artwork(image, t.Art);
        }
        double x = artSize + 37, end = wide ? w - 227 : w - 16;
        c.Label(t.Title, x, y + artSize * .08, end - x, artSize * .5, tall ? 34 : wide ? 27 : 22, Ink, true);
        c.Label(string.IsNullOrWhiteSpace(t.Artist) ? (t.Playing ? "Playing" : "Paused") : t.Artist, x, y + artSize * .56, end - x, artSize * .36, wide ? 21 : 18, Muted);
        double mid = wide ? w - 125 : w / 2, ty = wide ? y + artSize / 2 : tall ? h - 204 : h - 53;
        double delta = wide ? 74 : 93;
        void TransportButton(string name, string glyph, int side, bool allowed, Transport action)
        {
            double d = side == 0 ? (wide ? 75 : 64) : 58;
            var button = c.At(ActionIcon(name, glyph, () => _ = SendMedia(action), side == 0 ? 31 : 26, side == 0 ? Ink : Clear, side == 0 ? Bg : Ink), mid + side * delta - d / 2, ty - d / 2, d, d);
            button.CornerRadius = new(d / 2);
            button.IsEnabled = allowed;
        }
        TransportButton("Previous", "\uE892", -1, t.Previous, Transport.Previous);
        TransportButton(t.Playing ? "Pause" : "Play", t.Playing ? "\uE769" : "\uE768", 0, t.Toggle, Transport.Toggle);
        TransportButton("Next", "\uE893", 1, t.Next, Transport.Next);
        double trackY = wide ? h - 86 : tall ? h - 119 : 125, width = w - 48;
        var line = c.At(new Canvas { Background = Brush(Clear), ManipulationMode = ManipulationModes.None }, 24, trackY, width, 47);
        _timeline = line; line.At(Round(Pad, 4), 0, 20, width, 7);
        _played = line.At(Round(Teal, 4), 0, 20, 0, 7);
        _thumb = line.At(new Ellipse { Fill = Brush(Teal) }, 0, 14, 19, 19); _thumb.Show(t.Seek);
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
        Canvas.SetLeft(_thumb!, Math.Clamp(x - 9, 0, _timeline.Width - 19));
        _elapsed!.Text = TimeLabel(t.Length > 0 ? Math.Min(t.Length, s) : s);
    }
    async Task SendMedia(Transport action, double seconds = 0)
    {
        try { await _media.Command(action, seconds); } catch { Notice("The player could not complete that action."); }
    }
}
