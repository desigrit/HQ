using Microsoft.UI.Windowing;

namespace HQ;

internal sealed partial class MainWindow
{
    Canvas? _settings;
    int _page, _searchId;
    StackPanel? _options;
    UIElement? _shade;
    const int CaptionPage = 5, AzurePage = 6;
    static readonly string[] Pages = ["Tiles", "Lights", "Weather", "Devices", "Display", "Captions", "Azure"];
    ModelStatus[] _modelInfo = [];
    bool _readingCatalog, _catalogFailed;
    string? _shownDevice;
    TextBlock? _previewLabel;
    Button? _previewStop;
    Func<Action, bool>? _deviceGuard;
    readonly Dictionary<int, Tile> _manualSizes = [];

    void HideSettings()
    {
        if (_settings == null || _deviceGuard?.Invoke(HideSettings) == true) return;
        _deviceGuard = null; _manualSizes.Clear();
        _stage.Children.Remove(_settings); _settings = null; _options = null;
        if (_shade != null) _stage.Children.Remove(_shade);
        _shade = null; _previewLabel = null; _previewStop = null; PlaceNotice();
        _board.IsHitTestVisible = true; _board.RenderTransform = null; _searchId++;
        if (Motion)
        {
            var transform = new CompositeTransform(); _board.RenderTransform = transform;
            Animate(transform, "ScaleX", .56, 1); Animate(transform, "ScaleY", .56, 1);
            Animate(transform, "TranslateX", 810, 0); Animate(transform, "TranslateY", 164, 0);
        }
        Save();
    }
    void Settings(int page)
    {
        if (_draft != null || _deviceGuard?.Invoke(() => Settings(page)) == true) return;
        CloseQuickPanel();
        if (_dimming) SetDimmer(false);
        _deviceGuard = null;
        bool switched = page != _page;
        _page = page;
        bool open = _settings == null;
        if (open)
        {
            _board.IsHitTestVisible = false;
            var transform = new CompositeTransform { ScaleX = .56, ScaleY = .56, TranslateX = 810, TranslateY = 164 };
            _board.RenderTransform = transform;
            if (Motion)
            {
                Animate(transform, "ScaleX", 1, .56); Animate(transform, "ScaleY", 1, .56);
                Animate(transform, "TranslateX", 0, 810); Animate(transform, "TranslateY", 0, 164);
            }
            var overlay = new Canvas { Background = Brush(Clear) }; _shade = overlay;
            overlay.Tapped += (_, e) =>
            {
                if (_stopButton is { } stop && Listening)
                {
                    var p = e.GetPosition(stop);
                    if (p.X >= 0 && p.X < stop.ActualWidth && p.Y >= 0 && p.Y < stop.ActualHeight)
                    {
                        e.Handled = true; StopListening(); return;
                    }
                }
                HideSettings();
            };
            _stage.At(overlay, 786, 0, 1134, 720);
            _previewLabel = overlay.Label("Live preview", 27, 84, 1000, 52, 25, Muted, true);
        }
        else _stage.Children.Remove(_settings!);
        _searchId++;
        if (_previewLabel != null) _previewLabel.Foreground = Brush(Muted);
        if (_shade is Canvas preview)
        {
            if (_previewStop != null) preview.Children.Remove(_previewStop);
            _previewStop = preview.At(Btn("Stop captions", StopListening, size: 22, bg: Accent, color: Black), 898, 80, 204, 60);
            _previewStop.Show(Listening);
        }
        var panel = new Canvas { Background = Brush(Card) };
        _settings = _stage.At(panel, 0, 0, 780, 720);
        PlaceNotice();
        panel.Label("Settings", 30, 13, 360, 65, 38, Ink, true);
        panel.At(Btn("Done", HideSettings, size: 23, bg: Ink, color: Bg), 615, 18, 132, 55);
        for (int i = 0; i < Pages.Length; i++)
        {
            int index = i;
            var tab = panel.At(Btn(Pages[i], () => { if (index != _page) Settings(index); },
                size: 20, bg: page == i ? Ink : Clear, color: page == i ? Bg : Muted), 20 + 106 * i, 90, 104, 53);
            AutomationProperties.SetItemStatus(tab, page == i ? "Selected" : "");
        }
        _options = new StackPanel { Spacing = 10, Padding = new(0, 4, 0, 24) };
        panel.At(Scroll(_options), 30, 156, 735, 564);
        switch (page)
        {
            case 0: TileSettings(); break;
            case 1: LightSettings(); break;
            case 2: WeatherSettings(); break;
            case 3: DeviceSettings(); break;
            case 4: DisplaySettings(); break;
            case CaptionPage: CaptionSettings(); break;
            case AzurePage: AzureSettings(); break;
        }
        if (open && Motion)
        {
            var tx = new TranslateTransform(); panel.RenderTransform = tx; Animate(tx, "X", -160, 0);
            Animate(panel, "Opacity", 0, 1, 210);
        }
        else if (switched) Arrive(_options);
    }

