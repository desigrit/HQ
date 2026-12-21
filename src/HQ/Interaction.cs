namespace HQ;

internal sealed partial class MainWindow
{
    Tile[]? _draft;
    Dictionary<int, Box>? _editStart;
    readonly Dictionary<int, (Border Frame, Canvas Body, TextBlock Size, Button Wide, Button Tall)> _grips = [];
    void BeginEdit()
    {
        if (Listening || _draft != null || _settings != null || Tiles.Count(t => t.Enabled) < 2) return;
        _draft = _prefs.Tiles.Select(t => t with { }).ToArray();
        _palette = null;
        foreach (int i in Enumerable.Range(0, 6).Where(i => Tiles[i].Enabled))
        {
            var cover = new Border
            {
                Background = Brush(Dark ? "D21C1D21" : "D2ECEFF3"),
                CornerRadius = new(32),
                BorderBrush = Brush(Muted),
                BorderThickness = new(2)
            };
            var body = new Canvas();
            var badge = new Border { CornerRadius = new(20), Background = Brush(Card), Padding = new(12) };
            var dim = Text("", 21, Muted, false, TextAlignment.Center);
            badge.Child = new StackPanel { Spacing = 3, Children = { Text(Layout.Titles[i], 23, Ink, true, TextAlignment.Center), dim } };
            var surface = new Grid { Children = { cover, body } };
            var mask = new Border { Child = surface };
            body.Children.Add(badge);
            var wide = Grip(i, false); var tall = Grip(i, true);
            body.Children.Add(wide); body.Children.Add(tall);
            _grips[i] = (mask, body, dim, wide, tall);
            _board.Children.Add(mask);
        }
        Relayout(false);
        _editStart = _boxes;
    }

    // Keep existing text, artwork and chart geometries during the drag. Reflow them on Save.
    void PreviewResize()
    {
        if (_draft == null || _editStart == null) return;
        var next = Layout.Arrange(_draft);
        if (next.Count == _boxes.Count && next.All(p => _boxes.GetValueOrDefault(p.Key) == p.Value)) return;
        _boxes = next;
        foreach (var (id, b) in next)
        {
            var old = _editStart[id];
            var frame = _frames[id];
            if (frame.RenderTransform is not CompositeTransform tx)
            {
                tx = new CompositeTransform();
                frame.RenderTransform = tx;
            }
            tx.ScaleX = (double)b.Width / old.Width;
            tx.ScaleY = (double)b.Height / old.Height;
            tx.TranslateX = b.X - old.X;
            tx.TranslateY = b.Y - old.Y;
        }
        PositionGrips();
    }

