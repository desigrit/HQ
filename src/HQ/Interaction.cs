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
            int desired = Math.Clamp(size + 8 * (int)Math.Round(delta * (edge.Reverse ? -1 : 1) / 8), vertical ? 274 : 345, edge.Max);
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

    TextBlock? _speechStatus, _speechText, _prior;
    ScrollViewer? _scroll;
    bool _modelRequest, _captionLayout;
    static readonly string[] Sources = ["Microphone", "PC audio", "Both"];
    void CaptionsTile()
    {
        var c = _panels[0]; c.Children.Clear();
        _captionLayout = Listening;
        if (!_boxes.TryGetValue(0, out var b)) return;
        double w = b.Width, h = b.Height;
        if (_modelRequest && !Listening)
        {
            c.Label("Local captions", 16, h / 2 - 110, w - 32, 55, 29, White, true, TextAlignment.Center);
            int mb = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.Arm64 ? 202 : 145;
            c.Label($"Whisper base · about {mb} MB", 8, h / 2 - 55, w - 16, 52, 21, "C7CCD5", false, TextAlignment.Center);
            c.At(Btn("Cancel", () => { _modelRequest = false; CaptionsTile(); }, size: 20, bg: "404249", color: White), w / 2 - 151, h / 2 + 20, 115, 64);
            c.At(Btn("Download", () => { _prefs.ModelApproved = true; _modelRequest = false; Save(); Listen(); }, size: 21, bg: Accent, color: Black), w / 2 - 22, h / 2 + 20, 173, 64);
            return;
        }
        double band = Math.Min(465, w - 30);
        double x = Listening ? 245 : (w - band) / 2, y = Listening ? 36 : h / 2 + 55;
        if (Listening)
        {
            _speechStatus = c.Label("Listening", 36, 29, 195, 67, 24, White, true);
            c.At(Btn("Stop", StopListening, "\uE71A", 30, Accent, Black), w - 221, 29, 185, 75);
            var lines = new StackPanel { Spacing = 19, VerticalAlignment = VerticalAlignment.Bottom };
            _prior = Text("", 38, "B9BDC6"); _prior.TextWrapping = TextWrapping.Wrap;
            _speechText = Text("", 59, White, true); _speechText.TextWrapping = TextWrapping.Wrap;
            AutomationProperties.SetLiveSetting(_speechText, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
            lines.Children.Add(_prior); lines.Children.Add(_speechText);
            lines.MinHeight = h - 169;
            _scroll = c.At(Scroll(lines), 40, 125, w - 80, h - 155);
            UpdateWords();
        }
        else
        {
            var captions = new Border
            {
                CornerRadius = new(6),
                BorderThickness = new(2),
                BorderBrush = Brush("CACED6"),
                Child = Text("CC", 15, "CACED6", true, TextAlignment.Center)
            };
            c.At(captions, w / 2 - 109, h / 2 - 109, 37, 27);
            c.Label("Live captions", w / 2 - 60, h / 2 - 118, 190, 45, 26, White, true);
            double width = Math.Min(344, w * .84);
            c.At(Btn("Listen", Listen, "\uE720", 34, Accent, Black), (w - width) / 2, h / 2 - 49, width, 83);
        }
        c.At(Round("393C42", 35), x, y, band, 61);
        double[] fractions = [.414, .344, .242];
        double at = x + 4;
        for (int i = 0; i < 3; i++)
        {
            int source = i; bool on = _prefs.Source == i;
            double width = (band - 8) * fractions[i];
            c.At(Btn(Sources[i], () =>
            {
                if (_prefs.Source == source) return;
                _prefs.Source = source; Save();
                if (Listening) _speech.Start(source);
                CaptionsTile();
            }, size: Math.Min(23, band / 19), bg: on ? "F1F2F4" : "393C42", color: on ? Black : "D8DBE2"), at, y + 4, width, 53);
            at += width;
        }
    }
    void Listen()
    {
        if (!_prefs.ModelApproved && !App.Testing) { _modelRequest = true; CaptionsTile(); return; }
        if (App.Testing)
        {
            var s = _speech.Buffer; int id = s.Start(); s.Apply(id, "status", 0, "Listening");
            s.Apply(id, "final", 1, "The train gets in at six fifteen.");
            s.Apply(id, "partial", 2, "Perfect. Where should I meet you?");
            SpeechChanged(); return;
        }
        _speech.Start(_prefs.Source);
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
            _speechText = _prior = _speechStatus = null;
            _scroll = null;
        }
        if (_captionLayout != Listening) Relayout();
        else if (Listening) UpdateWords();
    }
    void UpdateWords()
    {
        if (_speechText == null || _scroll == null) return;
        var lines = _speech.Buffer.Lines;
        _speechStatus!.Text = _speech.Buffer.Status == "Listening" ? "Listening" : "Live captions";
        _speechText.Text = lines.LastOrDefault() ?? _speech.Buffer.Status;
        _prior!.Text = string.Join(Environment.NewLine, lines.SkipLast(1).TakeLast(3));
        var scroll = _scroll;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (Listening && _scroll == scroll) { scroll.UpdateLayout(); scroll.ChangeView(null, scroll.ScrollableHeight, null, true); }
        });
    }
}