    Canvas Row(double height = 62)
    {
        var row = new Canvas { Width = 710, Height = height, HorizontalAlignment = HorizontalAlignment.Left };
        _options!.Children.Add(row); return row;
    }
    TextBlock Hint(string message, bool title = false)
    {
        var t = Text(message, title ? 24 : 20, title ? Ink : Muted, title);
        t.TextWrapping = TextWrapping.Wrap; t.Margin = new(3, title ? 8 : 0, 20, 4);
        _options!.Children.Add(t); return t;
    }
    void TileSettings()
    {
        var normal = Layout.Arrange(_prefs.Tiles, pins: _prefs.Pins.Count);
        foreach (int id in Layout.Order(_prefs.Tiles))
        {
            int i = id;
            var t = _prefs.Tiles[i]; var row = Row(64);
            void Toggle()
            {
                t.Enabled = !t.Enabled;
                if (i == 0 && !t.Enabled)
                {
                    _modelRequest = false;
                    if (_speech.Buffer.Live) StopListening();
                }
                _palette = null;
                if (t.Enabled && i == 4) Wake(_weatherSignal);
                if (t.Enabled && i == 2) WakeMedia();
                if (t.Enabled && i == Layout.GitHub) { Wake(_gitSignal); Wake(_allowanceSignal); }
                if (i == Layout.Azure) AzureVisibility(t.Enabled);
                Relayout(); Save(); Settings(0);
            }
            row.At(Switch("Show " + Layout.Titles[i], t.Enabled, Toggle), 0, 0, 74, 64);
            row.Label(Layout.Titles[i], 94, 0, 211, t.Manual ? 38 : 64, 24, t.Enabled ? Ink : Muted, true);
            if (t.Manual)
            {
                string details = normal.TryGetValue(i, out var b) ? $"Manual  ·  {b.Width} × {b.Height}" : "Manual";
                row.Label(details, 95, 35, 277, 28, 18, Teal, true).Tabular();
            }
            else if (_manualSizes.TryGetValue(i, out var old))
            {
                var undo = row.At(Btn("Undo", () =>
                {
                    _prefs.Tiles[i] = old with { Enabled = t.Enabled, Position = t.Position };
                    _manualSizes.Remove(i); Relayout(); Save(); Settings(0);
                }, size: 18, bg: Clear, color: Teal), 304, 5, 87, 54);
                undo.Named("Restore " + Layout.Titles[i] + " manual size");
            }
            row.At(Round(Pad, 33), 403, 2, 301, 60);
            for (int j = 0; j < 3; j++)
            {
                int n = j; bool selected = !t.Manual && t.Size == n;
                var preset = Btn(new[] { "S", "M", "L" }[j], () =>
                {
                    if (selected) return;
                    if (t.Manual) _manualSizes[i] = t with { };
                    t.Preset(n); Relayout(); Save(); Settings(0);
                },
                    size: 22, bg: selected ? Ink : Pad, color: selected ? Bg : Ink);
                preset.Named(Layout.Titles[i] + " " + new[] { "small", "medium", "large" }[j]);
                AutomationProperties.SetItemStatus(preset, selected ? "Selected" : "");
                preset.IsEnabled = t.Enabled;
                row.At(preset, 407 + 98 * j, 6, 96, 52);
            }
        }
        var meters = Row(64);
        string[] names = ["CPU", "GPU + VRAM", "Network"];
        for (int i = 0; i < 3; i++)
        {
            int index = i; bool selected = _prefs.Meters[i];
            var option = Btn(names[i], () =>
            {
                if (_prefs.Meters[index] && _prefs.Meters.Count(on => on) == 1) _prefs.Tiles[5].Enabled = false;
                else _prefs.Meters[index] = !_prefs.Meters[index];
                Save(); Relayout(); Settings(0);
            }, selected ? "\uE73E" : null, 20, selected ? Ink : Pad, selected ? Bg : Ink);
            option.IsEnabled = _prefs.Tiles[5].Enabled;
            meters.At(option, 5 + i * 236, 3, 225, 55);
        }
    }
    void LightSettings()
    {
        Hint("Philips Hue Bridge", true);
        Hint("Press the round button on your Bridge, then tap Pair.");
        var line = Row();
        var ip = line.At(Field("Bridge IPv4 address", _prefs.Bridge), 0, 2, 520, 55);
        var message = Text(_hueOffline ? "Bridge offline. Check the address and pair again." : "", 19, Muted);
        message.TextWrapping = TextWrapping.Wrap; message.Show(_hueOffline);
        var pair = Btn("Pair", () => { }, size: 22, bg: Ink, color: Bg);
        line.At(pair, 538, 2, 164, 55);
        pair.Click += async (_, _) =>
        {
            pair.IsEnabled = false;
            try
            {
                string address = Lan.Host(ip.Text);
                var result = await Hue.Pair(address, Lifetime);
                if (_closed) return;
                if (_prefs.Certificate != result.Certificate) _prefs.Pins.Clear();
                _prefs.Bridge = address; _prefs.HueKey = Preferences.Protect(result.Key); _prefs.Certificate = result.Certificate;
                _hueOffline = false; ConnectHue(); Save(); Relayout(); if (_page == 1 && _settings != null) Settings(1);
                Notice("Bridge paired. Choose the favorites to show.");
            }
            catch (Exception e)
            {
                message.Text = e is ArgumentException or InvalidOperationException ? e.Message : "Couldn’t pair. Check the Bridge address and press its button again.";
                message.Show(true);
            }
            finally { pair.IsEnabled = true; }
        };
        _options!.Children.Add(message);
        if (_prefs.HueKey.Length == 0) return;
        var pins = Hint($"Favorites   ·   {_prefs.Pins.Count} pinned", true);
        Hint("Tap a light to switch it on or off. Swipe to dim or brighten it. Tap the palette for scenes and colors.");
        if (_home.Lights.Length == 0) Hint("Waiting for the Bridge to report lights and rooms.");
        foreach (var lamp in _home.Lights)
        {
            var row = Row(59); bool pinned = _prefs.Pins.Contains(lamp.Key);
            row.Label(lamp.Name, 4, 0, 378, 58, 23, Ink, true);
            row.Label(lamp.Key.StartsWith("groups/") ? "Group" : "Light", 390, 0, 95, 58, 18, Muted);
            Button? button = null;
            void Paint()
            {
                if (button != null) row.Children.Remove(button);
                button = row.At(Btn(pinned ? "Pinned" : "Pin", () =>
                {
                    if (pinned) _prefs.Pins.Remove(lamp.Key); else _prefs.Pins.Add(lamp.Key);
                    pinned = !pinned; Save(); _palette = null; _lampPage = 0; Relayout();
                    pins.Text = $"Favorites   ·   {_prefs.Pins.Count} pinned"; Paint();
                }, pinned ? "\uE73E" : "\uE718", 20, pinned ? Ink : Pad, pinned ? Bg : Ink), 530, 1, 171, 54);
            }
            Paint();
        }
    }
    void WeatherSettings()
    {
        Hint("Temperature", true);
        var choices = Row();
        for (int i = 0; i < 2; i++)
        {
            bool us = i == 0, selected = _prefs.Fahrenheit == us;
            choices.At(Btn(us ? "Fahrenheit  °F" : "Celsius  °C", () =>
            {
                if (_prefs.Fahrenheit != us) { _prefs.Fahrenheit = us; RefreshWeather(); Settings(2); }
            }, size: 21, bg: selected ? Ink : Pad, color: selected ? Bg : Ink), i * 243, 0, 231, 58);
        }
        Hint(_prefs.Location?.Name ?? "Forecast location", true);
        var line = Row();
        var query = line.At(Field("City or postal code", ""), 0, 0, 521, 56);
        var status = Hint("Search by city or postal code, then choose a location.");
        var results = new StackPanel { Spacing = 6 }; _options!.Children.Add(results);
        async Task Search()
        {
            if (query.Text.Trim().Length < 2) { status.Text = "Enter at least two characters."; return; }
            int request = ++_searchId;
            results.Children.Clear(); status.Text = "Searching…";
            try
            {
                var places = await Forecast.Search(query.Text, Lifetime);
                if (request != _searchId || _closed) return;
                status.Text = places.Length == 0 ? "No results. Try a nearby city." : "Select the location for your forecast.";
                foreach (var place in places)
                {
                    var result = Btn(place.Name, () =>
                    {
                        _prefs.Location = place; RefreshWeather(); Settings(2);
                    }, size: 20);
                    result.Height = 56; results.Children.Add(result);
                }
            }
            catch { if (request == _searchId) status.Text = "Couldn’t reach Open-Meteo. Check your connection and try again."; }
        }
        line.At(Btn("Search", () => _ = Search(), size: 21, bg: Ink, color: Bg), 538, 0, 164, 56);
        query.KeyDown += (_, e) => { if (e.Key == VirtualKey.Enter) _ = Search(); };
        Hint("Tap the forecast row to switch between four hours and four days.");
        Hint("Forecast and geocoding by Open-Meteo.");
        Row().At(Btn("Weather data and licence", async () => await Launcher.LaunchUriAsync(new Uri("https://open-meteo.com/en/licence")), "\uE8A7", 18, Clear, Teal), 0, 0, 300, 50);
    }
    PasswordBox Password(string label, string current)
    {
        var field = new PasswordBox { Password = Preferences.Reveal(current), PlaceholderText = label, FontSize = 21, CornerRadius = new(14), Padding = new(14, 9, 12, 8), VerticalContentAlignment = VerticalAlignment.Center };
        field.Named(label); return field;
    }
    void DeviceSettings()
    {
        Hint("Shelly plug", true);
        Hint("Use the local IP of your metering plug. Leave the password empty if the plug has no sign-in.");
        var line = Row();
        var ip = line.At(Field("Plug IPv4 address", _prefs.Plug), 0, 0, 411, 56);
        var user = line.At(Field("Username", _prefs.PlugUser), 425, 0, 276, 56);
        var auth = Row();
        var password = auth.At(Password("Plug password", _prefs.PlugPassword), 0, 0, 411, 56);
        var result = Hint("Drag across the power graph to inspect the last hour.");
        var savedPlug = (ip.Text, user.Text, password.Password);
        Action? leave = null;
        var warning = _settings!.Label("Unsaved edits", 222, 18, 199, 55, 20, Ink, true, TextAlignment.Right);
        var discard = _settings!.At(Btn("Discard", () =>
        {
            _deviceGuard = null; leave?.Invoke();
        }, size: 20, bg: Pad), 439, 18, 154, 55);
        void Warning(bool visible) { warning.Show(visible); discard.Show(visible); }
        Warning(false);
        Button? connect = null;
        async Task Pair()
        {
            connect!.IsEnabled = false;
            result.Text = "Checking the plug…";
            try
            {
                string host = Lan.Host(ip.Text), name = user.Text.Trim(), secret = password.Password;
                using var test = new Shelly(host, name, secret);
                double reading = await test.Watts(Lifetime);
                if (_closed || connect.Parent != auth || _page != 3 || _settings == null || auth.Parent != _options) return;
                if (_prefs.Plug != host) { _history = new(); _lastGood = default; }
                _prefs.Plug = host; _prefs.PlugUser = name; _prefs.PlugPassword = Preferences.Protect(secret);
                ConnectShelly(); Save(); PowerTile();
                savedPlug = (host, name, secret); Warning(false);
                result.Text = $"Plug connected   ·   {reading:0.#} W";
            }
            catch (Exception e) { result.Text = e is ArgumentException ? e.Message : "Could not read watts. Check the address, password and plug model."; }
            finally { connect.IsEnabled = true; }
        }
        connect = auth.At(Btn("Test and save", () => _ = Pair(), size: 21, bg: Ink, color: Bg), 425, 0, 276, 56);
        Hint("VLC local controls", true);
        Hint("Windows selects the active player. If VLC is missing, enable its Web interface for localhost and enter its port and password here.");
        var v = Row();
        var port = v.At(Field("Port", _prefs.VlcPort.ToString()), 0, 0, 121, 56);
        var pass = v.At(Password("VLC password", _prefs.VlcPassword), 134, 0, 373, 56);
        var vlc = Hint("Clear the password and save to disable local VLC controls.");
        var savedVlc = (port.Text, pass.Password);
        var repo = Field("owner/repository", _prefs.GitHubRepo);
        _deviceGuard = next =>
        {
            if (savedPlug == (ip.Text.Trim(), user.Text.Trim(), password.Password) && savedVlc == (port.Text, pass.Password)
                && repo.Text.Trim() == _prefs.GitHubRepo) return false;
            leave = next; Warning(true); return true;
        };
        v.At(Btn("Save", () =>
        {
            if (!int.TryParse(port.Text, out int n) || n is < 1 or > 65535) { vlc.Text = "Enter a port between 1 and 65535."; return; }
            _prefs.VlcPort = n; _prefs.VlcPassword = Preferences.Protect(pass.Password);
            _media.ConfigureVlc(n, pass.Password); WakeMedia(); Save();
            savedVlc = (port.Text, pass.Password); Warning(false);
            vlc.Text = pass.Password.Length > 0 ? "VLC settings saved." : "VLC local controls disabled.";
        }, size: 21, bg: Ink, color: Bg), 521, 0, 180, 56);
        Hint("GitHub", true);
        Hint("HQ uses your GitHub CLI sign-in. Leave this field empty to monitor your six most recently pushed repositories.");
        var git = Row();
        git.At(repo,0,0,500,56);
        var info = Hint("Use owner/repository to follow a single repository.");
        git.At(Btn("Save",() =>
        {
            string path=repo.Text.Trim();
            if (path.Length>0 && !GitHub.Valid(path)) { info.Text="Enter owner/repository or clear the field."; return; }
            _prefs.GitHubRepo=path;
            _builds=null; _githubError=null;
            GitHubTile(); Save(); Wake(_gitSignal); Warning(false);
            info.Text = path.Length==0 ? "Following your recent repositories." : "Following "+path+".";
        },size:21,bg:Ink,color:Bg),521,0,180,56);
        Hint("Compute allowance", true);
        if (_allowance is { } allowance && _builds?.User.Name == allowance.Login)
        {
            Hint("The header estimates remaining compute. If a repository changed visibility, enter the amount used from GitHub Billing to match this month.");
            var match = Row();
            var input = match.At(Field("Compute used in USD", ""), 0, 0, 323, 56);
            var note = Hint("Updates every 15 minutes. Adjustments expire each month.");
            match.At(Btn("Match billing", () =>
            {
                if (_allowance != allowance || !allowance.IsFor(_builds?.User.Name ?? "", DateOnly.FromDateTime(DateTime.UtcNow)))
                { note.Text = "Usage changed. Reopen Devices and try again."; return; }
                if (!decimal.TryParse(input.Text.Trim(), System.Globalization.NumberStyles.AllowDecimalPoint,
                    System.Globalization.CultureInfo.InvariantCulture, out decimal used) || used < 0 || used > allowance.Limit)
                { note.Text = "Enter an amount from zero to the included allowance."; return; }
                _prefs.GitHubCompute = new(allowance.Login, allowance.Month, allowance.Measured, used);
                Save(); GitHubTile(); input.Text = ""; note.Text = "Matched to GitHub Billing for this month.";
            }, size:19, bg:Ink, color:Bg),335,0,200,56);
            match.At(Btn("Use API", () =>
            {
                _prefs.GitHubCompute = null;
                Save(); GitHubTile(); input.Text = ""; note.Text = "Using the API estimate.";
            }, size:19),547,0,154,56);
        }
        else Hint("To show remaining compute, enable GitHub and authorize billing with gh auth refresh -h github.com -s user.");
    }
    async Task ReadCatalog()
    {
        _readingCatalog = true;
        try
        {
            var token = Lifetime;
            _modelInfo = await Task.Run(() => Speech.Catalog(token), token);
            _catalogFailed = _modelInfo.Length == 0;
        }
        catch (Exception) { _catalogFailed = true; }
        finally { _readingCatalog = false; }
        if (!_closed && _settings != null && _page == CaptionPage) Settings(CaptionPage);
    }

