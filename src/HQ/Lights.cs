namespace HQ;

internal sealed partial class MainWindow
{
    BridgeState _home = new([], []);
    string? _palette, _sliding;
    int _lampPage;
    readonly Dictionary<string, object> _writes = [];
    readonly Dictionary<string, DateTimeOffset> _optimistic = [];
    bool _writing, _hueOffline;
    readonly Dictionary<string, string> _activeScenes = [];
    void LightsTile()
    {
        if (_sliding != null) return;
        var c = _panels[1]; c.Children.Clear();
        if (!_boxes.TryGetValue(1, out var b)) return;
        double w = b.Width, h = b.Height;
        var lamps = _prefs.Pins.Select(key => _home.Lights.FirstOrDefault(l => l.Key == key)).OfType<Light>().ToArray();
        if (_palette != null && lamps.FirstOrDefault(l => l.Key == _palette) is { } target) { Palette(c, target, w, h); return; }
        c.Heading(Mark.Bulb, Layout.Titles[1], w, 115);
        if (lamps.Length == 0)
        {
            bool paired = _prefs.HueKey.Length > 0;
            Empty(c, b, !paired ? "Connect your Hue Bridge" : _hueOffline ? "Bridge offline" : _prefs.Pins.Count == 0 ? "No pinned favorites" : "Connecting to Hue",
                !paired ? "Pair Bridge" : "Choose favorites", 1, "\uEA80"); return;
        }
        int columns = HomeLayout.Columns(w);
        int rows = h > 450 ? 4 : h >= 274 && columns == 1 && lamps.Length >= 3 ? 3 : 2;
        double height = Math.Min(109, (h - 74 - (rows - 1) * 10) / rows);
        int per = columns * rows;
        _lampPage = Math.Clamp(_lampPage, 0, (lamps.Length - 1) / per);
        if (lamps.Length > per)
        {
            c.At(ActionIcon("Previous favorites", "\uE76B", () => { _lampPage--; LightsTile(); }, 21), w - 114, 7, 49, 48).IsEnabled = _lampPage > 0;
            c.At(ActionIcon("Next favorites", "\uE76C", () => { _lampPage++; LightsTile(); }, 21), w - 63, 7, 49, 48).IsEnabled = (_lampPage + 1) * per < lamps.Length;
        }
        else if (_hueOffline) c.Label("Offline", w - 114, 13, 90, 40, 18, Orange, false, TextAlignment.Right);
        var visible = lamps.Skip(_lampPage * per).Take(per).ToArray();
        for (int n = 0; n < visible.Length; n++)
        {
            int rowCount = Math.Min(columns, visible.Length - n / columns * columns);
            double width = HomeLayout.ButtonWidth(w, lamps.Length, rowCount);
            double x = HomeLayout.Inset + n % columns * (width + HomeLayout.Gap);
            double y = 59 + n / columns * (height + HomeLayout.Gap);
            Lamp(c, visible[n], x, y, width, height);
        }
    }

