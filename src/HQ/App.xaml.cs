using Microsoft.UI.Windowing;
using Windows.Graphics;

namespace HQ;

public partial class App : Application
{
    MainWindow? _main;
    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) => Report(e.Exception);
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try { _main = new MainWindow(); _main.Activate(); }
        catch (Exception ex) { Report(ex); throw; }
    }

    public static bool Testing => Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true" &&
        Environment.GetCommandLineArgs().Contains("--smoke");

    static void Report(Exception e)
    {
        try
        {
            var location = Testing ? Environment.CurrentDirectory : Preferences.Folder;
            Directory.CreateDirectory(location);
            File.WriteAllText(Path.Combine(location, "crash.txt"), Testing ? e.ToString() : e.GetType().Name + Environment.NewLine + e.StackTrace);
        }
        catch { }
    }
}

internal sealed partial class MainWindow : Window
{
    readonly Preferences _prefs = App.Testing && !VerifyThemeRestart ? new() : Preferences.Read();
    readonly Canvas _stage = new() { Width = 1920, Height = 720 };
    readonly Canvas _board = new() { Width = 1920, Height = 720 };
    readonly Canvas _bar = new();
    readonly Border[] _frames = new Border[Layout.Count];
    readonly Canvas[] _panels = new Canvas[Layout.Count];
    readonly CancellationTokenSource _life = new();
    readonly Speech _speech;
    readonly TrayIcon _tray;
    readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly Viewbox _screen;
    readonly Grid _root;
    readonly Border _toast = new() { Padding = new(26, 15, 26, 15), CornerRadius = new(20), IsHitTestVisible = false };
    readonly Dictionary<int, Border> _cardNotices = [];
    Dictionary<int, Box> _boxes = [];
    TextBlock? _time, _date;
    int _toastId;
    bool _compact;
    bool _loaded;
    bool _closed;
    bool Listening => _speech.Buffer.Live && _draft == null;
    Tile[] Tiles => _draft ?? _prefs.Tiles;
    bool Motion => _prefs.Animations && !_closed;
    CancellationToken Lifetime => _life.Token;

