namespace HQ;

internal sealed partial class MainWindow
{
    BridgeState _home = new([], []);
    string? _palette, _sliding;
    int _lampPage;
    readonly Dictionary<string, object> _writes = [];
    readonly Dictionary<string, DateTimeOffset> _optimistic = [];
    bool _writing, _hueOffline;
    void LightsTile()
    {
        if (_sliding != null) return;
        var c = _panels[1]; c.Children.Clear();
        if (!_boxes.TryGetValue(1, out var b)) return;
        double w = b.Width, h = b.Height;
        var lamps = _prefs.Pins.Select(key => _home.Lights.FirstOrDefault(l => l.Key == key)).OfType<Light>().ToArray();
        if (_palette != null && lamps.FirstOrDefault(l => l.Key == _palette) is { } target) { Palette(c, target, w, h); return; }
        c.Label("Lights", 21, 11, w - 158, 42, 25, Ink, true);
        if (lamps.Length == 0)
        {
            bool paired = _prefs.HueKey.Length > 0;
            Empty(c, b, !paired ? "Connect your Hue Bridge" : _hueOffline ? "Bridge offline" : _prefs.Pins.Count == 0 ? "No pinned favorites" : "Connecting to Hue",
                !paired ? "Pair Bridge" : "Choose favorites", 1, "\uEA80"); return;
        }
        int columns = w >= 570 ? 2 : 1;
        int rows = h > 450 ? 4 : columns == 1 && lamps.Length >= 3 ? 3 : 2;
        double width = Math.Min(298, (w - 36 - (columns - 1) * 10) / columns), height = Math.Min(115, (h - 76 - (rows - 1) * 8) / rows);
        int per = columns * rows;
        _lampPage = Math.Min(_lampPage, (lamps.Length - 1) / per);
        if (lamps.Length > per)
        {
            c.At(ActionIcon("Previous favorites", "\uE76B", () => { _lampPage--; LightsTile(); }, 22), w - 115, 6, 49, 48).IsEnabled = _lampPage > 0;
            c.At(ActionIcon("Next favorites", "\uE76C", () => { _lampPage++; LightsTile(); }, 22), w - 64, 6, 49, 48).IsEnabled = (_lampPage + 1) * per < lamps.Length;
        }
        if (_hueOffline) c.Label("Offline", 112, 12, 100, 38, 18, Orange);
        int n = 0;
        foreach (var l in lamps.Skip(_lampPage * per).Take(per))
        {
            double x = 18 + (n % columns) * (width + 10), y = 60 + n / columns * (height + 8);
            Lamp(c, l, x, y, width, height); n++;
        }
    }

    void Lamp(Canvas host, Light light, double x, double y, double w, double h)
    {
        bool compact = h < 77, on = light.On;
        int level = light.Level ?? 100;
        var outer = host.At(Round(Pad, compact ? 15 : 22), x, y, w, h);
        var row = new Canvas { Background = Brush(Clear) }; outer.Child = row;
        var fill = row.At(Round(Dark ? "594A2F" : "FFE5A2", 0), 0, 0, on ? w * level / 100d : 0, h);
        var name = row.Label(light.Name, 15, compact ? 0 : h / 2 - 36, w - 94, compact ? h * .51 : 39, compact ? 18 : 23, Ink, true);
        name.MaxLines = 1;
        double dy = compact ? h * .5 - 2 : h / 2 + 1;
        var pct = row.Label("", 15, dy, 58, compact ? h * .46 : 31, compact ? 15 : 17, Muted, true);
        bool hasPalette = light.Color || _home.Scenes.Any(s => s.Group == light.Key);
        var paint = row.At(Icon("\uE790", compact ? 15 : 17, Ink), 62, dy, 22, compact ? h * .46 : 31);
        paint.Show(hasPalette);
        var rail = row.At(Round(Teal, 17), w - 74, h / 2 - 16, 58, 32);
        var dot = row.At(new Ellipse { Fill = Brush(White) }, w - 44, h / 2 - 12, 24, 24);
        void Paint()
        {
            pct.Text = !on ? "Off" : light.Level.HasValue ? $"{level}%" : "On";
            fill.Width = on ? w * level / 100d : 0;
            rail.Background = Brush(on ? (Dark ? "F4C04B" : "986400") : Muted);
            Canvas.SetLeft(dot, on ? w - 44 : w - 70);
        }
        Paint();
        void Apply(object payload)
        {
            Paint();
            int index = Array.FindIndex(_home.Lights, l => l.Key == light.Key);
            if (index >= 0) _home.Lights[index] = light with { On = on, Level = light.Level == null ? null : level };
            WriteHue(light.Key, payload);
        }
        void Toggle() { on = !on; Apply(new { on }); }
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
            drag = true; int next = Math.Clamp(initial + (int)Math.Round(dx * 100 / w), 0, 100);
            if (next != level || on != (next > 0)) Dim(next);
        }
        touch.PointerMoved += (_, e) => Slide(e);
        void Release() { pointer = null; _sliding = null; }
        touch.PointerReleased += (_, e) =>
        {
            if (pointer != e.Pointer.PointerId) return;
            Slide(e); var end = e.GetCurrentPoint(touch).Position;
            Release(); touch.ReleasePointerCapture(e.Pointer);
            if (!drag && start >= w - 90) Toggle();
            else if (!drag && Math.Abs(start - 73) <= 23 && Math.Abs(end.Y - (dy + (compact ? h * .23 : 15))) <= 23) Open();
        };
        touch.PointerCanceled += (_, _) => Release();
        touch.PointerCaptureLost += (_, _) => Release();
        var keyboard = row.At(ActionIcon("Toggle " + light.Name, "\uE7E8", Toggle), w - 78, h / 2 - 22, 68, 44);
        keyboard.Opacity = 0; keyboard.IsHitTestVisible = false;
        keyboard.KeyDown += (_, e) => { if (e.Key is VirtualKey.Left or VirtualKey.Right) { Dim(level + (e.Key == VirtualKey.Left ? -5 : 5)); e.Handled = true; } };
        if (hasPalette)
        {
            var picker = row.At(ActionIcon(light.Name + " scenes and colors", "\uE790", Open), 51, dy - 7, 44, 44);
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
