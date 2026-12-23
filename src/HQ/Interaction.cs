namespace HQ;

internal sealed partial class MainWindow
{
    Tile[]? _draft;
    Tile[]? _proposed;
    Dictionary<int, Box>? _dragBoxes;
    Layout.Slot? _slot;
    sealed record Editor(Grid Frame, Button CardButton, TextBlock Size, Button Wide, Button Tall);
    readonly Dictionary<int, Editor> _grips = [];
    const string EditHint = "Drag cards into place. Tap two to swap. Drag the arrows to resize.";
    TextBlock? _editHint;
    uint? _editPointer;
    int _picked = -1;
    Border? _floating;
    Point _origin;

    void BeginEdit()
    {
        if (Listening || _draft != null || _settings != null || Tiles.Count(t => t.Enabled) < 2) return;
        if (_dimming) SetDimmer(false);
        _draft = _prefs.Tiles.Select(t => t with { }).ToArray();
        _palette = null;
        BuildEditor();
        Relayout(false);
        if (Motion)
        {
            foreach (var g in _grips.Values) Arrive(g.Frame);
            if (_layoutAction != null) Move(_layoutAction, new(1638, 9, 66, 66), new(1580, 9, 124, 66), 220);
        }
    }

    void BuildEditor()
    {
        ClearEditor();
        foreach (int id in Layout.Order(Tiles).Where(i => Tiles[i].Enabled))
        {
            var card = Btn("Move " + Layout.Titles[id], () => Pick(id), bg: Card, iconOnly: true);
            card.CornerRadius = new(32);
            card.BorderThickness = new(3);
            card.BorderBrush = Brush(Clear);
            card.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            card.VerticalContentAlignment = VerticalAlignment.Stretch;
            AutomationProperties.SetHelpText(card, "Drag or use the arrow keys to move. Select two cards to swap.");
            card.KeyDown += (_, e) =>
            {
                if (_editPointer != null || _draft == null || e.Key is not
                    (VirtualKey.Left or VirtualKey.Right or VirtualKey.Up or VirtualKey.Down)) return;
                e.Handled = true;
                ResetPick();
                var b = _boxes[id];
                var x = b.X + b.Width / 2d;
                var slot = Layout.FindSlot(_boxes, id, x, b.Y + b.Height / 2d)!.Value;
                if (e.Key is VirtualKey.Up or VirtualKey.Down)
                {
                    if (_boxes.Count <= 3 || slot.Bottom == (e.Key == VirtualKey.Down)) return;
                    slot = Layout.FindSlot(_boxes, id, x, e.Key == VirtualKey.Up ? 88 : 700)!.Value;
                }
                else slot = slot with { Index = slot.Index + (e.Key == VirtualKey.Left ? -1 : 1) };
                if (Layout.Insert(_draft, _boxes, id, slot)) PreviewResize(true);
            };
            var dots = new Canvas { Width = 16, Height = 26 };
            for (int k = 0; k < 6; k++)
                dots.At(new Ellipse { Fill = Brush(Muted) }, k % 2 * 10, k / 2 * 10, 5, 5);
            var title = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center,
                Orientation = Orientation.Horizontal, Spacing = 14,
                Children = { dots, Text(Layout.Titles[id], 26, Ink, true) } };
            var dim = Text("", 20, Muted, false, TextAlignment.Center);
            var surface = new Grid { Background = Brush(Clear), ManipulationMode = ManipulationModes.None };
            surface.Children.Add(new StackPanel { Spacing = 6, VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false, Children = { title, dim } });
            card.Content = surface;
            // The inner surface owns touch capture. The button still handles keyboard and automation.
            surface.PointerPressed += (_, e) =>
            {
                if (_editPointer != null || _draft == null) return;
                if (!surface.CapturePointer(e.Pointer)) return;
                _editPointer = e.Pointer.PointerId;
                _origin = e.GetCurrentPoint(_board).Position;
                e.Handled = true;
            };
            surface.PointerMoved += (_, e) =>
            {
                if (_editPointer == e.Pointer.PointerId) DragCard(id, e.GetCurrentPoint(_board).Position);
            };
            surface.PointerReleased += (_, e) =>
            {
                if (_editPointer != e.Pointer.PointerId) return;
                DropCard(id, e.GetCurrentPoint(_board).Position);
                surface.ReleasePointerCapture(e.Pointer);
                e.Handled = true;
            };
            surface.PointerCaptureLost += (_, e) => { if (_editPointer == e.Pointer.PointerId) ResetPick(); };
            surface.PointerCanceled += (_, e) => { if (_editPointer == e.Pointer.PointerId) ResetPick(); };
            var wide = Grip(id, false); var tall = Grip(id, true);
            var frame = new Grid { Children = { card, new Canvas { Children = { wide, tall } } } };
            _grips[id] = new(frame, card, dim, wide, tall);
            _board.Children.Add(frame);
        }
    }

    void Highlight()
    {
        foreach (var (id, g) in _grips)
        {
            bool on = id == _picked;
            g.CardButton.BorderBrush = Brush(on ? (Dark ? Accent : "8C6200") : Clear);
            g.CardButton.Background = Brush(on && _floating != null ? (Dark ? "423925" : "FFF1C4") : Card);
            AutomationProperties.SetItemStatus(g.CardButton, id == _picked ? "Selected" : "");
        }
        if (_editHint != null)
            _editHint.Text = _picked < 0 ? EditHint : _floating == null ? "Tap another card to swap with " + Layout.Titles[_picked] :
                _proposed == null ? "Drag to a new position" : "Release to place " + Layout.Titles[_picked];
    }

    void ResetPick()
    {
        if (_floating != null) _board.Children.Remove(_floating);
        if (_dragBoxes != null && _draft != null) ShowPlacement(_dragBoxes);
        _dragBoxes = null; _slot = null; _proposed = null;
        _floating = null; _editPointer = null; _picked = -1;
        Highlight();
    }

    void Pick(int id)
    {
        if (_draft == null || _editPointer != null) return;
        if (_picked < 0) { _picked = id; Highlight(); Bounce(_grips[id].CardButton); return; }
        int source = _picked;
        ResetPick();
        if (Layout.Swap(_draft, source, id)) PreviewResize(true);
    }

    void DragCard(int id, Point p)
    {
        if (_draft == null) return;
        if (_floating == null)
        {
            if (Math.Abs(p.X - _origin.X) < 10 && Math.Abs(p.Y - _origin.Y) < 10) return;
            _picked = id;
            _dragBoxes = _boxes;
            _floating = new Border { Background = Brush(Accent), CornerRadius = new(26), IsHitTestVisible = false,
                Child = Text(Layout.Titles[id], 23, Black, true, TextAlignment.Center) };
            _board.At(_floating, 0, 0, 236, 58);
            Highlight();
        }
        Canvas.SetLeft(_floating, Math.Clamp(p.X - 118, 18, 1666));
        Canvas.SetTop(_floating, Math.Clamp(p.Y - 90, 10, 646));
        var slot = Layout.FindSlot(_dragBoxes!, id, p.X, p.Y);
        if (slot == _slot) return;
        _slot = slot;
        _proposed = null;
        if (slot.HasValue)
        {
            var copy = _draft.Select(t => t with { }).ToArray();
            if (Layout.Insert(copy, _dragBoxes!, id, slot.Value)) _proposed = copy;
        }
        ShowPlacement(_proposed == null ? _dragBoxes! : Layout.Arrange(_proposed, pins: _prefs.Pins.Count));
        Highlight();
    }

    void DropCard(int id, Point p)
    {
        DragCard(id, p);
        _editPointer = null;
        if (_floating == null) { Pick(id); return; }
        if (_proposed != null) { _draft = _proposed; _dragBoxes = null; }
        ResetPick();
        if (Motion) Bounce(_grips[id].CardButton);
    }

    void PreviewResize(bool animate = false)
    {
        if (_draft == null) return;
        ShowPlacement(Layout.Arrange(_draft, pins: _prefs.Pins.Count), animate);
    }

    void ShowPlacement(Dictionary<int, Box> next, bool animate = true)
    {
        if (next.Count == _boxes.Count && next.All(p => _boxes.GetValueOrDefault(p.Key) == p.Value)) return;
        var old = _boxes;
        _boxes = next;
        PositionGrips(animate && Motion ? old : null);
    }

    void PositionGrips(Dictionary<int, Box>? previous = null)
    {
        int tab = 0;
        foreach (var id in _boxes.Keys)
        {
            var g = _grips[id];
            Box b = _boxes[id];
            if (previous != null)
            {
                var start = previous[id];
                // A quick drag can cross several positions in one animation.
                // Start from the current visual position so the card doesn't jump.
                if (g.Frame.RenderTransform is CompositeTransform tx)
                    start = new(start.X + (int)Math.Round(tx.TranslateX), start.Y + (int)Math.Round(tx.TranslateY),
                        (int)Math.Round(start.Width * tx.ScaleX), (int)Math.Round(start.Height * tx.ScaleY));
                Move(g.Frame, start, b, 200);
            }
            else { g.Frame.RenderTransform = null; g.Frame.Place(b.X, b.Y, b.Width, b.Height); }
            g.CardButton.TabIndex = tab++; g.Wide.TabIndex = tab++; g.Tall.TabIndex = tab++;
            g.Size.Text = $"{b.Width} × {b.Height}";
            var horizontal = Layout.Edge(_boxes, id, false);
            var vertical = Layout.Edge(_boxes, id, true);
            g.Wide.Show(horizontal.Max > 0); g.Tall.Show(vertical.Max > 0);
            g.Wide.Place(horizontal.Reverse ? 10 : b.Width - 64, (b.Height - 88) / 2, 54, 88);
            g.Tall.Place((b.Width - 88) / 2, vertical.Reverse ? 10 : b.Height - 64, 88, 54);
        }
    }

    void ClearEditor()
    {
        ResetPick();
        foreach (var g in _grips.Values) _board.Children.Remove(g.Frame);
        _grips.Clear();
    }
    Button Grip(int id, bool vertical)
    {
        var grip = Btn(Layout.Titles[id] + (vertical ? " height" : " width"), () => { }, bg: Pad, iconOnly: true);
        var arrows = new Canvas { Width = 32, Height = 32, IsHitTestVisible = false };
        if (vertical) arrows.RenderTransform = new RotateTransform { CenterX = 16, CenterY = 16, Angle = 90 };
        void Stroke(double x, double y, double a, double b) => arrows.Children.Add(new Line
        {
            X1 = x,
            Y1 = y,
            X2 = a,
            Y2 = b,
            Stroke = Brush(Ink),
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
            if (_editPointer != null || _draft == null) return;
            ResetPick(); Begin(); origin = Position(e); _editPointer = pointer = e.Pointer.PointerId;
            grip.CapturePointer(e.Pointer); grip.Background = Brush(Dark ? "655022" : "FFE29A"); e.Handled = true;
        }), true);
        grip.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler((_, e) =>
        {
            if (pointer == e.Pointer.PointerId) Change(Position(e) - origin);
        }), true);
        void Release()
        {
            if (_editPointer == pointer) _editPointer = null;
            pointer = null; before = null; grip.Background = Brush(Pad);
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
            if (_editPointer != null || _draft == null) return;
            if (e.Key is not (VirtualKey.Left or VirtualKey.Right or VirtualKey.Up or VirtualKey.Down)) return;
            Begin(); Change(e.Key is VirtualKey.Left or VirtualKey.Up ? -8 : 8); Release(); e.Handled = true;
        };
        return grip;
    }
    void FinishEdit(bool save)
    {
        if (_draft == null) return;
        if (save) { _prefs.Tiles = _draft; Save(); }
        _draft = null; _editHint = null;
        ClearEditor(); Relayout(false);
        if (Motion)
        {
            foreach (var id in _boxes.Keys) Arrive(_frames[id], -10);
            if (_layoutAction != null) Move(_layoutAction, new(1580, 9, 124, 66), new(1638, 9, 66, 66), 240);
        }
    }

    TextBlock? _speechText, _prior, _captionStatus;
    Button? _stopButton;
    ScrollViewer? _scroll, _queuedScroll;
    bool _modelRequest, _captionLayout;
    static readonly string[] Sources = ["Microphone", "PC audio", "Both"];

    void CaptionsTile()
    {
        var c = _panels[0]; c.Children.Clear();
        _captionLayout = Listening;
        _stopButton = null; _captionStatus = null;
        if (!_boxes.TryGetValue(0, out var b)) return;
        double w = b.Width, h = b.Height;
        bool snug = Listening && w < 1030;
        double size = snug ? 25 : Math.Clamp(w * .055, 24, 33);
        double buttonHeight = Math.Clamp(h * .27, 76, 102);
        double bandHeight = Math.Clamp(h * .20, 58, 76);
        double top = (h - size * 1.2 - 40 - buttonHeight - bandHeight) / 2;
        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14,
            HorizontalAlignment = Listening ? HorizontalAlignment.Left : HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center };
        FrameworkElement wave = Listening ? Art(new MotionArt.Voice { Color_FFFFFF = Brush(Accent).Color }, size * 1.2, size, true)
            : Wave(false, "C7CBD4");
        wave.Width = size * 1.2; wave.Height = size;
        head.Children.Add(wave);
        if (Listening)
        {
            _captionStatus = Text("", size, White, true);
            _captionStatus.MaxWidth = snug ? 155 : 260;
            _captionStatus.TextWrapping = TextWrapping.Wrap;
            AutomationProperties.SetLiveSetting(_captionStatus, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
            head.Children.Add(_captionStatus);
        }
        else head.Children.Add(Text("Live captions", size, White, true));
        c.At(new Grid { Children = { head } }, Listening ? snug ? 22 : 41 : 0, Listening ? snug ? 24 : 35 : top,
            Listening ? snug ? 208 : 322 : w, Listening ? 76 : size * 1.2);
        if (_modelRequest && !Listening)
        {
            var model = SpeechModels.Find(_prefs.Model);
            double center = h / 2 + 20;
            c.Label("Download " + model.Title + "?", 10, center - 74, w - 20, 43, w < 480 ? 21 : 28, White, true, TextAlignment.Center);
            var info = _modelInfo.FirstOrDefault(m => m.Id == model.Id);
            string detail = info == null ? "Runs on this PC" : $"~{Math.Max(.1, info.Lag / 1000d):0.0} s delay";
            c.Label($"About {model.Size}  ·  {detail}", 8, center - 33, w - 16, 36, w < 480 ? 17 : 20, "C7CBD4", false, TextAlignment.Center);
            c.At(Btn("Cancel", () => { _modelRequest = false; CaptionsTile(); }, size: 20, bg: "414448", color: White), w / 2 - 151, center + 20, 115, 60);
            c.At(Btn("Download", () => { _prefs.ApprovedModels.Add(model.Id); _modelRequest = false; Save(); Listen(); }, size: 21, bg: Accent, color: Black), w / 2 - 22, center + 20, 173, 60);
            return;
        }
        double band = Listening ? snug ? 342 : 414 : Math.Min(425, w - 40);
        double x = Listening ? w - (snug ? 192 : 251) - band : (w - band) / 2;
        double y = Listening ? snug ? 28 : 34 : h - top - bandHeight;
        if (Listening)
        {
            bandHeight = snug ? 68 : 78;
            var stop = c.At(Btn("Stop", StopListening, size: snug ? 25 : 31, bg: Accent, color: Black), w - (snug ? 174 : 224), y, snug ? 150 : 189, bandHeight);
            _stopButton = stop;
            stop.CornerRadius = new(39);
            var square = Round(Black, 5); square.Width = square.Height = 22;
            ((StackPanel)stop.Content).Children.Insert(0, square);
            var lines = new StackPanel { Spacing = 20, VerticalAlignment = VerticalAlignment.Bottom };
            _prior = Text("", snug ? 38 : 46, "C2C6CE").Type(450, -35); _prior.TextWrapping = TextWrapping.Wrap;
            _speechText = Text("", snug ? 48 : 59, White, true).Type(540, -35); _speechText.TextWrapping = TextWrapping.Wrap;
            AutomationProperties.SetLiveSetting(_speechText, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
            lines.Children.Add(_prior); lines.Children.Add(_speechText);
            var reading = new Grid { MinHeight = h - 172, Children = { lines } };
            _scroll = c.At(Scroll(reading), 41, 127, w - 82, h - 172);
            var viewer = _scroll;
            reading.SizeChanged += (_, _) => FollowTranscript(viewer);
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
                if (Listening && !App.Testing) _speech.Start(source, _speech.CurrentModel);
                CaptionsTile();
                var active = c.Children.OfType<Button>().FirstOrDefault(b => AutomationProperties.GetName(b) == Sources[source]);
                if (active != null) Arrive(active, 5);
            }, size: snug ? 20 : Math.Clamp(w * .045, 18, 25), bg: on ? "F1F2F4" : "414448", color: on ? "202226" : White);
            button.Named(Sources[i]);
            AutomationProperties.SetItemStatus(button, on ? "Selected" : "");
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
        if (App.Testing && !VerifyBackgroundSpeech)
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
        if (_speechText == null || _scroll == null || _captionStatus == null) return;
        var lines = _speech.Buffer.Lines;
        string status = _speech.Buffer.Status;
        bool audioError = status.StartsWith("Check ") || status.StartsWith("Audio unavailable");
        _captionStatus.Text = status switch
        {
            "Listening" => "Listening",
            "Connecting to audio" => "Connecting",
            _ when status.StartsWith("Downloading") => "Downloading",
            _ when audioError => lines.Length == 0 ? "Check audio" : "Check the source and Windows permissions",
            _ => "Preparing"
        };
        _captionStatus.FontSize = audioError && lines.Length > 0 ? 20 : 33;
        if (status == "Listening" && _modelInfo.Length > 0)
        {
            int index = Array.FindIndex(_modelInfo, s => s.Id == _speech.CurrentModel);
            if (index >= 0 && !_modelInfo[index].Ready) _modelInfo[index] = _modelInfo[index] with { Ready = true };
        }
        var current = lines.LastOrDefault() ?? (status == "Listening" ? "Waiting for speech" : status);
        var prior = string.Join("\n", lines.SkipLast(1).TakeLast(3));
        if (_speechText.Text == current && _prior!.Text == prior) return;
        _speechText.Text = current;
        _prior!.Text = prior;
        FollowTranscript(_scroll);
    }

    // Layout can finish after text changes, especially when the window is
    // inactive. Coalesce updates and follow the final, wrapped height.
    void FollowTranscript(ScrollViewer scroll)
    {
        if (_scroll != scroll || _queuedScroll == scroll || !Listening) return;
        _queuedScroll = scroll;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (_queuedScroll == scroll) _queuedScroll = null;
            if (Listening && _scroll == scroll) { scroll.UpdateLayout(); scroll.ChangeView(null, scroll.ScrollableHeight, null, true); }
        });
    }
}