    public MainWindow()
    {
        Title = "HQ";
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "HQ.ico"));
        AppWindow.IsShownInSwitchers = false;
        _speech = new Speech(Post);
        _speech.Changed += SpeechChanged; _speech.Failed += Notice;
        _stage.Children.Add(_board);
        _board.Children.Add(_bar);
        Canvas.SetZIndex(_bar, 5);
        _stage.At(_shadeLayer, 0, 0, 1920, 720);
        Canvas.SetZIndex(_shadeLayer, 1000);
        _shadeLayer.Opacity = 1 - _prefs.Brightness / 100d;
        Ui.Animations = _prefs.Animations;
        Ui.Activated = Feedback;
        for (int i = 0; i < Layout.Count; i++)
        {
            _panels[i] = new Canvas();
            var layers = i switch { Layout.GitHub => _gitLayers, Layout.Shelly => _powerLayers, _ => null };
            layers?.Children.Add(_panels[i]);
            _frames[i] = new Border { CornerRadius = new(32), Child = layers == null ? _panels[i] : layers };
            _frames[i].Named(Layout.Titles[i]);
            _board.Children.Add(_frames[i]);
        }
        _screen = new Viewbox { Stretch = App.Testing ? Stretch.None : Stretch.Uniform, Child = _stage };
        _root = new Grid { RequestedTheme = WindowTheme(_prefs.Theme), Children = { _screen } };
        _stage.At(_toast, 440, 605, 1040, 80); _toast.Show(false); Canvas.SetZIndex(_toast, 100);
        Content = _root;
        _root.KeyDown += OnKey;
        _root.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(OutsidePress), true);
        _root.ActualThemeChanged += (_, _) => { if (_loaded) Theme(); };
        _systemUi.AnimationsEnabledChanged += SystemMotionChanged;
        AppWindow.Changed += (_, change) =>
        {
            if (_loaded && !_closed && (change.DidVisibilityChange || change.DidPresenterChange))
                RefreshCardMotion();
        };
        _root.Loaded += (_, _) =>
        {
            if (_loaded) return;
            _loaded = true;
            Theme();
            _clock.Tick += (_, _) => Tick(); _clock.Start();
            if (App.Testing) _ = SmokeTest();
            else StartServices();
        };
        TargetDisplay();
        _tray = new TrayIcon(this, () =>
        {
            if (_draft != null) { Notice("Save or cancel the layout before opening Settings."); return; }
            if (_settings == null) Settings(0);
        });
        Closed += (_, _) =>
        {
            if (_brightnessDirty) Save();
            Ui.Activated = null;
            _systemUi.AnimationsEnabledChanged -= SystemMotionChanged;
            StopBranchFlow();
            StopPowerEdge();
            _closed = true; _tray.Dispose(); _clock.Stop(); _life.Cancel(); _speech.Dispose(); StopServices();
        };
        if (App.Testing) AppWindow.ResizeClient(new SizeInt32(1920, 720));
    }

    bool CardMotion => Motion && (App.Testing || _systemUi.AnimationsEnabled);
    void RefreshCardMotion()
    {
        if (!_loaded || _closed) return;
        GitHubTile();
        UpdatePower();
    }

    // Some WinAppSDK versions expose IVectorView but no IIterable for this collection.
    static DisplayArea[] Displays()
    {
        var areas = DisplayArea.FindAll();
        var result = new DisplayArea[areas.Count];
        for (int i = 0; i < result.Length; i++) result[i] = areas[i];
        return result;
    }

    void TargetDisplay()
    {
        var displays = Displays();
        var screen = displays.FirstOrDefault(d => d.DisplayId.Value.ToString() == _prefs.Display)
            ?? displays.FirstOrDefault(d => d.OuterBounds.Width == 1920 && d.OuterBounds.Height == 720);
        bool full = screen != null && _prefs.FullScreen;
        SetScreen(screen ?? DisplayArea.Primary, full);
    }
    void SetScreen(DisplayArea display, bool full)
    {
        if (AppWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen) AppWindow.SetPresenter(AppWindowPresenterKind.Default);
        var r = display.WorkArea;
        int w = Math.Min(1600, (int)(r.Width * .85)), h = Math.Min((int)(r.Height * .83), (int)(w * .375) + 42);
        AppWindow.MoveAndResize(new RectInt32(r.X + (r.Width - w) / 2, r.Y + (r.Height - h) / 2, w, h));
        if (full) AppWindow.SetPresenter(AppWindowPresenterKind.FullScreen);
        AppWindow.IsShownInSwitchers = false;
    }
    void ToggleFull()
    {
        bool full = AppWindow.Presenter.Kind != AppWindowPresenterKind.FullScreen;
        var display = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary);
        _prefs.Display = display.DisplayId.Value.ToString(); _prefs.FullScreen = full;
        SetScreen(display, full); Save();
    }
    void OnKey(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.F11) ToggleFull();
        else if (e.Key == VirtualKey.Escape)
        {
            if (_quickPanel != null) CloseQuickPanel();
            else if (_dimming) SetDimmer(false);
            else if (_draft != null) FinishEdit(false);
            else if (_settings != null) HideSettings();
            else if (_palette != null) { _palette = null; LightsTile(); }
            else if (AppWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen) ToggleFull();
        }
        else return;
        e.Handled = true;
    }
    static ElementTheme WindowTheme(ThemeMode mode) => mode switch
    {
        ThemeMode.Light => ElementTheme.Light,
        ThemeMode.Dark => ElementTheme.Dark,
        _ => ElementTheme.Default
    };

    void ChooseTheme(ThemeMode mode)
    {
        if (_prefs.Theme == mode) return;
        _prefs.Theme = mode;
        Save();
        var current = _settings;
        _root.RequestedTheme = WindowTheme(mode);
        // Choosing a fixed theme matching Windows can leave ActualTheme unchanged.
        if (current != null && current == _settings) Settings(_page);
    }

    void Theme()
    {
        Dark = _root.ActualTheme == ElementTheme.Dark;
        _root.Background = _board.Background = _stage.Background = Brush(Bg);
        if (_draft != null) BuildEditor();
        Relayout(false);
        if (_settings != null) Settings(_page);
    }
    void Post(Action action) => DispatcherQueue.TryEnqueue(() => { if (!_closed) action(); });
    void Save()
    {
        if (App.Testing) return;
        try { _prefs.Save(); } catch (Exception) { Notice("Windows could not save your settings."); }
    }
    void PlaceNotice()
    {
        bool live = Listening && _settings == null;
        _toast.Place(440, live ? 6 : 605, 1040, live ? 68 : 80);
    }
    async void Notice(string text)
    {
        if (_closed) return;
        int id = ++_toastId;
        PlaceNotice();
        _toast.Background = Brush(Ink); _toast.Child = Text(text, 23, Bg, true, TextAlignment.Center); _toast.Show(true);
        await Task.Delay(4000);
        if (!_closed && id == _toastId) _toast.Show(false);
    }
    async void CardNotice(int id, string text)
    {
        if (_closed || _draft != null || !_boxes.TryGetValue(id, out var b)) return;
        var message = new Border { CornerRadius = new(22), Background = Brush(Ink), IsHitTestVisible = false,
            Child = Text(text, 19, Bg, true, TextAlignment.Center) };
        AutomationProperties.SetLiveSetting(message, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        message.Named(text);
        // Keep the message alive when polling redraws a card's contents.
        if (_cardNotices.Remove(id, out var previous)) _board.Children.Remove(previous);
        _cardNotices[id] = _board.At(message, b.X + 12, b.Y + 8, b.Width - 24, 46);
        await Task.Delay(4000);
        if (_closed || _cardNotices.GetValueOrDefault(id) != message) return;
        _board.Children.Remove(message); _cardNotices.Remove(id);
    }
    void Tick()
    {
        var now = DateTime.Now;
        if (_time != null) _time.Text = Layout.Time(now);
        if (_date != null) _date.Text = now.ToString("ddd, MMM d");
        if (_brightnessDirty) { Save(); _brightnessDirty = false; }
        MediaPosition();
    }
    void Header()
    {
        CloseQuickPanel();
        var c = _bar; c.Children.Clear();
        int h = _compact ? _boxes[5].Height + 8 : 84;
        c.Place(0, 0, 1920, h);
        var now = DateTime.Now;
        double mid = h / 2d;
        _time = c.Label(Layout.Time(now), 14, mid - 39, 186, 43, 32, Ink, true, TextAlignment.Center).Type(600, -32).Tabular();
        _date = c.Label(now.ToString("ddd, MMM d"), 14, mid + 3, 186, 32, 19, Muted, false, TextAlignment.Center);
        double y = mid - 33;
        _layoutAction = null;
        _rowChoices = null;
        if (_draft != null)
        {
            AddRowChoices(c, y);
            double end = _rowChoices == null ? 1560 : Canvas.GetLeft(_rowChoices) - 94;
            _editHint = c.Label(EditHint, 208, 0, end - 216, h, 22, Muted, false, TextAlignment.Center);
            _layoutAction = c.At(Btn("Save", () => FinishEdit(true), size: 25, bg: Accent, color: Black), 1580, y, 124, 66);
            _layoutAction.Named("Save layout");
        }
        else
        {
            AddDimmer(c, Listening ? 1704 : 1622, y);
            QuickButtons(c, y);
            if (!Listening && Tiles.Count(t => t.Enabled) > 1)
                _layoutAction = c.At(ActionIcon("Edit layout", "\uE70F", BeginEdit, 25, Card, Ink), 1638, y, 66, 66);
        }
        if (_layoutAction != null) _layoutAction.CornerRadius = new(33);
        var settings = Btn("Settings", () => { if (_draft != null) FinishEdit(false); Settings(0); }, "\uE713", 26, Card);
        settings.CornerRadius = new(33);
        c.At(settings, 1720, y, 182, 66);
    }

    void Relayout(bool animate = true)
    {
        foreach (var message in _cardNotices.Values) _board.Children.Remove(message);
        _cardNotices.Clear();
        var old = _boxes;
        _boxes = Layout.Arrange(Tiles, Listening, _draft == null ? SavedTop : _draftTop);
        _compact = Listening && _prefs.Tiles[5].Enabled;
        if (_compact && _dimming) _boxes[5] = _boxes[5] with { Width = _boxes[5].Width - (Layout.DimmerExpansion - Layout.StripControls) };
        PlaceNotice(); _previewStop?.Show(Listening);
        Header();
        _empty?.Show(false);
        if (_boxes.Count == 0)
        {
            _empty ??= _board.At(Btn("Choose tiles", () => Settings(0), "\uE710", 26, Accent, Black), 800, 330, 320, 82);
            _empty.Show(true);
        }
        for (int i = 0; i < Layout.Count; i++)
        {
            var frame = _frames[i];
            if (!_boxes.TryGetValue(i, out var b))
            {
                frame.Show(false); _panels[i].Children.Clear(); continue;
            }
            frame.Show(_draft == null);
            frame.IsHitTestVisible = _draft == null;
            frame.Background = Brush(i == 0 ? CaptionFace : i == 5 && _compact ? Bg : Card);
            _panels[i].Width = b.Width; _panels[i].Height = b.Height;
            _panels[i].Clip = new RectangleGeometry { Rect = new(0, 0, b.Width, b.Height) };
            if (animate && Motion) Move(frame, old.GetValueOrDefault(i), b);
            else { frame.RenderTransform = null; frame.Place(b.X, b.Y, b.Width, b.Height); }
        }
        CaptionsTile(); LightsTile(); MediaTile(); PowerTile(); WeatherTile(); MetersTile(); GitHubTile(); AzureTile();
        if (_draft != null) PositionGrips();
    }
    Button? _empty;
}
