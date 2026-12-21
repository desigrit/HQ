namespace HQ;

internal sealed partial class MainWindow
{
    readonly SemaphoreSlim _audioSignal = new(0, 1), _batterySignal = new(0, 1);
    Output[] _outputs = [];
    Charge[] _charges = [];
    bool _audioBusy, _showAudio, _audioError, _chargeError;
    Canvas? _quickControls, _quickPanel;
    Border? _quickBackdrop;
    Button? _audioButton, _chargeButton;
    int _audioGeneration;

    async Task AudioRead()
    {
        if (_audioBusy) return;
        int version = _audioGeneration;
        Output[] result;
        bool failed = false;
        try { result = await Task.Run(Peripherals.Outputs, Lifetime); }
        catch { failed = true; result = []; }
        if (_closed || version != _audioGeneration || (_outputs.SequenceEqual(result) && _audioError == failed)) return;
        _audioError = failed; _outputs = result;
        RefreshQuick(true);
    }
    async Task ChargeRead()
    {
        Charge[] result;
        bool failed = false;
        try { result = await Task.Run(Peripherals.Batteries, Lifetime); }
        catch { failed = true; result = []; }
        if (_closed || (_charges.SequenceEqual(result) && _chargeError == failed)) return;
        _chargeError = failed; _charges = result;
        RefreshQuick(false);
    }

    async Task SetOutput(Output output)
    {
        if (output.Active) { CloseQuickPanel(); return; }
        if (_audioBusy) return;
        _audioBusy = true; _audioGeneration++;
        try
        {
            if (App.Testing) _outputs = _outputs.Select(o => o with { Active = o.Id == output.Id }).ToArray();
            else
            {
                await Task.Run(() => Peripherals.Select(output.Id), Lifetime);
                for (int i = 0; i < 4; i++)
                {
                    await Task.Delay(180, Lifetime);
                    _outputs = await Task.Run(Peripherals.Outputs, Lifetime);
                    if (_outputs.Any(o => o.Id == output.Id && o.Active)) break;
                }
                if (!_outputs.Any(o => o.Id == output.Id && o.Active)) throw new InvalidOperationException();
            }
            if (_closed) return;
            if (_showAudio) CloseQuickPanel();
            PaintQuickButtons();
            if (_audioButton != null && Motion) Bounce(_audioButton);
        }
        catch (Exception)
        {
            if (!_closed) Notice("Could not switch playback. Check the device in Windows Sound settings.");
        }
        finally { _audioBusy = false; Wake(_audioSignal); }
    }

    static string SpeakerGlyph(string name) => name.Contains("head", StringComparison.OrdinalIgnoreCase)
        || name.Contains("bud", StringComparison.OrdinalIgnoreCase) ? "\uE7F6" : "\uE767";

    static Canvas BatteryMark(int? level)
    {
        var mark = new Canvas { Width = 32, Height = 20 };
        var color = level is <= 20 ? Orange : Ink;
        mark.At(new Border { BorderBrush = Brush(color), BorderThickness = new(2), CornerRadius = new(5) }, 0, 1, 28, 18);
        mark.At(Round(color, 1), 29, 7, 2.5, 6);
        if (level > 0) mark.At(Round(level <= 20 ? Orange : Teal, 2), 4, 5, Math.Max(2, level.Value * .20), 10);
        return mark;
    }

    void QuickButtons(Canvas c, double y)
    {
        const int gap = 12;
        int outputWidth = _compact ? 66 : 252;
        int chargeWidth = _compact ? 108 : _charges.Length == 0 ? 66 : 124;
        int width = outputWidth + gap + chargeWidth;
        _quickControls = c.At(new Canvas(), _dimRight - 66 - width - 16 - (_dimming && !_compact ? Layout.DimmerExpansion : 0), y, width, 66);
        Button Add(bool audio, int x, int size)
        {
            var btn = _quickControls.At(Btn(audio ? "Audio output" : "Peripheral batteries",
                () => ToggleQuick(audio), bg: Card, iconOnly: true), x, 0, size, 66);
            btn.CornerRadius = new(33);
            return btn;
        }
        _audioButton = Add(true, 0, outputWidth);
        _chargeButton = Add(false, outputWidth + gap, chargeWidth);
        _quickControls.Show(!_compact || !_dimming);
        PaintQuickButtons();
    }

