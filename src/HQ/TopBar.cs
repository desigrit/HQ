namespace HQ;

internal sealed partial class MainWindow
{
    readonly Border _shadeLayer = new() { Background = Brush("000000"), IsHitTestVisible = false };
    bool _dimming, _brightnessDirty;
    Button? _layoutAction, _brightnessButton;
    Canvas? _brightnessTray;
    Slider? _brightnessSlider;
    double _dimRight, _dimY;
    Point? _lastTouch;

    void OutsidePress(object sender, PointerRoutedEventArgs e)
    {
        var p = e.GetCurrentPoint(_board).Position;
        _lastTouch = e.GetCurrentPoint(_stage).Position;
        if (_quickPanel != null && !InsideQuickPanel(p)) CloseQuickPanel();
        if (_dimming && (p.X < _dimRight - 66 - Layout.DimmerExpansion || p.X > _dimRight ||
            p.Y < _dimY || p.Y > _dimY + 66)) SetDimmer(false);
        if (CancelOnBackground(p)) e.Handled = true;
    }

    bool CancelOnBackground(Point p)
    {
        if (_draft == null || _editPointer != null || Layout.DropTarget(_boxes, -1, p.X, p.Y) >= 0) return false;
        // Both the text button and the adjacent Settings action have their own click handlers.
        if (p.X >= 1580 && p.X <= 1902 && p.Y >= 9 && p.Y <= 75 &&
            (p.X <= 1704 || p.X >= 1720)) return false;
        FinishEdit(false);
        return true;
    }

    void AddDimmer(Canvas c, double right, double y)
    {
        _dimRight = right; _dimY = y;
        const double width = 66 + Layout.DimmerExpansion;
        var tray = _brightnessTray = c.At(new Canvas(), right - width, y, width, 66);
        tray.At(Round(Card, 33), 0, 0, width, 66);
        var slider = _brightnessSlider = tray.At(new Slider
        {
            Minimum = 10, Maximum = 100, Value = _prefs.Brightness, StepFrequency = 1,
            SmallChange = 1, LargeChange = 10, IsThumbToolTipEnabled = false,
            Opacity = 0, VerticalAlignment = VerticalAlignment.Center
        }, 66, 3, 248, 60);
        slider.Named("HQ brightness");
        AutomationProperties.SetHelpText(slider, "Adjust HQ only. The display and room lights stay unchanged.");
        // Keep the native range for keyboard and accessibility. The full 248 by 60
        // surface drives the same value and centers the thumb on the icon baseline.
        var track = tray.At(new Canvas { Background = Brush(Clear), ManipulationMode = ManipulationModes.None },
            66, 3, 248, 60);
        var outline = track.At(new Border { BorderBrush = Brush(Ink), BorderThickness = new(2),
            CornerRadius = new(23), IsHitTestVisible = false }, 0, 4, 248, 52);
        outline.Show(false);
        slider.GotFocus += (_, _) => outline.Show(slider.FocusState == FocusState.Keyboard);
        slider.LostFocus += (_, _) => outline.Show(false);
        const double radius = 14, span = 248 - 2 * radius;
        track.At(Round(Dark ? "666A72" : "A6AAB1", 3), radius, 27, span, 6);
        var fill = track.At(Round(Dark ? Accent : "CC8B00", 3), radius, 27, 0, 6);
        var thumb = track.At(new Ellipse { Fill = Brush(Ink), Stroke = Brush(Card), StrokeThickness = 2 },
            0, 30 - radius, radius * 2, radius * 2);
        void Paint()
        {
            fill.Width = span * (slider.Value - slider.Minimum) / (slider.Maximum - slider.Minimum);
            Canvas.SetLeft(thumb, fill.Width);
        }
        Paint();
        uint? pointer = null;
        void Seek(PointerRoutedEventArgs e)
        {
            double position = Math.Clamp((e.GetCurrentPoint(track).Position.X - radius) / span, 0, 1);
            slider.Value = Math.Round(slider.Minimum + (slider.Maximum - slider.Minimum) * position);
            e.Handled = true;
        }
        track.PointerPressed += (_, e) =>
        {
            if (pointer != null || !track.CapturePointer(e.Pointer)) return;
            pointer = e.Pointer.PointerId;
            slider.Focus(FocusState.Pointer); Seek(e); Bounce(thumb, .18f);
        };
        track.PointerMoved += (_, e) => { if (pointer == e.Pointer.PointerId) Seek(e); };
        track.PointerReleased += (_, e) =>
        {
            if (pointer != e.Pointer.PointerId) return;
            Seek(e); pointer = null; track.ReleasePointerCapture(e.Pointer);
        };
        track.PointerCanceled += (_, _) => pointer = null;
        track.PointerCaptureLost += (_, _) => pointer = null;
        var amount = tray.Label($"{_prefs.Brightness}%", 319, 0, 81, 66, 21, Ink, true, TextAlignment.Center).Tabular();
        var sun = _brightnessButton = c.At(Btn("Dim HQ", () => SetDimmer(!_dimming), bg: Card, iconOnly: true),
            right - (_dimming ? width : 66), y, 66, 66);
        sun.CornerRadius = new(33);
        sun.Content = Art(new MotionArt.Daylight { Color_FFFFFF = Brush(Ink).Color }, 31, 31, play: false);
        void Explain() => AutomationProperties.SetItemStatus(sun, $"{_prefs.Brightness}% brightness");
        Explain(); tray.Show(_dimming);
        ToolTipService.SetToolTip(sun, "Adjust HQ brightness");
        slider.ValueChanged += (_, e) =>
        {
            _prefs.Brightness = Math.Clamp((int)Math.Round(e.NewValue), 10, 100);
            _brightnessDirty = true;
            _shadeLayer.Opacity = 1 - _prefs.Brightness / 100d;
            amount.Text = $"{_prefs.Brightness}%"; Paint(); Explain();
        };
    }

    void SetDimmer(bool open)
    {
        if (_dimming == open || _brightnessButton is not { } sun || _brightnessTray is not { } tray) return;
        _dimming = open;
        int shift = open ? Layout.DimmerExpansion : -Layout.DimmerExpansion;
        Canvas.SetLeft(sun, _dimRight - 66 - (open ? shift : 0));
        tray.Show(open);
        if (Motion)
        {
            var slide = new TranslateTransform(); sun.RenderTransform = slide;
            Animate(slide, "X", shift, 0, 265);
            if (open) Animate(tray, "Opacity", 0, 1, 230);
            if (sun.Content is AnimatedVisualPlayer art) _ = art.PlayAsync(0, 1, false);
        }
        _quickControls?.Show(!_compact || !open);
        PositionQuick();
        if (_compact)
        {
            shift = open ? Layout.DimmerExpansion - Layout.StripControls : Layout.StripControls - Layout.DimmerExpansion;
            var b = _boxes[5];
            var resized = _boxes[5] = b with { Width = b.Width - shift };
            if (Motion) Move(_frames[5], b, resized, 265);
            else _frames[5].Place(b.X, b.Y, resized.Width, b.Height);
            _panels[5].Width = resized.Width;
            _panels[5].Clip = new RectangleGeometry { Rect = new(0, 0, resized.Width, b.Height) };
            MetersTile();
        }
        if (open && sun.FocusState == FocusState.Keyboard) _brightnessSlider?.Focus(FocusState.Keyboard);
        if (!open && _brightnessDirty) { Save(); _brightnessDirty = false; }
    }
}