    void CaptionSettings()
    {
        if (_modelInfo.Length == 0 && !_readingCatalog && !_catalogFailed && !App.Testing) _ = ReadCatalog();
        var head = Row(45);
        head.At(SunnoMark(), 0, 2, 41, 41);
        head.Label("Speech model", 53, 0, 305, 45, 26, Ink, true);
        head.Label("powered by Sunno", 400, 0, 303, 45, 19, SunnoText, true, TextAlignment.Right);
        _shownDevice = _speech.Buffer.Device;
        string active = _shownDevice switch { "cuda" => "Running on GPU. ", "cpu" => "Running on CPU. ", _ => "" };
        Hint(Listening ? active + "Changes apply the next time you tap Listen." :
            _readingCatalog ? "Checking downloads and estimating caption delay on this PC." :
            _modelInfo.FirstOrDefault(m => m.Recommended) is { } best ?
            $"Recommended for this PC   ·   {SpeechModels.Find(best.Id).Title}   ·   ~{Math.Max(.1, best.Lag / 1000d):0.0} s delay" :
            "Tap Listen to download your choice and start captioning.");
        foreach (var model in SpeechModels.All)
        {
            var info = _modelInfo.FirstOrDefault(s => s.Id == model.Id);
            bool selected = model.Id == _prefs.Model;
            var row = Row(65);
            var btn = Btn(model.Title, () =>
            {
                _prefs.Model = model.Id;
                _modelRequest = false;
                Save();
                if (!Listening) CaptionsTile();
                Settings(CaptionPage);
            }, bg: selected ? SunnoPad : Clear);
            var cell = new Canvas { Width = 706, Height = 65 };
            var radio = new Ellipse { Stroke = Brush(selected ? SunnoText : Muted), StrokeThickness = 2 };
            cell.At(radio, 15, 21, 23, 23);
            if (selected) cell.At(new Ellipse { Fill = Brush(SunnoText) }, 20, 26, 13, 13);
            cell.Label(model.Title, 53, 3, 252, 32, 22, Ink, true);
            cell.Label(model.Detail, 53, 34, 470, 26, 17, Muted);
            if (info?.Recommended == true)
                cell.Label("Recommended", 308, 5, 162, 30, 17, SunnoText, true);
            var size = info?.Ready == true ? "Downloaded" : model.Size;
            cell.Label(size, 510, info == null ? 16 : 4, 176, 32, 20, info?.Ready == true ? SunnoText : Ink, true, TextAlignment.Right);
            if (info != null)
            {
                var actual = _speech.CurrentModel == model.Id ? _shownDevice : null;
                string device = (actual ?? info.Device) == "cuda" ? "GPU" : "CPU";
                string label = actual != null ? $"{device}  ·  In use" : $"{device}  ·  ~{Math.Max(.1, info.Lag / 1000d):0.0} s delay";
                cell.Label(label, 488, 34, 198, 26, 17, Muted, false, TextAlignment.Right);
            }
            btn.Content = cell; btn.CornerRadius = new(17);
            btn.Named($"{model.Title}, {size}" + (selected ? ", selected" : ""));
            row.At(btn, 0, 0, 706, 65);
        }
        if (_catalogFailed)
            Row().At(Btn("Retry model check", () => { _catalogFailed = false; Settings(CaptionPage); }, size: 19), 0, 0, 243, 52);
    }