    void Lamp(Canvas host, Light light, double x, double y, double w, double h)
    {
        bool compact = h < 77, on = light.On;
        int level = light.Level ?? 100;
        var outer = host.At(Round(Dark ? "383A40" : "EBEDEF", 21), x, y, w, h);
        var row = new Canvas { Background = Brush(Clear) }; outer.Child = row;
        double railX = w - 75, cy = h / 2;
        var hue = Brush(light.Tint ?? "FFBD61").Color;
        var fade = new LinearGradientBrush { StartPoint = new(0, .3), EndPoint = new(1, .7) };
        double luminance = .213 * hue.R + .715 * hue.G + .072 * hue.B;
        byte alpha = (byte)Math.Clamp(Dark ? 141 - .78 * (luminance - 160) : 80 + .25 * luminance, 66, 106);
        fade.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb((byte)(.8 * alpha), hue.R, hue.G, hue.B), Offset = 0 });
        fade.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(alpha, hue.R, hue.G, hue.B), Offset = 1 });
        var fill = row.At(new Border { Background = fade }, 0, 0, 0, h);
        var grip = row.At(Round(Ink, 2), 0, h - 7, 18, 3);
        grip.Opacity = .48;
        row.Label(light.Name, 18, cy - (compact ? 24 : 29), railX - 26, compact ? 26 : 32, compact ? 19 : 23, Ink, true);
        double dy = cy + (compact ? 12 : 16), font = compact ? 15 : 16;
        row.At(Icon("\uE706", 16, Ink), 17, dy - 10, 18, 20);
        var pct = row.Label("", 39, dy - 14, 47, 28, font, Ink).Tabular();
        bool hasPalette = light.Color || _home.Scenes.Any(s => s.Group == light.Key);
        const double paintX = 89;
        var paint = row.At(Icon("\uE790", font, Ink), paintX - 11, dy - 11, 22, 22);
        paint.Show(hasPalette);
        var scene = row.Label(_activeScenes.GetValueOrDefault(light.Key) ?? "", 105, dy - 14, railX - 113, 28, font, Ink);
        scene.HorizontalAlignment = HorizontalAlignment.Left;
        var rail = row.At(Round(Accent, 18), railX, cy - 18, 60, 36);
        var dot = row.At(new Ellipse(), railX + 28, cy - 14, 28, 28);
        void Paint()
        {
            pct.Text = !on ? "Off" : light.Level.HasValue ? $"{level}%" : "On";
            scene.Show(on && hasPalette);
            fill.Width = on ? w * level / 100d : 0;
            grip.Show(on && light.Level.HasValue);
            Canvas.SetLeft(grip, Math.Clamp(fill.Width - 9, 14, w - 32));
            rail.Background = Brush(on ? Accent : Dark ? "646770" : "C4C8CF");
            dot.Fill = Brush(on ? "292B30" : Dark ? "E2E4EC" : "FFFFFF");
            Canvas.SetLeft(dot, railX + (on ? 28 : 4));
        }
        Paint();
        void Apply(object payload)
        {
            Paint();
            int index = Array.FindIndex(_home.Lights, l => l.Key == light.Key);
            if (index >= 0) _home.Lights[index] = light with { On = on, Level = light.Level == null ? null : level };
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
                Animate(shift, "X", on ? -24 : 24, 0, 185);
                Bounce(outer, .04f); Bounce(rail, .12f);
                if (on) Animate(fill, "Opacity", 0, 1, 245);
                var p = rail.TransformToVisual(_stage).TransformPoint(new(on ? 42 : 18, 18));
                Effect(Art(new MotionArt.SwitchGlow { Color_FFFFFF = Brush(on ? Accent : Muted).Color }, 78, 78), p);
            }
        }
        void Open() { if (hasPalette) { _palette = light.Key; LightsTile(); Arrive(host); } }
        void Dim(int to)
        {
            if (!light.Level.HasValue) return;
            _activeScenes.Remove(light.Key); scene.Text = "";
            level = Math.Clamp(to, 0, 100); on = level > 0;
            if (on) Apply(new { on = true, bri = (int)Math.Round(level * 2.54), transitiontime = 1 });
            else Apply(new { on = false });
        }
        // Decide the action on release so a swipe can start on the switch or the palette.
        var touch = row.At(new Grid { Background = Brush(Clear), ManipulationMode = ManipulationModes.None }, 0, 0, w, h);
        Canvas.SetZIndex(touch, 1);
        uint? pointer = null; Point start = default; int initial = 0; bool drag = false, canceled = false;
        touch.PointerPressed += (_, e) =>
        {
            if (pointer != null || _sliding != null) return;
            if (!touch.CapturePointer(e.Pointer)) return;
            start = e.GetCurrentPoint(touch).Position; initial = on ? level : 0; drag = canceled = false;
            _sliding = light.Key; pointer = e.Pointer.PointerId; e.Handled = true;
        };
        void Slide(PointerRoutedEventArgs e)
        {
            if (pointer != e.Pointer.PointerId || canceled) return;
            var point = e.GetCurrentPoint(touch).Position;
            double dx = point.X - start.X, dy = Math.Abs(point.Y - start.Y);
            if (!drag && dy > 12 && dy > Math.Abs(dx)) { canceled = true; return; }
            if (!drag && Math.Abs(dx) < 9) return;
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
            if (end.X < 0 || end.X > w || end.Y < 0 || end.Y > h) return;
            var action = HomeLayout.Tap(start.X, start.Y, w, h, hasPalette,
                on && scene.Text.Length > 0 ? scene.ActualWidth : 0, drag || canceled);
            if (action == LampAction.Toggle) Toggle();
            else if (action == LampAction.Palette) Open();
        };
        touch.PointerCanceled += (_, _) => Release();
        touch.PointerCaptureLost += (_, _) => Release();
        var keyboard = row.At(Btn("Toggle " + light.Name, Toggle, bg: Clear, iconOnly: true), 0, 0, w, h);
        keyboard.UseSystemFocusVisuals = true;
        if (light.Level.HasValue) AutomationProperties.SetHelpText(keyboard, "Left and right change brightness by five percent.");
        keyboard.KeyDown += (_, e) => { if (e.Key is VirtualKey.Left or VirtualKey.Right) { Dim(level + (e.Key == VirtualKey.Left ? -5 : 5)); e.Handled = true; } };
        if (hasPalette)
        {
            var picker = row.At(Btn(light.Name + " scenes and colors", Open, bg: Clear, iconOnly: true), paintX - 22, dy - 22, 44, 44);
            picker.UseSystemFocusVisuals = true;
        }
    }
    void Palette(Canvas c, Light target, double w, double h)
    {
        c.At(ActionIcon("Back to lights", "\uE72B", () => { _palette = null; LightsTile(); Arrive(c, -10); }), 12, 8, 52, 50);
        c.Label(target.Name, 69, 8, w - 89, 50, 24, Ink, true);
        void Select(object payload, string? sceneName = null)
        {
            if (sceneName == null) _activeScenes.Remove(target.Key);
            else _activeScenes[target.Key] = sceneName;
            WriteHue(target.Key, payload); _palette = null; LightsTile();
            Arrive(c, -10);
        }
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
            var btn = Btn(scene.Name, () => Select(new { scene = scene.Key }, scene.Name), size: 20);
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
                catch when (!_closed) { CardNotice(1, "Check the Hue Bridge and retry."); _optimistic.Remove(item.Key); }
                await Task.Delay(item.Key.StartsWith("groups/") ? 300 : 110, Lifetime);
            }
        }
        catch (Exception) when (_closed) { }
        finally { _writing = false; Wake(_lightSignal); }
    }
}