    void PaintQuickButtons()
    {
        if (_audioButton == null || _chargeButton == null || _quickControls == null || _draft != null) return;
        var current = _outputs.FirstOrDefault(d => d.Active)?.Name;
        string label = current ?? "Audio output";
        var audio = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, VerticalAlignment = VerticalAlignment.Center };
        audio.Children.Add(Icon(SpeakerGlyph(label), 25, Ink));
        if (!_compact)
        {
            var text = Text(label, 21, Ink, true); text.MaxWidth = 157;
            audio.Children.Add(text); audio.Children.Add(Icon("\uE70D", 14, Muted));
        }
        _audioButton.Content = audio;
        AutomationProperties.SetItemStatus(_audioButton, label);
        ToolTipService.SetToolTip(_audioButton, current ?? "Choose audio output");
        var low = _charges.FirstOrDefault();
        double size = _compact ? 108 : low == null ? 66 : 124;
        _chargeButton.Width = size;
        _quickControls.Width = _audioButton.Width + 12 + size;
        PositionQuick();
        var battery = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        battery.Children.Add(BatteryMark(low?.Level));
        if (low != null) battery.Children.Add(Text($"{low.Level}%", _compact ? 17 : 20, low.Level <= 20 ? Orange : Ink, true).Tabular());
        _chargeButton.Content = battery;
        string status = low == null ? "Peripheral batteries" : $"{low.Name}, {low.Level}%";
        AutomationProperties.SetItemStatus(_chargeButton, status);
        ToolTipService.SetToolTip(_chargeButton, status);
    }

    void PositionQuick()
    {
        if (_quickControls == null) return;
        var c = _quickControls;
        double left = _dimRight - 66 - c.Width - 16 - (_dimming && !_compact ? Layout.DimmerExpansion : 0);
        var was = Canvas.GetLeft(c);
        Canvas.SetLeft(c, left);
        if (!_compact && Motion && Math.Abs(was - left) > 1)
        {
            var slide = new TranslateTransform(); c.RenderTransform = slide;
            Animate(slide, "X", was - left, 0, 265);
        }
    }
    void RefreshQuick(bool audio)
    {
        PaintQuickButtons();
        if (_quickPanel != null && _showAudio == audio) OpenQuick(audio);
    }
    bool InsideQuickPanel(Point p)
    {
        bool Inside(FrameworkElement? el) => el != null && p.X >= Canvas.GetLeft(el) && p.X <= Canvas.GetLeft(el) + el.Width &&
            p.Y >= Canvas.GetTop(el) && p.Y <= Canvas.GetTop(el) + el.Height;
        return Inside(_quickControls) || Inside(_quickPanel);
    }
    void CloseQuickPanel()
    {
        if (_quickPanel == null) return;
        if (_quickBackdrop != null) _board.Children.Remove(_quickBackdrop);
        _quickBackdrop = null;
        _board.Children.Remove(_quickPanel); _quickPanel = null;
    }
    void ToggleQuick(bool audio)
    {
        if (_quickPanel != null && _showAudio == audio) { CloseQuickPanel(); return; }
        if (_dimming) SetDimmer(false);
        OpenQuick(audio);
        if (!App.Testing) Wake(audio ? _audioSignal : _batterySignal);
    }

    void OpenQuick(bool audio)
    {
        CloseQuickPanel(); _showAudio = audio;
        const int w = 480;
        int count = audio ? _outputs.Length : _charges.Length;
        double h = count == 0 ? 168 : 92 + Math.Min(count, 6) * 68;
        double right = _dimRight - 82;
        // Catch a dismissal tap before it reaches a light or media control.
        _quickBackdrop = _board.At(Round("000000", 0), 0, _bar.Height, 1920, 720 - _bar.Height);
        Canvas.SetZIndex(_quickBackdrop, 20);
        _quickBackdrop.Opacity = Dark ? .4 : .2;
        if (Motion) Animate(_quickBackdrop, "Opacity", 0, _quickBackdrop.Opacity, 165);
        var panel = _quickPanel = _board.At(new Canvas(), right - w, _dimY + 76, w, h);
        Canvas.SetZIndex(panel, 25);
        panel.At(new Border { Background = Brush(Card), BorderBrush = Brush(EdgeColor), BorderThickness = new(1.5), CornerRadius = new(26) }, 0, 0, w, h);
        string title = audio ? "Audio output" : "Peripheral batteries";
        panel.Named(title);
        panel.Label(title, 24, 10, 360, 50, 24, Ink, true);
        panel.At(ActionIcon("Close " + title, "\uE711", CloseQuickPanel, 18), w - 66, 9, 52, 52);
        var rows = new StackPanel { Spacing = 6, Padding = new(0, 0, 8, 0) };
        panel.At(Scroll(rows), 14, 68, w - 20, h - 82);
        if (count == 0)
        {
            string note = audio ? _audioError ? "Windows audio is unavailable." : "No playback devices found."
                : _chargeError ? "Windows couldn’t read battery levels." : "No connected peripherals are reporting a battery level.";
            var empty = Text(note, 20, Muted); empty.TextWrapping = TextWrapping.Wrap;
            empty.Margin = new(10, 6, 16, 0); rows.Children.Add(empty);
        }
        foreach (var output in audio ? _outputs : Array.Empty<Output>())
        {
            var button = Btn(output.Name, () => _ = SetOutput(output), bg: output.Active ? Pad : Clear);
            button.Height = 62; button.CornerRadius = new(16);
            var line = new Canvas { Width = 430, Height = 62 };
            line.At(Icon(SpeakerGlyph(output.Name), 22), 10, 0, 32, 62);
            line.Label(output.Name, 55, 0, 330, 62, 20, Ink, output.Active);
            if (output.Active) line.At(Icon("\uE73E", 21, Teal), 386, 0, 34, 62);
            button.Content = line;
            ToolTipService.SetToolTip(button, output.Name);
            AutomationProperties.SetItemStatus(button, output.Active ? "Selected" : "");
            rows.Children.Add(button);
        }
        if (!audio) foreach (var device in _charges)
            {
                var line = new Canvas { Width = 430, Height = 62 };
                line.At(BatteryMark(device.Level), 10, 21, 32, 20);
                line.Label(device.Name, 56, 0, 287, 62, 20, Ink, true);
                line.Label($"{device.Level}%", 342, 0, 76, 62, 22, device.Level <= 20 ? Orange : Ink, true, TextAlignment.Right).Tabular();
                line.Named($"{device.Name}, {device.Level}%");
                ToolTipService.SetToolTip(line, device.Name);
                rows.Children.Add(line);
            }
        if (Motion) Arrive(panel, -10);
    }
}