    void DisplaySettings()
    {
        var heading = Row(42);
        heading.Label("Theme", 3, 0, 180, 42, 25, Ink, true);
        heading.Label("System follows Windows", 200, 0, 490, 42, 19, Muted, false, TextAlignment.Right);
        var themes = Row(70);
        themes.At(Round(Pad, 35), 0, 0, 695, 70);
        (ThemeMode Mode, string Icon)[] choices =
            [(ThemeMode.Light, "\uE706"), (ThemeMode.Dark, "\uE708"), (ThemeMode.System, "\uE7F8")];
        for (int i = 0; i < choices.Length; i++)
        {
            var (mode, glyph) = choices[i];
            bool selected = _prefs.Theme == mode;
            var button = Btn(mode.ToString(), () => ChooseTheme(mode), glyph, 22,
                selected ? Ink : Pad, selected ? Bg : Ink);
            button.CornerRadius = new(30);
            button.Named($"{mode} theme" + (selected ? ", selected" : ""));
            themes.At(button, 5 + 229 * i, 5, 227, 60);
        }

        var motion = Row(64);
        motion.Label("Animations", 3, 0, 210, 64, 23, Ink, true);
        motion.Label("Button feedback and transitions", 194, 0, 414, 64, 19, Muted);
        motion.At(Switch("Animations", _prefs.Animations, () =>
        {
            Ui.Animations = _prefs.Animations = !_prefs.Animations;
            Save(); Relayout(false); Settings(4);
        }), 621, 0, 74, 64);
        Hint("Companion display", true);
        Hint("Choose a display to fill its screen. HQ remembers your selection.");
        int n = 1;
        foreach (var d in Displays())
        {
            var bounds = d.OuterBounds;
            string name = $"Display {n++}   ·   {bounds.Width} × {bounds.Height}" + (d.IsPrimary ? "   ·   Primary" : "");
            var row = Row();
            row.At(Btn(name, () =>
            {
                _prefs.Display = d.DisplayId.Value.ToString(); _prefs.FullScreen = true; Save(); HideSettings(); SetScreen(d, true);
            }, "\uE7F8", 22), 0, 0, 695, 59);
        }
        Row().At(Btn(AppWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen ? "Use a window" : "Full screen", () =>
        {
            HideSettings(); ToggleFull();
        }, "\uE740", 21), 0, 0, 277, 57);
        Hint("F11 toggles full screen. Escape closes Settings or leaves full screen.");
        Row().At(Btn("Exit HQ", () => Close(), "\uE7E8", 21), 0, 0, 184, 56);
    }
}
