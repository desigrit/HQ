namespace HQ;

internal sealed partial class MainWindow
{
    BridgeState _home = new([], []);
    string? _palette, _sliding;
    int _lampPage;
    readonly Dictionary<string, object> _writes = [];
    readonly Dictionary<string, DateTimeOffset> _optimistic = [];
    bool _writing, _hueOffline;
    TextBlock? _onCount;
    void LightsTile()
    {
        if (_sliding != null) return;
        var c = _panels[1]; c.Children.Clear(); _onCount = null;
        if (!_boxes.TryGetValue(1, out var b)) return;
        double w = b.Width, h = b.Height;
        var lamps = _prefs.Pins.Select(key => _home.Lights.FirstOrDefault(l => l.Key == key)).OfType<Light>().ToArray();
        if (_palette != null && lamps.FirstOrDefault(l => l.Key == _palette) is { } target) { Palette(c, target, w, h); return; }
        c.Heading(Mark.Bulb, "Favorite lights", w, 115);
        if (lamps.Length == 0)
        {
            bool paired = _prefs.HueKey.Length > 0;
            Empty(c, b, !paired ? "Connect your Hue Bridge" : _hueOffline ? "Bridge offline" : _prefs.Pins.Count == 0 ? "No pinned favorites" : "Connecting to Hue",
                !paired ? "Pair Bridge" : "Choose favorites", 1, "\uEA80"); return;
        }
        // Keep a single list at the balanced width. The label, dimmer and switch share one swipe surface.
        int columns = Math.Min((int)Math.Max(1, (w - 12) / 530), (lamps.Length + 2) / 3);
        double width = Math.Min(726, (w - 48 - 36 * (columns - 1)) / columns);
        bool wide = width >= 426;
        if (!wide) width = Math.Min(298, width + 8);
        int capacity = Math.Max(3, (int)((h - 66) / (wide ? 58 : 69)));
        int rows = Math.Clamp((lamps.Length + columns - 1) / columns, 2, capacity);
        double gap = wide ? 4 : 8;
        double height = Math.Min(wide ? 88 : 115, (h - 75 - (rows - 1) * gap) / rows);
        int per = columns * rows;
        _lampPage = Math.Clamp(_lampPage, 0, (lamps.Length - 1) / per);
        if (lamps.Length > per)
        {
            c.At(ActionIcon("Previous favorites", "\uE76B", () => { _lampPage--; LightsTile(); }, 21), w - 114, 7, 49, 48).IsEnabled = _lampPage > 0;
            c.At(ActionIcon("Next favorites", "\uE76C", () => { _lampPage++; LightsTile(); }, 21), w - 63, 7, 49, 48).IsEnabled = (_lampPage + 1) * per < lamps.Length;
        }
        else _onCount = c.Label(_hueOffline ? "Offline" : $"{lamps.Count(l => l.On)} on", w - 114, 13, 90, 40, 18, _hueOffline ? Orange : Muted, false, TextAlignment.Right);
        int n = 0;
        double start = (w - width * columns - 36 * (columns - 1)) / 2;
        foreach (var l in lamps.Skip(_lampPage * per).Take(per))
        {
            double x = start + (n % columns) * (width + 36);
            double y = 59 + n / columns * (height + gap);
            if (wide && n >= columns) c.At(Round(EdgeColor, 0), x, y - gap / 2, width, 1);
            Lamp(c, l, x, y, width, height, wide); n++;
        }
    }