    void PositionGrips()
    {
        foreach (var (id, g) in _grips)
        {
            Box b = _boxes[id]; g.Frame.Place(b.X, b.Y, b.Width, b.Height);
            double w = Math.Min(240, b.Width - 114);
            ((FrameworkElement)g.Body.Children[0]).Place((b.Width - w) / 2, (b.Height - 92) / 2, w, 92);
            g.Size.Text = $"{b.Width} × {b.Height}";
            var horizontal = Layout.Edge(_boxes, id, false);
            var vertical = Layout.Edge(_boxes, id, true);
            g.Wide.Show(horizontal.Max > 0); g.Tall.Show(vertical.Max > 0);
            g.Wide.Place(horizontal.Reverse ? 5 : b.Width - 59, (b.Height - 88) / 2, 54, 88);
            g.Tall.Place((b.Width - 88) / 2, vertical.Reverse ? 5 : b.Height - 59, 88, 54);
        }
    }
    Button Grip(int id, bool vertical)
    {
        var grip = Btn(Layout.Titles[id] + (vertical ? " height" : " width"), () => { }, bg: Ink, iconOnly: true);
        var arrows = new Canvas { Width = 32, Height = 32, IsHitTestVisible = false };
        if (vertical) arrows.RenderTransform = new RotateTransform { CenterX = 16, CenterY = 16, Angle = 90 };
        void Stroke(double x, double y, double a, double b) => arrows.Children.Add(new Line
        {
            X1 = x,
            Y1 = y,
            X2 = a,
            Y2 = b,
            Stroke = Brush(Bg),
            StrokeThickness = 2.6,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        });
        Stroke(3, 16, 29, 16); Stroke(3, 16, 10, 9); Stroke(3, 16, 10, 23); Stroke(29, 16, 22, 9); Stroke(29, 16, 22, 23);
        grip.Content = arrows;
        grip.CornerRadius = new(19);
        grip.ManipulationMode = ManipulationModes.None;
        uint? pointer = null; double origin = 0; int size = 0;
        Tile? before = null;
        (bool Reverse, int Max, int Anchor) edge = default;
        double Position(PointerRoutedEventArgs e)
        {
            var p = e.GetCurrentPoint(_board).Position;
            return vertical ? p.Y : p.X;
        }
        void Change(double delta)
        {
            if (_draft == null || before == null) return;
            int desired = Math.Clamp(size + 8 * (int)Math.Round(delta * (edge.Reverse ? -1 : 1) / 8), vertical ? Layout.MinHeight : 345, edge.Max);
            if (desired == (vertical ? _boxes[id].Height : _boxes[id].Width)) return;
            _draft[id] = before with { };
            if (desired != size) Layout.Resize(_draft, id, vertical, desired, edge.Anchor);
            PreviewResize();
        }
        void Begin()
        {
            edge = Layout.Edge(_boxes, id, vertical);
            size = vertical ? _boxes[id].Height : _boxes[id].Width;
            before = Tiles[id] with { };
        }
        grip.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, e) =>
        {
            if (pointer != null || _draft == null) return;
            Begin(); origin = Position(e); pointer = e.Pointer.PointerId;
            grip.CapturePointer(e.Pointer); grip.Background = Brush(Accent); e.Handled = true;
        }), true);
        grip.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler((_, e) =>
        {
            if (pointer == e.Pointer.PointerId) Change(Position(e) - origin);
        }), true);
        void Release()
        {
            pointer = null; before = null; grip.Background = Brush(Ink);
        }
        grip.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, e) =>
        {
            if (pointer != e.Pointer.PointerId) return;
            Change(Position(e) - origin); Release(); grip.ReleasePointerCapture(e.Pointer); e.Handled = true;
        }), true);
        grip.PointerCaptureLost += (_, _) => Release();
        grip.PointerCanceled += (_, _) => { Change(0); Release(); };
        grip.KeyDown += (_, e) =>
        {
            if (e.Key is not (VirtualKey.Left or VirtualKey.Right or VirtualKey.Up or VirtualKey.Down)) return;
            Begin(); Change(e.Key is VirtualKey.Left or VirtualKey.Up ? -8 : 8); Release(); e.Handled = true;
        };
        return grip;
    }
    void FinishEdit(bool save)
    {
        if (_draft == null) return;
        if (save) { _prefs.Tiles = _draft; Save(); }
        _draft = null; _editStart = null;
        foreach (var g in _grips.Values) _board.Children.Remove(g.Frame);
        _grips.Clear(); Relayout();
    }

    TextBlock? _speechText, _prior;
    ScrollViewer? _scroll;
    bool _modelRequest, _captionLayout;
    static readonly string[] Sources = ["Microphone", "PC audio", "Both"];

    void CaptionsTile()
    {
        var c = _panels[0]; c.Children.Clear();
        _captionLayout = Listening;
        if (!_boxes.TryGetValue(0, out var b)) return;
        double w = b.Width, h = b.Height;
        double size = Math.Clamp(w * .055, 24, 33);
        double buttonHeight = Math.Clamp(h * .27, 76, 102);
        double bandHeight = Math.Clamp(h * .20, 58, 76);
        double top = (h - size * 1.2 - 40 - buttonHeight - bandHeight) / 2;
        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14,
            HorizontalAlignment = Listening ? HorizontalAlignment.Left : HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center };
        var wave = Wave(false, Listening ? Accent : "C7CBD4");
        wave.Width = size * 1.2; wave.Height = size;
        head.Children.Add(wave);
        head.Children.Add(Text(Listening ? "Listening" : "Live captions", size, White, true));
        c.At(new Grid { Children = { head } }, Listening ? 41 : 0, Listening ? 35 : top,
            Listening ? 322 : w, Listening ? 76 : size * 1.2);
        if (_modelRequest && !Listening)
        {
            var model = SpeechModels.Find(_prefs.Model);
            double center = h / 2 + 20;
            c.Label("Download " + model.Title + "?", 10, center - 74, w - 20, 43, w < 480 ? 21 : 28, White, true, TextAlignment.Center);
            c.Label($"About {model.Size}  ·  Runs on this PC", 8, center - 33, w - 16, 36, w < 480 ? 17 : 20, "C7CBD4", false, TextAlignment.Center);
            c.At(Btn("Cancel", () => { _modelRequest = false; CaptionsTile(); }, size: 20, bg: "414448", color: White), w / 2 - 151, center + 20, 115, 60);
            c.At(Btn("Download", () => { _prefs.ApprovedModels.Add(model.Id); _modelRequest = false; Save(); Listen(); }, size: 21, bg: Accent, color: Black), w / 2 - 22, center + 20, 173, 60);
            return;
        }
        double band = Listening ? 414 : Math.Min(425, w - 40);
        double x = Listening ? w - 251 - band : (w - band) / 2;
        double y = Listening ? 34 : h - top - bandHeight;
        if (Listening)
        {
            bandHeight = 78;
            var stop = c.At(Btn("Stop", StopListening, size: 31, bg: Accent, color: Black), w - 224, 34, 189, 78);
            stop.CornerRadius = new(39);
            var square = Round(Black, 5); square.Width = square.Height = 22;
            ((StackPanel)stop.Content).Children.Insert(0, square);
            var lines = new StackPanel { Spacing = 20, VerticalAlignment = VerticalAlignment.Bottom };
            _prior = Text("", 46, "C2C6CE").Type(450, -35); _prior.TextWrapping = TextWrapping.Wrap;
            _speechText = Text("", 59, White, true).Type(540, -35); _speechText.TextWrapping = TextWrapping.Wrap;
            AutomationProperties.SetLiveSetting(_speechText, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
            lines.Children.Add(_prior); lines.Children.Add(_speechText);
            var reading = new Grid { MinHeight = h - 172, Children = { lines } };
            _scroll = c.At(Scroll(reading), 41, 127, w - 82, h - 172);
            UpdateWords();
        }
        else
        {
            double width = Math.Min(344, w * .86);
            var listen = Btn("Listen", Listen, "\uE720", Math.Clamp(w * .063, 28, 42), Accent, "282116");
            ((StackPanel)listen.Content).Spacing = 15;
            listen.CornerRadius = new(buttonHeight / 2);
            c.At(listen, (w - width) / 2, top + size * 1.2 + 20, width, buttonHeight);
        }
        c.At(Round("414448", bandHeight / 2), x, y, band, bandHeight);
        double at = x + 6;
        for (int i = 0; i < 3; i++)
        {
            int source = i; bool on = _prefs.Source == i;
            double width = (band - 12) * (i == 1 ? 1.45 : 1) / 3.45;
            var button = Btn(i == 0 ? "Mic" : Sources[i], () =>
            {
                if (_prefs.Source == source) return;
                _prefs.Source = source; Save();
                if (Listening) _speech.Start(source, _speech.CurrentModel);
                CaptionsTile();
            }, size: Math.Clamp(w * .045, 18, 25), bg: on ? "F1F2F4" : "414448", color: on ? "202226" : White);
            button.Named(Sources[i]);
            button.CornerRadius = new(bandHeight / 2);
            c.At(button, at, y + 6, width, bandHeight - 12);
            at += width;
        }
    }

    void Listen()
    {
        if (!_prefs.CanUseModel(_prefs.Model) && !_modelInfo.Any(m => m.Id == _prefs.Model && m.Ready))
        {
            _modelRequest = true; CaptionsTile(); return;
        }
        if (App.Testing)
        {
            var s = _speech.Buffer; int id = s.Start(); s.Apply(id, "status", 0, "Listening");
            s.Apply(id, "final", 1, "The train gets in at six fifteen.");
            s.Apply(id, "partial", 2, "Perfect. Where should I meet you?");
            SpeechChanged(); return;
        }
        _speech.Start(_prefs.Source, _prefs.Model);
    }
    void StopListening()
    {
        if (_speechText != null) _speechText.Text = "";
        if (_prior != null) _prior.Text = "";
        _speech.Stop();
    }
    void SpeechChanged()
    {
        if (!Listening)
        {
            if (_speechText != null) _speechText.Text = "";
            if (_prior != null) _prior.Text = "";
            _speechText = _prior = null;
            _scroll = null;
        }
        if (_captionLayout != Listening) Relayout();
        else if (Listening) UpdateWords();
        if (_settings != null && _page == CaptionPage && _shownDevice != _speech.Buffer.Device) Settings(CaptionPage);
    }
    void UpdateWords()
    {
        if (_speechText == null || _scroll == null) return;
        var lines = _speech.Buffer.Lines;
        if (_speech.Buffer.Status == "Listening" && _modelInfo.Length > 0)
        {
            int index = Array.FindIndex(_modelInfo, s => s.Id == _speech.CurrentModel);
            if (index >= 0 && !_modelInfo[index].Ready) _modelInfo[index] = _modelInfo[index] with { Ready = true };
        }
        _speechText.Text = lines.LastOrDefault() ?? _speech.Buffer.Status;
        _prior!.Text = string.Join(Environment.NewLine, lines.SkipLast(1).TakeLast(3));
        var scroll = _scroll;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (Listening && _scroll == scroll) { scroll.UpdateLayout(); scroll.ChangeView(null, scroll.ScrollableHeight, null, true); }
        });
    }
}
