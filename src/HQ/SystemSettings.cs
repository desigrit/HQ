namespace HQ;

internal sealed partial class MainWindow
{
    void SystemSettings()
    {
        var tile = _prefs.Tiles[5];
        var show = Row(60).At(Btn("Show System", () => { }, bg: Clear), 0, 0, 704, 60);
        var face = new Canvas { Width = 704, Height = 60, IsHitTestVisible = false };
        show.Content = face;
        face.Label("Show System", 4, 0, 190, 60, 24, Ink, true);
        face.Label("Moves to the top bar during live captions", 196, 0, 415, 60, 19, Muted);
        var track = face.At(Round(Pad, 17), 636, 13, 60, 34);
        var thumb = face.At(new Ellipse(), 640, 17, 26, 26);
        PaintSwitch(false);

        void PaintSwitch(bool animate)
        {
            bool on = tile.Enabled;
            show.Named(on ? "Show System, on" : "Show System, off");
            AutomationProperties.SetItemStatus(show, on ? "On" : "Off");
            track.Background = Brush(on ? Teal : Muted);
            thumb.Fill = Brush(on && Dark ? Black : White);
            double target = on ? 26 : 0;
            double start = (thumb.RenderTransform as TranslateTransform)?.X ?? target;
            var slide = new TranslateTransform { X = target };
            thumb.RenderTransform = slide;
            if (animate && Motion) Animate(slide, "X", start, target, 185);
        }
        show.Click += (_, _) =>
        {
            tile.Enabled = !tile.Enabled;
            PaintSwitch(true);
            Save();
            Relayout();
        };

        TextBlock Section(string name, string detail)
        {
            var row = Row(40);
            row.Label(name, 4, 0, 164, 40, 24, Ink, true);
            return row.Label(detail, 174, 0, 526, 40, 19, Muted, align: TextAlignment.Right);
        }

        // Keep the buttons alive through changes so focus, scroll and tap feedback stay put.
        var choices = new List<(Button Button, Func<bool> Selected)>();
        void Selector<T>(Canvas row, T[] items, Func<T, string> label, Func<T, bool> selected, Action<T> set)
        {
            row.At(Round(Pad, 31), 0, 0, 704, 62);
            double step = 696d / items.Length;
            for (int i = 0; i < items.Length; i++)
            {
                T item = items[i];
                var button = Btn(label(item), () =>
                {
                    if (selected(item)) return;
                    set(item);
                    Apply();
                }, size: 20);
                row.At(button, 5 + step * i, 5, step - 2, 52);
                choices.Add((button, () => selected(item)));
            }
        }

        Section("Style", "Top bar preview");
        var styles = Row(62);
        var preview = Row(80);
        preview.At(Round(Bg, 20), 0, 0, 704, 80);
        var host = new Canvas { Width = 1408 - Layout.StripControls, Height = 96 };
        var bar = preview.At(new Viewbox { Child = host, IsHitTestVisible = false }, 10, 10, 684, 60);
        bar.Named("System top bar preview");

        Section("Meters", "Choose at least one");
        var meters = Row(56);
        var range = Section("History", "");
        Selector(styles, Enum.GetValues<MeterStyle>(), style => style switch
        {
            MeterStyle.SplitFlap => "Split flap",
            MeterStyle.TuningScale => "Tuning scale",
            _ => style.ToString()
        }, style => _prefs.MeterStyle == style, style => _prefs.MeterStyle = style);
        Selector(Row(62), MeterRanges.Seconds, MeterRanges.Label, seconds => _prefs.MeterSeconds == seconds,
            seconds => _prefs.MeterSeconds = seconds);

        string[] names = ["CPU", "GPU + VRAM", "Network"];
        for (int i = 0; i < names.Length; i++)
        {
            int index = i;
            var button = Btn(names[i], () =>
            {
                if (_prefs.Meters[index] && _prefs.Meters.Count(on => on) == 1) return;
                _prefs.Meters[index] = !_prefs.Meters[index];
                Apply();
            }, "\uE73E", 21);
            meters.At(button, 238 * i, 0, 228, 56);
            choices.Add((button, () => _prefs.Meters[index]));
        }

        Refresh();

        void Apply()
        {
            Save();
            MetersTile();
            Refresh();
            if (Motion) Arrive(bar, 6);
        }
        void Refresh()
        {
            range.Text = $"Last {MeterRanges.Description(_prefs.MeterSeconds)}";
            foreach (var (button, selected) in choices)
            {
                bool active = selected();
                Restyle(button, active ? Ink : Pad, active ? Bg : Ink);
                button.Foreground = Brush(active ? Bg : Ink);
                AutomationProperties.SetItemStatus(button, active ? "Selected" : "");
                if (button.Content is StackPanel stack && stack.Children[0] is FontIcon check)
                    check.Show(active);
            }
            DisposeSystemPreviews();
            host.Children.Clear();
            SystemPreview(host, _prefs.MeterStyle, true);
        }
    }
}