    void Lamp(Canvas host, Light light, double x, double y, double w, double h, bool wide)
    {
        bool compact = h < 77, on = light.On;
        int level = light.Level ?? 100;
        var row = host.At(new Canvas { Background = Brush(Clear) }, x, y, w, h);
        double railX = w - (wide ? 58 : 74);
        double end = railX - 116;
        double trackW = wide ? Math.Min(298, end - Math.Min(166, w * .267)) : w;
        double trackH = wide ? 10 : h;
        double trackX = wide ? end - trackW : 0;
        double cy = h / 2;
        string amber = Dark ? "FFCE60" : "D7981E";
        var outer = row.At(Round(wide ? (Dark ? "484B52" : "DFE2E6") : Pad, wide ? 5 : compact ? 16 : 22),
            trackX, cy - trackH / 2, trackW, trackH);
        var track = new Canvas(); outer.Child = track;
        var fill = track.At(Round(wide ? amber : Dark ? "655438" : "FFE19A", wide ? 5 : 0), 0, 0, 0, trackH);
        var thumb = new Ellipse { Fill = Brush(amber), Stroke = Brush(Card), StrokeThickness = 3 };
        if (wide)
        {
            row.At(thumb, 0, cy - 12, 24, 24);
            outer.Show(light.Level.HasValue);
            thumb.Show(light.Level.HasValue);
        }
        var name = wide ? row.Label(light.Name, 0, 0, trackX - 18, h, w < 490 ? 20 : 22, Ink, true)
            : row.Label(light.Name, 16, compact ? 0 : cy - 36, w - 94, compact ? h * .51 : 39, compact ? 18 : 23, Ink, true);
        name.MaxLines = 1;
        double dy = wide ? cy : compact ? h * .70 : cy + 16;
        double font = wide ? 19 : compact ? 15 : 17;
        double pctX = wide ? end + 12 : 16;
        var pct = row.Label("", pctX, dy - 15, 54, 30, font, wide ? Muted : Ink, true,
            wide ? TextAlignment.Right : TextAlignment.Left);
        bool hasPalette = light.Color || _home.Scenes.Any(s => s.Group == light.Key);
        double paintX = wide ? end + 89 : pctX + 51;
        var paint = row.At(Icon("\uE790", font, wide ? Muted : Ink), paintX - 11, dy - 15, 22, 30);
        paint.Show(hasPalette);
        var rail = row.At(Round(Teal, 17), railX, cy - 16, 58, 32);
        var dot = row.At(new Ellipse(), railX + 30, cy - 12, 24, 24);
        void Paint()
        {
            pct.Text = !on ? "Off" : light.Level.HasValue ? $"{level}%" : "On";
            fill.Width = on ? trackW * level / 100d : 0;
            if (wide)
            {
                Canvas.SetLeft(thumb, trackX + fill.Width - 12);
                thumb.Fill = Brush(on ? amber : Dark ? "858A95" : "A5ABB5");
            }
            rail.Background = Brush(on ? amber : Dark ? "606672" : "959CA7");
            dot.Fill = Brush(on ? "362914" : "FFFFFF");
            Canvas.SetLeft(dot, railX + (on ? 30 : 4));
        }
        Paint();
        void Apply(object payload)
        {
            Paint();
            int index = Array.FindIndex(_home.Lights, l => l.Key == light.Key);
            if (index >= 0) _home.Lights[index] = light with { On = on, Level = light.Level == null ? null : level };
            if (!_hueOffline && _onCount != null)
                _onCount.Text = $"{_home.Lights.Count(l => l.On && _prefs.Pins.Contains(l.Key))} on";
            WriteHue(light.Key, payload);
        }
        void Toggle()
        {
            on = !on;
            if (on && level == 0) level = 1;
            Apply(new { on });
            if (Motion)
            {
                var shift = new TranslateTransform(); dot.RenderTransform = shift;
                Animate(shift, "X", on ? -26 : 26, 0, 185);
            }
        }
        void Open() { if (hasPalette) { _palette = light.Key; LightsTile(); } }
        void Dim(int to)
        {
            if (!light.Level.HasValue) return;
            level = Math.Clamp(to, 0, 100); on = level > 0;
            if (on) Apply(new { on = true, bri = (int)Math.Round(level * 2.54), transitiontime = 1 });
            else Apply(new { on = false });
        }
        // A single capture surface disambiguates taps on the two glyphs from a swipe starting on either.
        var touch = row.At(new Grid { Background = Brush(Clear), ManipulationMode = ManipulationModes.None }, 0, 0, w, h);
        uint? pointer = null; double start = 0; int initial = 0; bool drag = false;
        touch.PointerPressed += (_, e) =>
        {
            if (pointer != null || _sliding != null) return;
            start = e.GetCurrentPoint(touch).Position.X; initial = on ? level : 0; drag = false;
            _sliding = light.Key; pointer = e.Pointer.PointerId; touch.CapturePointer(e.Pointer); e.Handled = true;
        };
        void Slide(PointerRoutedEventArgs e)
        {
            if (pointer != e.Pointer.PointerId) return;
            double dx = e.GetCurrentPoint(touch).Position.X - start;
            if (!drag && Math.Abs(dx) < 6) return;
            drag = true; int next = Math.Clamp(initial + (int)Math.Round(dx * 100 / trackW), 0, 100);
            if (next != level || on != (next > 0)) Dim(next);
        }
        touch.PointerMoved += (_, e) => Slide(e);
        void Release() { pointer = null; _sliding = null; }
        touch.PointerReleased += (_, e) =>
        {
            if (pointer != e.Pointer.PointerId) return;
            Slide(e); var end = e.GetCurrentPoint(touch).Position;
            Release(); touch.ReleasePointerCapture(e.Pointer);
            if (!drag && start >= railX - 11) Toggle();
            else if (!drag && Math.Abs(start - paintX) <= 23 && Math.Abs(end.Y - dy) <= 23) Open();
        };
        touch.PointerCanceled += (_, _) => Release();
        touch.PointerCaptureLost += (_, _) => Release();
        var keyboard = row.At(ActionIcon("Toggle " + light.Name, "\uE7E8", Toggle), railX - 4, h / 2 - 22, 68, 44);
        keyboard.Opacity = 0; keyboard.IsHitTestVisible = false;
        keyboard.KeyDown += (_, e) => { if (e.Key is VirtualKey.Left or VirtualKey.Right) { Dim(level + (e.Key == VirtualKey.Left ? -5 : 5)); e.Handled = true; } };
        if (hasPalette)
        {
            var picker = row.At(ActionIcon(light.Name + " scenes and colors", "\uE790", Open), paintX - 22, dy - 22, 44, 44);
            picker.Opacity = 0; picker.IsHitTestVisible = false;
        }
    }
    void Palette(Canvas c, Light target, double w, double h)
    {
        c.At(ActionIcon("Back to lights", "\uE72B", () => { _palette = null; LightsTile(); }), 12, 8, 52, 50);
        c.Label(target.Name, 69, 8, w - 89, 50, 24, Ink, true);
        void Select(object payload) { WriteHue(target.Key, payload); _palette = null; LightsTile(); }
        double y = 65;
        if (target.Color)
        {
            (string Name, string Hex, double X, double Y)[] colors = [
                ("Candle","F6A854",.56,.40),("Warm white","FFE7B3",.44,.40),("Daylight","D2ECFF",.31,.33),
                ("Mint","6BDBAB",.22,.54),("Blue","6697FF",.16,.12),("Violet","BA8EFF",.27,.15),("Rose","F27B96",.54,.26)];
            double gap = Math.Min(72, (w - 28) / colors.Length);
            int j = 0;
            foreach (var s in colors)
            {
                var button = Btn(s.Name, () => Select(new { on = true, xy = new[] { s.X, s.Y } }), bg: s.Hex, iconOnly: true);
                c.At(button, 14 + gap * j++, y, Math.Max(44, gap - 7), Math.Min(57, gap));
            }
            y += 67;
        }
        var scenes = _home.Scenes.Where(s => s.Group == target.Key).ToArray();
        if (scenes.Length == 0) return;
        var items = new StackPanel { Spacing = 7 };
        foreach (var scene in scenes)
        {
            var btn = Btn(scene.Name, () => Select(new { scene = scene.Key }), size: 20);
            btn.Height = 50; items.Children.Add(btn);
        }
        c.At(Scroll(items), 16, y, w - 32, h - y - 14);
    }

    async void WriteHue(string key, object payload)
    {
        if (App.Testing) return;
        _writes[key] = payload; _optimistic[key] = DateTimeOffset.UtcNow.AddSeconds(2);
        if (_writing) return;
        _writing = true;
        try
        {
            while (_writes.Count > 0 && !_closed && _hue != null)
            {
                var item = _writes.First(); _writes.Remove(item.Key);
                try { await _hue.Change(item.Key, item.Value, Lifetime); }
                catch when (!_closed) { Notice("Could not update the light. Check the Hue Bridge."); _optimistic.Remove(item.Key); }
                await Task.Delay(item.Key.StartsWith("groups/") ? 300 : 110, Lifetime);
            }
        }
        catch (Exception) when (_closed) { }
        finally { _writing = false; Wake(_lightSignal); }
    }
}
