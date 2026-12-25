using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace HQ;

internal sealed partial class MainWindow
{
    static bool VerifyThemeRestart => App.Testing && Environment.GetCommandLineArgs().Contains("--theme-restart");
    static bool VerifyBackgroundSpeech => App.Testing && Environment.GetCommandLineArgs().Contains("--background-speech");

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern nint GetForegroundWindow();

    async Task BackgroundSpeech(Func<Canvas, string, Task> press, Func<string, int, Task<byte[]>> capture)
    {
        var other = (nint)long.Parse(Environment.GetEnvironmentVariable("HQ_TEST_FOREGROUND")!);
        if (other == 0 || other == WinRT.Interop.WindowNative.GetWindowHandle(this))
            throw new Exception("Expected a separate foreground window");
        _prefs.Model = "small";
        _prefs.ApprovedModels.Add("small");
        _prefs.Source = 1;
        File.WriteAllText("ready.txt", "Ready for foreground window");
        for (int i = 0; i < 100 && GetForegroundWindow() != other; i++) await Task.Delay(100);
        void CheckFocus()
        {
            if (GetForegroundWindow() != other || !AppWindow.IsVisible)
                throw new Exception("HQ must be visible with the other window in front");
        }
        CheckFocus();
        await press(_panels[0], "Listen");
        var timer = System.Diagnostics.Stopwatch.StartNew();
        var words = new HashSet<string>();
        double maxOffset = 0;
        bool first = false, overflow = false;
        int samples = 0;
        string last = "";
        while (timer.Elapsed.TotalSeconds < 205)
        {
            await Task.Delay(150);
            CheckFocus();
            samples++;
            if (!Listening || _scroll == null || _speechText == null) throw new Exception("Speech process stopped");
            string text = _speechText.Text;
            if (last != text)
            {
                last = text;
                File.AppendAllText("transcript.txt", $"{timer.Elapsed.TotalSeconds:F1}s  {text}{Environment.NewLine}");
            }
            if (_speech.Buffer.Status != "Listening" || _speech.Buffer.Lines.Length == 0) continue;
            if (text != _speech.Buffer.Lines[^1]) throw new Exception("The live text fell behind recognition");
            words.Add(text);
            if (!first && text.Contains("weather", StringComparison.OrdinalIgnoreCase))
            {
                first = true;
                await capture("first-phrase", 0);
            }
            double top = _scroll.VerticalOffset;
            maxOffset = Math.Max(top, maxOffset);
            bool atEnd = _scroll.ScrollableHeight > 20 && Math.Abs(top - _scroll.ScrollableHeight) < 2;
            if (atEnd && !overflow) { overflow = true; await capture("first-scroll", 0); }
            if (!atEnd || !first || words.Count < 4 || !text.Contains("umbrella", StringComparison.OrdinalIgnoreCase)) continue;
            await capture("last-phrase", 250);
            CheckFocus();
            if (Math.Abs(_scroll.VerticalOffset - _scroll.ScrollableHeight) >= 2) continue;
            var final = _speechText;
            var history = _prior!;
            await press(_panels[0], "Stop");
            if (Listening || _speech.Buffer.Lines.Length != 0 || final.Text != "" || history.Text != "")
                throw new Exception("Stop did not clear background captions");
            File.WriteAllText("background.ok", $"Whisper Small heard weather through umbrella. {words.Count} text changes, " +
                $"{samples} foreground checks, max scroll {maxOffset:F1} px, newest words visible and stop cleared text.");
            return;
        }
        throw new Exception($"Background recognition timed out. Status {_speech.Buffer.Status}, {words.Count} updates, scroll {maxOffset}.");
    }

    // Only entered by the isolated Windows CI job with --smoke. No devices or accounts.
    async Task SmokeTest()
    {
        try
        {
            Task Press(Canvas parent, string name) =>
                InvokeButton(parent.Children.OfType<Button>().First(b => AutomationProperties.GetName(b) == name));
            async Task InvokeButton(Button button)
            {
                var peer = new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer(button);
                var invoke = (Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)peer.GetPattern(
                    Microsoft.UI.Xaml.Automation.Peers.PatternInterface.Invoke);
                invoke.Invoke();
                await Task.Delay(160);
            }

            void CheckHeaders()
            {
                for (int id = 1; id < Layout.Count; id++)
                {
                    if (!_boxes.ContainsKey(id)) continue;
                    if (_compact && id == 5) continue; // The meter strip has no title.
                    var children = _panels[id].Children;
                    if (children[0] is not FrameworkElement icon || children[1] is not Grid slot ||
                        slot.Children[0] is not TextBlock title || title.IsTextTrimmed ||
                        title.FontSize != 22 || title.FontWeight.Weight != 600 || title.CharacterSpacing != -25 ||
                        ((SolidColorBrush)title.Foreground).Color != Brush(Muted).Color ||
                        icon.Width != 22 || icon.Height != 22 || Canvas.GetLeft(icon) != 24 ||
                        Canvas.GetTop(icon) != 22 || Canvas.GetLeft(slot) != 54 ||
                        Canvas.GetTop(slot) != 13 || slot.Height != 40)
                        throw new Exception($"Inconsistent header on {Layout.Titles[id]} at width {_boxes[id].Width}");
                }
            }

            async Task<byte[]> Capture(string name, int delay = 720)
            {
                await Task.Delay(delay);
                var bmp = new RenderTargetBitmap();
                await bmp.RenderAsync(_stage, 1920, 720);
                var data = await bmp.GetPixelsAsync();
                using var reader = DataReader.FromBuffer(data);
                var bytes = new byte[data.Length]; reader.ReadBytes(bytes);
                if (bmp.PixelWidth < 800 || bytes.All(v => v == 0)) throw new InvalidDataException("Empty dashboard");
                using var stream = File.Create(name + ".png");
                using var ras = stream.AsRandomAccessStream();
                var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, ras);
                encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, (uint)bmp.PixelWidth, (uint)bmp.PixelHeight, 96, 96, bytes);
                await encoder.FlushAsync();
                return bytes;
            }
            if (VerifyBackgroundSpeech)
            {
                await BackgroundSpeech(Press, Capture);
                Close();
                return;
            }
            if (VerifyThemeRestart)
            {
                if (!Dark || _prefs.Theme != ThemeMode.Dark || _root.RequestedTheme != ElementTheme.Dark)
                    throw new Exception("Saved theme was not applied at startup");
                if (Layout.Order(Tiles)[0] != 4 || _boxes[4].X != 18 || _boxes[4].Y != 84)
                    throw new Exception("Saved order was not applied at startup");
                if (_prefs.MeterSeconds != 86400 || _prefs.MeterStyle != MeterStyle.Tide || !_prefs.Tiles[6].Enabled)
                    throw new Exception("GitHub, System style or history interval lost");
                if (_boxes.Values.Count(b => b.Y == 84) != 3 || _boxes.Count != 8)
                    throw new Exception("Saved three and five split was lost on restart");
                if (_prefs.Brightness != 48 || Math.Abs(_shadeLayer.Opacity - .52) > .005 || !_prefs.Animations)
                    throw new Exception("Brightness or motion preference lost on restart");
                File.WriteAllText("restart.ok", "Dark theme, brightness, motion and saved card order restored on startup.");
                Close();
                return;
            }
            await Capture("first-run");
            CheckHeaders();
            await Press(_panels[Layout.Azure], "Connect Azure");
            if (_page != AzurePage || _settings == null) throw new Exception("Azure Settings not reachable");
            await Capture("azure-connect");
            HideSettings();
            Tiles[Layout.Azure].Enabled = false; Relayout(false);
            _outputs = [new("speaker", "Speakers", true), new("head", "Headphones", false)];
            _charges = [new("mouse", "Mouse", 32), new("keyboard", "Keyboard", 75), new("head", "Headphones", 91)];
            var today = DateOnly.FromDateTime(DateTime.Now);
            var rng = new Random(33);
            _builds = new(new("desigrit", ["desigrit/HQ"], Enumerable.Range(0, 365).Select(i =>
                new Contribution(today.AddDays(i - 364), rng.Next(4) == 0 ? 0 : rng.Next(1, 22))).ToArray()),
                [new("desigrit/HQ",1,"Windows","main","in_progress",DateTimeOffset.Now),
                 new("desigrit/Sunno",2,"Release","main","success",DateTimeOffset.Now)], false);
            var utc = DateOnly.FromDateTime(DateTime.UtcNow);
            _allowance = new("desigrit", utc.AddDays(1 - utc.Day), 12, 5.4m);
            Canvas Meter() => _panels[Layout.GitHub].Children.OfType<Canvas>().Single(e => e.Tag as string == "Compute");
            void CheckCalendar()
            {
                var children = _panels[Layout.GitHub].Children;
                var blocks = children.OfType<Border>().Where(b => ToolTipService.GetToolTip(b) != null).ToArray();
                int expectedDays = 11 * 7 + (int)today.DayOfWeek + 1;
                if (blocks.Length != expectedDays || blocks.Select(b => Canvas.GetLeft(b)).Distinct().Count() != 12 ||
                    blocks.Any(b => b.Width != b.Height || b.Width <= 0))
                    throw new Exception("Expected 12 weeks of square GitHub cells through today");
                var total = _builds!.User.Calendar.TakeLast(expectedDays).Sum(d => d.Count);
                var labels = children.OfType<Grid>().SelectMany(g => g.Children.OfType<TextBlock>())
                    .Where(t => !t.IsTextTrimmed).Select(t => t.Text).ToArray();
                if (!labels.Contains("Last 12 weeks") || !labels.Contains($"{total:N0}"))
                    throw new Exception("GitHub summary must match the visible dates");
                var meter = Meter();
                if (meter.Children.Count != 3 || meter.Children[2] is not Ellipse ring ||
                    Math.Abs(Canvas.GetLeft(ring) + ring.Width / 2 - .55 * meter.Width) > .01 ||
                    Canvas.GetLeft(meter) < 138 || Canvas.GetLeft(meter) + meter.Width > _boxes[6].Width-90)
                    throw new Exception("GitHub allowance ring misaligned");
            }
            await Press(_panels[0], "Listen");
            if (!_modelRequest || Listening) throw new Exception("First Listen needs approval");
            await Press(_panels[0], "Cancel");
            _modelInfo = await Speech.Catalog(Lifetime);
            if (!_modelInfo.Select(m => m.Id).Order().SequenceEqual(SpeechModels.All.Select(m => m.Id).Order()) ||
                _modelInfo.Count(m => m.Recommended) != 1 || _modelInfo.Any(m => m.Device is not ("cpu" or "cuda")) ||
                _modelInfo.Single(m => m.Id == "stream-en").Device != "cpu") throw new Exception("Model catalog mismatch");
            _modelInfo = _modelInfo.Select(s => s with { Ready = false }).ToArray();
            if (_panels[0].Children.OfType<Button>().Count() != 4) throw new Exception("Dashboard controls");
            await Press(_bar, "Settings");
            await Press(_settings!, "Captions");
            if (_page != CaptionPage) throw new Exception("Model picker");
            await Press((Canvas)_options!.Children[5], "Whisper Small, 490 MB");
            if (_prefs.Model != "small") throw new Exception("Remember model selection");
            await Capture("captions");
            HideSettings();
            await Press(_panels[0], "Listen");
            if (!_modelRequest || Listening) throw new Exception("Model download not confirmed");
            await Capture("download");
            await Press(_panels[0], "Cancel");
            _prefs.ApprovedModels.Add("small");
            _prefs.Location = new("Seattle", 47, -122, "America/Los_Angeles");
            _prefs.Plug = "192.168.1.54";
            _forecast = new(62, 2, 65, 52, [new("1 PM", 2, 63, null, 5), new("2 PM", 2, 64, null, 10), new("3 PM", 3, 63, null, 20), new("4 PM", 61, 60, null, 55)],
                [new("Mon", 2, 65, 53, 10), new("Tue", 1, 67, 51, 0), new("Wed", 61, 58, 46, 90), new("Thu", 2, 63, 52, 20)]);
            _home = new([new("groups/1", "Office", true, 59, true, "FFBD61"), new("groups/2", "Lounge", true, 38, true, "AF96FF"), new("lights/3", "Desk lamp", false, 50, true)],
                [new("a", "Reading", "groups/1"), new("b", "Dusk", "groups/2")]);
            _prefs.Pins.AddRange(["groups/1", "groups/2"]);
            _activeScenes["groups/2"] = "Dusk";
            _track = new("Spotify", "Daylight", "Alma Vale", null, true, 123, 236, true, true, true, true);
            _trackUpdated = DateTimeOffset.UtcNow;
            var sampleTime = DateTimeOffset.UtcNow;
            for (int i = 0; i < 62; i++)
                _metrics.Add(new(39 + 12 * Math.Sin(i * .64), 42 + 15 * Math.Sin(i * .41), 7.5 + .65 * Math.Sin(i * .34),
                    28 + 19 * Math.Sin(i * .56), 10 + 4 * Math.Sin(i * .5), "demo")
                { At = sampleTime.AddSeconds(i - 61) });
            _metrics.Add(new(45, 39, 7.5, 23.6, 11, "demo") { At = sampleTime });
            int[] hour = [123,128,113,121,122,142,143,171,173,168,159,254,503,589,567,601,612,584,617,622,602,562,603,640,611,641,667,578,608,602,610,
                230,181,182,173,171,170,174,173,207,201,197,222,211,228,247,265,291,545,562,669,661,753,784,745,702,672,669,665,685,684];
            void SeedPower(double target)
            {
                var captureTime = DateTimeOffset.Now;
                _history = new History();
                for (int i = 0; i <= 1800; i++)
                {
                    int minute = i / 30;
                    double watts = hour[minute] + (hour[Math.Min(60, minute + 1)] - hour[minute]) * (i % 30) / 30d;
                    _history.Add(captureTime.AddSeconds(i * 2 - 3600), watts + (target - watts) * PowerTone.Smooth((i - 1680) / 120d));
                }
            }
            SeedPower(684);
            var daily = new decimal?[] { 4.99m, 5.42m, 8.12m, 5.80m, 4.55m, 6.04m, 3.73m, 4.36m, 6.30m, 5.04m,
                8.07m, 10.18m, 5.73m, 6.18m, 4.02m, 3.93m, 5.47m, 8.10m, 7.47m, 5.64m, 4.82m };
            Array.Resize(ref daily, 31);
            var studio = daily.Select((d,i) => decimal.Round((d ?? 0) * (.28m + .04m * (i % 5)), 2)).ToArray();
            var hosting = daily.Select((d,i) => decimal.Round((d ?? 0) * (.16m + .07m * (i % 3)), 2)).ToArray();
            var shared = daily.Select((d,i) => (d ?? 0) - studio[i] - hosting[i]).ToArray();
            var statement = new AzureStatement(new(2026, 12, 1), new(daily.Sum()!.Value, "USD"), daily, new(185.36m, "USD"), true)
            {
                Projects = [new("Studio", studio), new("Hosting", hosting), new("Shared", shared)]
            };
            void CheckAzure(string footer)
            {
                var panel = _panels[Layout.Azure];
                var labels = panel.Children.OfType<Grid>().SelectMany(g => g.Children.OfType<TextBlock>()).ToArray();
                if (!labels.Any(label => label.Text == footer) || labels.Any(label => label.IsTextTrimmed) ||
                    panel.Children.OfType<Border>().Count() != 32 ||
                    panel.Children.OfType<Border>().Count(b => b.Background is LinearGradientBrush brush &&
                        brush.GradientStops.Count == 6 && brush.GradientStops[0].Offset == 0 && brush.GradientStops[5].Offset == 1) != 21)
                    throw new Exception("Azure amounts or daily chart do not fit");
                CheckHeaders();
            }
            Tiles[Layout.Azure].Enabled = true; _statement = statement;
            Relayout(false); await Capture("azure-light");
            CheckAzure("November bill");
            var projectChart = _panels[Layout.Azure].Children.OfType<Button>().Single(b => AutomationProperties.GetName(b)=="Daily project costs");
            await InvokeButton(projectChart);
            var breakdown = (Flyout)projectChart.Flyout;
            var dailyRows = (StackPanel)((ScrollViewer)((StackPanel)breakdown.Content).Children[1]).Content;
            if (!breakdown.IsOpen || dailyRows.Children.Count != 4) throw new Exception("Missing project breakdown");
            var navigation = (Grid)((StackPanel)breakdown.Content).Children[0];
            await InvokeButton((Button)navigation.Children[0]);
            if (((TextBlock)((Grid)dailyRows.Children[0]).Children[0]).Text is not ("December 20" or "Dec 20"))
                throw new Exception("Previous Azure day");
            breakdown.Hide();
            await Task.Delay(250);
            Tiles[Layout.Azure].Enabled = false;
            Relayout(false); await Capture("dashboard");
            CheckHeaders();
            if (_brightnessButton?.Content is not AnimatedVisualPlayer sun || sun.Duration <= TimeSpan.Zero ||
                !_panels[5].Children.OfType<AnimatedVisualPlayer>().Any(a => a.Duration > TimeSpan.Zero))
                throw new Exception("Native Lottie assets did not load");
            if (_time == null || !(_time.Text.EndsWith(" AM") || _time.Text.EndsWith(" PM")) ||
                _time.TextAlignment != TextAlignment.Center || _date?.TextAlignment != TextAlignment.Center)
                throw new Exception("Clock and date");
            if (_numbers[2]?.Text != "7.5 G" || _plots[1] != null || _plots[0] == null || _plots[2] == null ||
                _numbers.Any(t => t == null || t.IsTextTrimmed)) throw new Exception("Shared timeline values");
            await Press(_panels[5], "Show 60 seconds of history");
            if (_prefs.MeterSeconds != 60) throw new Exception("Graph range");
            await Capture("minute");
            foreach (int range in new[] { 300, 3600, 86400, 30 })
            {
                await Press(_panels[5], $"Show {MeterRanges.Description(range)} of history");
                if (_prefs.MeterSeconds != range) throw new Exception($"History cycle failed at {range}");
            }
            if (_prefs.MeterSeconds != 30) throw new Exception("Graph range restore");
            await Press(_quickControls!, "Audio output");
            await Capture("audio-output");
            var choices = (StackPanel)_quickPanel!.Children.OfType<ScrollViewer>().Single().Content;
            await InvokeButton(choices.Children.OfType<Button>().Last());
            if (!_outputs[1].Active || _quickPanel != null) throw new Exception("Output switch");
            await Press(_quickControls!, "Peripheral batteries");
            await Capture("battery-levels");
            if (_quickPanel == null || _showAudio || !AutomationProperties.GetItemStatus(_chargeButton!).Contains("32%"))
                throw new Exception("Peripheral charge menu");
            await Press(_quickControls!, "Peripheral batteries");
            await Press(_panels[0], "Listen");
            if (!Listening || !_compact || _speech.Buffer.Lines.Length != 2) throw new Exception("Listen");
            await Capture("listening");
            CheckHeaders();
            var lightRows = _panels[1].Children.OfType<Border>().ToArray();
            if (lightRows.Length != 2 || lightRows.Any(b => b.Width != _boxes[1].Width - 36))
                throw new Exception("Home buttons should fill the narrow card");
            var first = (Canvas)lightRows[0].Child;
            if (first.Children.OfType<Border>().Any(b => b.Height == 3)) throw new Exception("Brightness grip was retained");
            await Press(first, "Toggle Office");
            if (_home.Lights[0].On) throw new Exception("Lamp stayed on");
            await Press(first, "Toggle Office");
            if (!_home.Lights[0].On || !_stage.Children.OfType<AnimatedVisualPlayer>().Any(a => a.Source is MotionArt.SwitchGlow))
                throw new Exception("Lamp animation and toggle");
            await Capture("lamp-motion", 0);
            await Press(_panels[0], "Stop");
            if (_speech.Buffer.Lines.Length > 0 || _compact) throw new Exception("Stop");
            Tiles[6].Enabled = false; Relayout(false);
            await Press(_bar, "Edit layout");
            var balanced = _boxes;
            Layout.Resize(Tiles, 1, true, 360); PreviewResize();
            if (_boxes[4].Height != 244 || new[] { 0, 2, 3, 5 }.Any(i => _boxes[i] != balanced[i]))
                throw new Exception("Height changed an adjacent column");
            Layout.Resize(Tiles, 3, true, 341); PreviewResize();
            Layout.Resize(Tiles, 2, true, 320); PreviewResize();
            if (_boxes.Values.Select(b => b.Height).Distinct().Count() != 6 ||
                _grips.Values.Any(g => g.Wide.Visibility != Visibility.Visible || g.Tall.Visibility != Visibility.Visible))
                throw new Exception("Independent tile handles");
            await Capture("edit");
            await Press(_bar, "Save layout");
            var varied = _boxes;
            await Capture("individual-heights");
            await Press(_bar, "Edit layout");
            await InvokeButton(_grips[2].CardButton);
            if (_picked != 2) throw new Exception("Tap selection");
            await InvokeButton(_grips[3].CardButton);
            if (Layout.Order(Tiles)[2] != 3 || Tiles[3].H != 341) throw new Exception("Tap swap with manual sizes");
            Layout.Resize(Tiles, 1, true, 244); PreviewResize();
            if (_bar.Children.OfType<Button>().Any(b => AutomationProperties.GetName(b) == "Cancel") ||
                CancelOnBackground(new Point(95, 180)) || CancelOnBackground(new Point(1620, 41)) ||
                !CancelOnBackground(new Point(300, 41))) throw new Exception("Tap outside to cancel");
            if (!_boxes.SequenceEqual(varied)) throw new Exception("Cancel changed the saved layout");
            await Press(_bar, "Edit layout");
            Layout.Resize(Tiles, 5, false, 750); PreviewResize();
            await Press(_bar, "Save layout");
            var staggered = _boxes;
            await Press(_bar, "Settings"); await Capture("settings");
            await Press((Canvas)_options!.Children[5], "System medium");
            if (Tiles[5].Manual) throw new Exception("Preset must clear manual size");
            await Press((Canvas)_options!.Children[5], "Restore System manual size");
            if (!_boxes.SequenceEqual(staggered)) throw new Exception("Undo lost manual dimensions");
            _prefs.Tiles[4].Enabled = false; Relayout(); HideSettings(); await Capture("five");
            _prefs.Tiles[4].Enabled = true; Relayout();
            if (_boxes[5].Width != 750 || !_boxes.SequenceEqual(staggered)) throw new Exception("Manual restore");
            await Press(_panels[4], "Show the next four days");
            if (!_days) throw new Exception("Forecast row");
            _palette = "groups/1"; LightsTile(); await Capture("palette");
            for (int i = 1; i < 4; i++) { Settings(i); await Task.Delay(100); }
            await Press(_settings!, "Display");
            var system = _root.ActualTheme;
            async Task Pick(ThemeMode choice, ElementTheme expected)
            {
                await Press((Canvas)_options!.Children[1], $"{choice} theme");
                if (_prefs.Theme != choice || _root.RequestedTheme != WindowTheme(choice) ||
                    _root.ActualTheme != expected || Dark != (expected == ElementTheme.Dark) ||
                    ((SolidColorBrush)_board.Background).Color != Brush(Bg).Color ||
                    !((Canvas)_options.Children[1]).Children.OfType<Button>().Any(b =>
                        AutomationProperties.GetName(b) == $"{choice} theme, selected"))
                    throw new Exception("Theme selection failed for " + choice);
            }
            await Pick(ThemeMode.Light, ElementTheme.Light);
            await Pick(ThemeMode.Dark, ElementTheme.Dark);
            await Pick(ThemeMode.System, system);
            await Pick(ThemeMode.Dark, ElementTheme.Dark);
            if (!_boxes.SequenceEqual(staggered)) throw new Exception("Theme changed tile sizes");
            HideSettings();
            _palette = null; _days = false; _prefs.Tiles[5].Preset(1); Relayout(false);
            await Capture("dark-individual-heights");
            foreach (var tile in _prefs.Tiles) tile.Preset(1);
            Tiles[6].Enabled = true;
            Relayout(false);
            var gold = await Capture("dark");
            CheckHeaders();
            CheckCalendar();
            if (Bg != "000000" || _boxes.Count != 7 || _panels[6].Children.OfType<Button>().Count() != 2)
                throw new Exception("Black dashboard or builds");
            var flow = _branchFlow ?? throw new Exception("Missing GitHub animation");
            var liveBuilds = _builds!;
            int frames = flow.Frames;
            ApplyBuilds(liveBuilds, null);
            var moved = await Capture("branch-motion", 570);
            if (_branchFlow != flow || frames == 0 || flow.Frames <= frames || _gitLayers.Children[0].IsHitTestVisible)
                throw new Exception("Branch animation did not advance continuously behind the controls");
            var box = _boxes[Layout.GitHub];
            int hot = 0, changed = 0;
            for (int y = 0; y < box.Height; y++)
            for (int x = 0; x < box.Width; x++)
            {
                if (x >= 3 && x < box.Width-3 && y >= 3 && y < box.Height-3) continue;
                int offset = ((y + box.Y) * 1920 + box.X + x) * 4;
                if (gold[offset+2] - gold[offset] > 36) hot++;
                if (Math.Abs(gold[offset+2] - moved[offset+2]) > 24) changed++;
            }
            if (hot < 80 || changed < 50) throw new Exception($"Missing moving gold border ({hot} gold, {changed} changed)");
            File.WriteAllText("branch.ok", $"Gold border pixels {hot}, changed pixels {changed}, frames advanced {flow.Frames - frames}.");
            var edge = _powerEdge ?? throw new Exception("No Shelly edge");
            var plugBox = _boxes[Layout.Shelly];
            int travel = 0;
            for (int x = 32; x < plugBox.Width - 32; ++x)
            {
                int offset = ((plugBox.Y + 1) * 1920 + plugBox.X + x) * 4;
                if (Math.Abs(gold[offset+2] - moved[offset+2]) > 12) travel++;
            }
            if (!edge.Moving || travel < 18 || _powerLayers.Children[0].IsHitTestVisible)
                throw new Exception($"Shelly moving edge or hit testing failed ({travel} changed)");
            async Task CheckPower(int watts, string color, double minGreen, double maxGreen)
            {
                var previous = edge.Tone;
                SeedPower(watts);
                UpdatePower();
                if (edge.Tone != previous || _watt?.Text != watts.ToString())
                    throw new Exception("A power update must change the number immediately and ease the edge from its last color");
                var pixels = await Capture("shelly-" + color, 820);
                if (_powerEdge != edge || edge.Tone != PowerTone.At(watts) || _watt?.Text != watts.ToString() ||
                    _powerLive?.Visibility != Visibility.Visible || ((SolidColorBrush)_powerLive.Fill).Color != Brush(Accent).Color)
                    throw new Exception($"Shelly reading, edge or Live dot at {watts} W");
                // Measure the hue of the composited upper edge relative to the charcoal card.
                double red = 0, green = 0;
                for (int x = 40; x < plugBox.Width - 40; x++)
                {
                    int offset = ((plugBox.Y + 1) * 1920 + plugBox.X + x) * 4;
                    green += pixels[offset+1] - 41;
                    red += pixels[offset+2] - 39;
                }
                if (red < 1000 || green/red < minGreen || green/red > maxGreen)
                    throw new Exception($"Expected {color} Shelly edge at {watts} W, red {red}, green {green}");
            }
            await CheckPower(500, "gold", .61, .99);
            await CheckPower(700, "orange", .30, .59);
            await CheckPower(900, "red", .04, .27);
            _inspecting = DateTimeOffset.Now.AddMinutes(-55);
            PowerNumber();
            if (_powerLive!.Visibility == Visibility.Visible || _watt!.Text == "900" || edge.Tone != PowerTone.At(900))
                throw new Exception("Inspecting history changed the live edge");
            _inspecting = null;
            SeedPower(400); UpdatePower();
            await Capture("shelly-idle", 810);
            if (_powerEdge != null || _powerLayers.Children.Count != 1 || edge.Moving)
                throw new Exception("Idle Shelly edge did not stop");
            void BuildStatus(string status) => ApplyBuilds(liveBuilds with
                { Runs = [liveBuilds.Runs[0] with { Status = status }, liveBuilds.Runs[1]] }, null);
            BuildStatus("success");
            await Capture("branch-passed", 300);
            if (_branchFlow?.Finishing != true) throw new Exception("No success transition");
            await Task.Delay(1450);
            if (_branchFlow != null || _gitLayers.Children.Count != 1) throw new Exception("Completed build kept animating");
            BuildStatus("queued");
            if (_branchFlow != null) throw new Exception("Queued run lit up before starting");
            BuildStatus("in_progress");
            await Task.Delay(430);
            BuildStatus("failure");
            await Capture("branch-failed", 320);
            if (_branchFlow?.Finishing != true) throw new Exception("No failure transition");
            Ui.Animations = _prefs.Animations = false;
            SeedPower(1000); UpdatePower();
            if (_powerEdge == null || _powerEdge.Moving || _powerEdge.Tone != PowerTone.At(900))
                throw new Exception("Static high power color");
            BuildStatus("in_progress");
            if (_branchFlow != null) throw new Exception("Branch flow ignored reduced motion");
            await Capture("branch-static", 200);
            if (_watt?.Text != "1000" || _powerInk?.Marker.Color != PowerTone.At(900).Edge)
                throw new Exception("Full red must not cap the reported watts");
            _history.Add(DateTimeOffset.Now, double.NaN);
            _powerMessage = "Offline"; UpdatePower();
            if (_powerEdge != null || _powerLive!.Visibility == Visibility.Visible)
                throw new Exception("Stale Shelly glow while offline");
            _powerMessage = ""; SeedPower(684);
            Ui.Animations = _prefs.Animations = true; GitHubTile();
            UpdatePower();
            await Task.Delay(360);
            ApplyBuilds(null, "Offline");
            if (_branchFlow != null) throw new Exception("Stale offline run still animating");
            ApplyBuilds(liveBuilds, null);
            await Press(_quickControls!, "Peripheral batteries"); await Capture("dark-batteries");
            CloseQuickPanel();
            await Press(_quickControls!, "Audio output"); await Capture("dark-audio");
            CloseQuickPanel();
            await Press(_panels[5], "Show 60 seconds of history");
            await Press(_panels[0], "Listen"); await Capture("seven-listening");
            CheckCalendar();
            if (_boxes[5].X + _boxes[5].Width >= Canvas.GetLeft(_quickControls!)) throw new Exception("Quick controls overlap");
            await Press(_panels[0], "Stop");
            Tiles[Layout.Azure].Enabled = true;
            Relayout(false); await Capture("azure-dark");
            CheckAzure("November bill");
            await Press(_bar, "Settings");
            await Press(_settings!, "System");
            if (_page != SystemPage) throw new Exception("Missing System settings");
            Task SystemChoice(int row, string name) => Press((Canvas)_options!.Children[row], name);
            foreach (var seconds in MeterRanges.Seconds)
            {
                await SystemChoice(7, MeterRanges.Label(seconds));
                if (_prefs.MeterSeconds != seconds) throw new Exception("System range");
            }
            await SystemChoice(7, "60 s");
            await SystemChoice(5, "Network");
            if (_prefs.Meters[2]) throw new Exception("Network toggle");
            await SystemChoice(5, "Network");
            await SystemChoice(0, "Show System, on");
            if (_boxes.ContainsKey(5)) throw new Exception("System still enabled");
            await SystemChoice(0, "Show System, off");
            foreach (var (name, style) in new[] { ("Split flap", MeterStyle.SplitFlap), ("Tuning scale", MeterStyle.TuningScale),
                         ("Ridgelines", MeterStyle.Ridgelines), ("Classic", MeterStyle.Classic), ("Tide", MeterStyle.Tide) })
            {
                await SystemChoice(2, name);
                if (_prefs.MeterStyle != style) throw new Exception("System style " + style);
            }
            await Capture("system-settings", 420);
            HideSettings();
            if (_systemPreviews.Count != 0) throw new Exception("System preview leaked");
            var normalSample = _metrics.Latest!;
            foreach (var style in Enum.GetValues<MeterStyle>().Skip(1))
            {
                _prefs.MeterStyle = style;
                MetersTile();
                await Capture("system-" + style, 350);
                if (_systemFace is not { Frames: > 0 }) throw new Exception("System view did not draw " + style);
                CheckHeaders();
                Sample(new(94, 98, 43.2, 1337, 300, "demo") { At = normalSample.At });
                if (style == MeterStyle.Tide)
                {
                    var high = await Capture("system-tide-high", 840);
                    var tideBox = _boxes[5];
                    // Check the rendered interior above the CPU label. A 94% fill
                    // must reach the upper 15%, even with the ripple and inset.
                    int x = tideBox.X + 24 + (tideBox.Width - 68) / 6;
                    int y = tideBox.Y + 66 + (int)((tideBox.Height - 75 - (tideBox.Height - 58) * .29) * .15);
                    int pixel = (y * 1920 + x) * 4;
                    if (high[pixel+1] - high[pixel+2] < 14)
                        throw new Exception("High CPU load did not reach the top of Tide");
                }
                if (style == MeterStyle.SplitFlap) await Capture("system-flipping", 110);
                _metrics.Add(normalSample);
            }
            _prefs.MeterStyle = MeterStyle.Classic; MetersTile();
            var originalEight = _prefs.Tiles;
            var originalHome = _home;
            _home = _home with { Lights = [.._home.Lights, new("lights/4", "Studio", true, 77, true)] };
            _prefs.Pins.AddRange(["lights/3", "lights/4"]);
            Relayout(false);
            if (_panels[1].Children.OfType<Border>().Count() != 4 || HomeLayout.Columns(_boxes[1].Width) < 2)
                throw new Exception("New pins did not make room in Home");
            await Capture("responsive-pins", 380);
            _prefs.Pins.RemoveRange(2, 2); _home = originalHome; Relayout(false);
            void MoveCard(int id, Point to)
            {
                var from = _boxes[id];
                _origin = new Point(from.X + from.Width / 2d, from.Y + from.Height / 2d);
                DragCard(id, to);
                DropCard(id, to);
            }
            await Press(_bar, "Edit layout");
            var originalGrid = _boxes;
            _origin = new Point(_boxes[3].X + 130, 220);
            var lowerLeft = new Point(98, 530);
            DragCard(3, lowerLeft);
            if (_boxes.Values.Count(b => b.Y == 84) != 3 || _boxes[3].Y == 84 ||
                _proposed == null || !_prefs.Tiles.SequenceEqual(originalEight)) throw new Exception("Live insertion preview");
            await Capture("drag-between-rows", 380);
            ResetPick();
            if (!_boxes.SequenceEqual(originalGrid)) throw new Exception("Canceled drag left cards displaced");
            MoveCard(3, lowerLeft);
            await Capture("rows-edit", 410);
            if (_boxes.Values.Count(b => b.Y == 84) != 3 || _boxes.Values.Count(b => b.Width == 364) != 5)
                throw new Exception("Wrong card count for 3 + 5");
            await Press(_bar, "Save layout");
            await Capture("rows-three-five");
            CheckAzure("Nov bill");
            var threeFive = _boxes;
            await Press(_bar, "Edit layout");
            MoveCard(3, new Point(1850, 220));
            MoveCard(4, new Point(1850, 220));
            if (_boxes.Values.Count(b => b.Y == 84) != 5 || !CancelOnBackground(new Point(10, 100)) ||
                !_boxes.SequenceEqual(threeFive)) throw new Exception("Cancel did not restore row choice");
            await Press(_panels[0], "Listen"); await Capture("azure-listening");
            CheckAzure("Nov bill");
            await Press(_panels[0], "Stop");
            if (!_boxes.SequenceEqual(threeFive)) throw new Exception("Listening changed the row split");
            _prefs.Tiles = originalEight; Relayout(false);
            Layout.Resize(Tiles, Layout.Azure, false, 345);
            Layout.Resize(Tiles, Layout.Azure, true, Layout.MinHeight);
            _statement = statement with { Current = new(124837.92m, "CAD"), Previous = new(158673.09m, "CAD"), Invoiced = false };
            Relayout(false); await Capture("azure-compact");
            CheckAzure("Nov cost");
            _prefs.AzureAccount = "test";
            var directory = new AzureDirectory(Guid.NewGuid(), "Default Directory");
            SetDirectories(new([new(Guid.NewGuid(), "Studio"), new(Guid.NewGuid(), "Visual Studio Enterprise", Directory: directory)],
                [], false));
            _prefs.AzureSubscription = _subscriptions[0].Id;
            await InvokeButton(_panels[Layout.Azure].Children.OfType<Button>().Single(b => AutomationProperties.GetName(b).EndsWith("Azure settings")));
            if (_page != AzurePage || _settings == null) throw new Exception("Open Azure from the bill");
            await Capture("azure-settings");
            await Press(_options!.Children.OfType<Canvas>().ElementAt(2), "Visual Studio Enterprise");
            if (_prefs.AzureTenant != directory.Id || _prefs.AzureSubscription != _subscriptions[1].Id)
                throw new Exception("Subscription didn’t retain its Azure directory");
            SetDirectories(new([], [directory], false));
            ShowAzure();
            await Capture("azure-directory");
            if (!_options!.Children.OfType<Canvas>().SelectMany(c => c.Children.OfType<Button>())
                .Any(b => AutomationProperties.GetName(b) == "Sign in to Default Directory"))
                throw new Exception("Missing Azure directory sign-in");
            await Press(_options!.Children.OfType<Canvas>().First(), "Disconnect");
            if (_statement != null || _prefs.AzureSubscription != Guid.Empty || _prefs.AzureAccount != "" || _prefs.AzureTenant != Guid.Empty)
                throw new Exception("Azure disconnect kept billing information");
            HideSettings();
            Tiles[Layout.Azure].Preset(1);
            Tiles[Layout.Azure].Enabled = false;
            Layout.Resize(Tiles, 6, false, 345);
            Layout.Resize(Tiles, 6, true, Layout.MinHeight);
            Relayout(false); await Capture("compact-github");
            CheckCalendar();
            _allowance = _allowance with { Measured = 0 }; GitHubTile();
            await Capture("github-full", 520);
            if (Math.Abs(Canvas.GetLeft(Meter().Children[2]) + 5.5 - Meter().Width) > .1) throw new Exception("Full allowance");
            _allowance = _allowance with { Measured = 10.8m }; GitHubTile();
            await Capture("github-low", 520);
            var tip = (Ellipse)Meter().Children[2];
            if (((SolidColorBrush)tip.Stroke).Color.R < 210) throw new Exception("Low allowance should be warm");
            _allowance = _allowance with { Measured = 12 }; GitHubTile();
            await Capture("github-empty", 520);
            if (((Ellipse)Meter().Children[2]).Opacity > .01) throw new Exception("Empty allowance dot");
            _allowance = _allowance with { Measured = 5.4m }; GitHubTile();
            if (_panels[6].Children.OfType<Button>().Count() != 1 || _boxes[6].Height != Layout.MinHeight)
                throw new Exception("Compact GitHub layout");
            Tiles[6].Preset(1);
            Tiles[6].Enabled = false;
            // Exercise the former size breakpoint and the minimum width side by side.
            Layout.Resize(Tiles, 1, false, 447);
            Layout.Resize(Tiles, 2, false, 448);
            Layout.Resize(Tiles, 5, false, 345);
            Relayout(false);
            await Capture("mixed-headers");
            if (_branchFlow != null) throw new Exception("Hidden GitHub card still animating");
            CheckHeaders();
            if (_plots[2]!.Width < 300) throw new Exception("Narrow network graph should use the whole row");
            if (_numbers.Any(t => t == null || t.IsTextTrimmed)) throw new Exception("Clipped narrow readings");
            var enabledMeters = _prefs.Meters;
            for (int mask = 1; mask < 8; mask++)
            {
                _prefs.Meters = [(mask & 1) != 0, (mask & 2) != 0, (mask & 4) != 0];
                MetersTile();
                if ((_plots[0] != null) != ((mask & 3) != 0) || (_plots[2] != null) != _prefs.Meters[2] ||
                    _plots.OfType<Canvas>().Any(p => p.Height <= 0 || p.Width <= 0))
                    throw new Exception("Meter visibility and layout");
            }
            _prefs.Meters = enabledMeters;
            foreach (var style in Enum.GetValues<MeterStyle>().Skip(1))
            {
                _prefs.MeterStyle = style;
                MetersTile();
                await Capture("system-narrow-" + style, 230);
                CheckHeaders();
            }
            _prefs.MeterStyle = MeterStyle.Classic;
            foreach (var tile in Tiles) tile.Preset(1);
            Relayout(false);
            await Press(_bar, "Dim HQ");
            _brightnessSlider!.Value = 48;
            if (!_dimming || _prefs.Brightness != 48 || Math.Abs(_shadeLayer.Opacity - .52) > .005 ||
                _shadeLayer.IsHitTestVisible) throw new Exception("HQ dimmer");
            await Capture("dimmed");
            _brightnessSlider.Value = 100;
            await Press(_bar, "Dim HQ");
            if (_dimming || _shadeLayer.Opacity != 0) throw new Exception("Dimmer restore");
            Layout.Resize(Tiles, 4, false, 345); Layout.Resize(Tiles, 4, true, Layout.MinHeight);
            _days = true; Relayout(false);
            if (_boxes[4].Width != 345 || _boxes[4].Height != 244) throw new Exception("Compact forecast");
            var compactPixels = await Capture("compact-days");
            CheckHeaders();
            var strip = (Canvas)_panels[4].Children.OfType<Button>().Single().Content;
            var values = strip.Children.OfType<Grid>().SelectMany(g => g.Children.OfType<TextBlock>())
                .Where(t => t.Text.Contains('°')).ToArray();
            if (values.Length != 4) throw new Exception("Compact forecast columns");
            for (int i = 0; i < values.Length; i++)
            {
                var text = values[i];
                // TextBlock.ActualWidth is the ink width even when alignment
                // draws the glyphs in the center of a wider column. Measure
                // the displayed numbers in the captured BGRA pixels instead.
                var slot = (Grid)text.Parent;
                var origin = slot.TransformToVisual(_stage).TransformPoint(new(0, 0));
                double axis = strip.TransformToVisual(_stage).TransformPoint(new((i + .5) * strip.Width / 4, 0)).X;
                int min = 1920, max = -1;
                for (int y = (int)Math.Ceiling(origin.Y + 2); y < origin.Y + slot.Height - 1; y++)
                for (int x = (int)Math.Ceiling(origin.X); x < origin.X + slot.Width; x++)
                {
                    int pixel = 4 * (1920 * y + x);
                    if (compactPixels[pixel] < 195 || compactPixels[pixel + 1] < 195 || compactPixels[pixel + 2] < 195) continue;
                    min = Math.Min(min, x);
                    max = Math.Max(max, x);
                }
                if (text.IsTextTrimmed || max <= min || Math.Abs((min + max + 1) / 2d - axis) > 2)
                    throw new Exception($"Day {i} temperature spans {min} to {max}, expected center {axis}");
            }
            await Press(_panels[4], "Show the next four hours");
            if (_days) throw new Exception("Return to hourly forecast");
            Tiles[4].Preset(1); Relayout(false);
            await Press(_bar, "Edit layout");
            var home = _boxes[4];
            if (_powerEdge != null) throw new Exception("Shelly animation remained active in layout editor");
            // Verify the actual WinUI content surface and both resize handles cover their intended targets.
            _board.UpdateLayout();
            foreach (var (id, editor) in _grips)
            {
                var surface = (Grid)editor.CardButton.Content;
                if (surface.ActualWidth < _boxes[id].Width - 12 || surface.ActualHeight < _boxes[id].Height - 12 ||
                    editor.Wide.ActualWidth < 54 || editor.Tall.ActualHeight < 54)
                    throw new Exception("Incomplete touch targets on " + Layout.Titles[id]);
            }
            _origin = new Point(home.X + 250, home.Y + 150);
            DropCard(4, new Point(640, 55));
            if (_picked >= 0 || _floating != null || !_boxes.SequenceEqual(balanced)) throw new Exception("Drop outside cards");
            var dest = new Point(_boxes[0].X + 95, _boxes[0].Y + 132);
            DragCard(4, dest);
            if (_picked != 4 || _boxes[4].X != 18 || _floating == null) throw new Exception("Drag preview");
            await Capture("edit-dark");
            DropCard(4, dest);
            if (_picked >= 0 || _proposed != null || _floating != null || _boxes[4].Y != 84) throw new Exception("Insert at start");
            // Let the next card flow down and verify the original six-card proportions.
            MoveCard(0, new Point(950, 570));
            if (_boxes[4] != balanced[0]) throw new Exception("Reflow after a second move");
            await Press(_bar, "Save layout");
            await Capture("reordered");
            await Press(_bar, "Settings");
            await Press(_settings!, "Devices");
            var field = _options!.Children.OfType<Canvas>().SelectMany(r => r.Children.OfType<TextBox>())
                .Single(t => AutomationProperties.GetName(t) == "Port");
            field.Text = "65536";
            await Press(_settings!, "Done");
            if (_page != 3 || _settings == null) throw new Exception("Unsaved device settings");
            await Press(_settings, "Discard");
            if (_settings != null || _prefs.VlcPort != 8080) throw new Exception("Discard device edits");
            await Press(_bar, "Settings");
            await Press(_settings!, "Display");
            await Capture("theme-dark");
            await Press((Canvas)_options!.Children[2], "Animations, on");
            if (Motion || Ui.Animations) throw new Exception("Turn off animations");
            _prefs.MeterStyle = MeterStyle.Tide;
            MetersTile();
            Sample(normalSample with { Cpu = 96 });
            if (_systemFace is not { Moving: false }) throw new Exception("Unexpected motion in Tide");
            Sample(normalSample);
            await Press((Canvas)_options!.Children[2], "Animations, off");
            if (!Motion || !Ui.Animations) throw new Exception("Turn on animations");
            await Pick(ThemeMode.Light, ElementTheme.Light);
            await Capture("theme-light");
            await Pick(ThemeMode.Dark, ElementTheme.Dark);
            _prefs.MeterStyle = MeterStyle.Classic;
            MetersTile();
            _prefs.Save();
            HideSettings();
            await Press(_panels[0], "Listen");
            await Capture("dark-listening");
            CheckHeaders();
            var fullStrip = _boxes[5];
            await Press(_bar, "Dim HQ");
            if (_boxes[5].X + _boxes[5].Width >= Canvas.GetLeft(_brightnessButton!) ||
                _plots.Any(plot => plot == null || plot.Width < 125)) throw new Exception("Meters overlap dimmer");
            await Capture("live-dimmer");
            foreach (var style in Enum.GetValues<MeterStyle>().Skip(1))
            {
                _prefs.MeterStyle = style;
                MetersTile();
                await Capture("system-strip-" + style, 300);
                if (_systemFace is not { Frames: > 0 }) throw new Exception("Compact System did not draw " + style);
            }
            _prefs.MeterStyle = MeterStyle.Classic; MetersTile();
            _brightnessSlider!.Value = 10;
            if (Math.Abs(_shadeLayer.Opacity - .90) > .005) throw new Exception("Minimum HQ brightness");
            _brightnessSlider.Value = 100;
            await Press(_bar, "Dim HQ");
            if (_boxes[5] != fullStrip) throw new Exception("Meter strip did not expand");
            _speech.Buffer.Apply(_speech.Buffer.Session, "status", 0, "Audio unavailable. Check the source.");
            SpeechChanged();
            if (_captionStatus?.Text == "Listening" || _speechText?.Text != "Perfect. Where should I meet you?")
                throw new Exception("Audio failure obscures the latest words");
            CardNotice(1, "Check the Hue Bridge and retry.");
            LightsTile();
            if (_cardNotices[1].Parent != _board || Canvas.GetLeft(_cardNotices[1]) < _boxes[0].X + _boxes[0].Width)
                throw new Exception("Device feedback moved over the transcript or vanished during a refresh");
            await Capture("audio-recovery");
            Notice("Check Windows audio devices and permissions.");
            if (Canvas.GetTop(_toast) + _toast.Height >= _boxes[0].Y) throw new Exception("Notice overlaps the transcript");
            _toast.Show(false);
            _speech.Buffer.Apply(_speech.Buffer.Session, "status", 0, "Listening"); SpeechChanged();
            await Press(_bar, "Settings"); await Capture("live-settings");
            await Press((Canvas)_shade!, "Stop captions");
            if (Listening || _speech.Buffer.Lines.Length > 0 || _boxes[4] != balanced[0]) throw new Exception("Stop from preview");
            HideSettings();
            _prefs.Pins.RemoveRange(1, _prefs.Pins.Count - 1); LightsTile();
            var lamp = _panels[1].Children.OfType<Border>().Single();
            if (lamp.Width > 286 || lamp.Height > 109) throw new Exception("Single favorite grew beyond its maximum size");
            await Capture("one-light");
            Tiles[6].Enabled = Tiles[Layout.Azure].Enabled = true; Relayout(false);
            await Press(_bar, "Edit layout");
            if (_boxes.Values.Count(b => b.Y == 84) == 4)
                MoveCard(_boxes.Where(p => p.Value.Y == 84).MaxBy(p => p.Value.X).Key, new Point(90, 510));
            if (_boxes.Values.Count(b => b.Y == 84) != 3) throw new Exception("Unable to restore three top cards");
            await Press(_bar, "Save layout");
            _prefs.MeterSeconds = 86400;
            _prefs.MeterStyle = MeterStyle.Tide;
            MetersTile();
            await Press(_bar, "Dim HQ");
            _brightnessSlider!.Value = 48;
            await Press(_bar, "Dim HQ");
            _prefs.Save();
            for (int i = 0; i < 4; i++)
            {
                Sample(new(31, 56, 40, 19, 5, "demo"));
                await Task.Delay(250);
            }
            await _media.Read(Lifetime);
            var trayAvailable = _tray.Registered;
            if (trayAvailable)
            {
                if (AppWindow.IsShownInSwitchers) throw new Exception("Taskbar icon visible");
                int registrations = _tray.Registrations;
                _tray.TestRestart();
                await Task.Delay(450);
                if (!_tray.Registered || _tray.Registrations <= registrations || AppWindow.IsShownInSwitchers)
                    throw new Exception("Tray recovery");
            }
            AppWindow.Hide();
            _tray.TestMenu(0);
            await Task.Delay(300);
            if (!AppWindow.IsVisible) throw new Exception("Show HQ");
            _tray.TestMenu(1);
            await Task.Delay(350);
            if (_settings == null) throw new Exception("Tray settings");
            Closed += (_, _) =>
            {
                if (!_tray.Registered) File.WriteAllText("smoke.ok", "Dimmer, clock, Lottie, headers, Home, timeline, audio, batteries, GitHub, Shelly, Azure, reorder, resize, Settings, themes, tray menu and exit passed. Explorer recovery: " + trayAvailable);
            };
            _tray.TestMenu(3);
        }
        catch (Exception ex) { File.WriteAllText("crash.txt", ex.ToString()); Environment.Exit(1); }
    }
}
