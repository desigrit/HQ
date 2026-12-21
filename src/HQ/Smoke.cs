using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace HQ;

internal sealed partial class MainWindow
{
    // Only entered by the isolated Windows CI job with --smoke. No devices or accounts.
    async Task SmokeTest()
    {
        try
        {
            async Task Press(Canvas parent, string name)
            {
                var button = parent.Children.OfType<Button>().First(b => AutomationProperties.GetName(b) == name);
                var peer = new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer(button);
                var invoke = (Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)peer.GetPattern(
                    Microsoft.UI.Xaml.Automation.Peers.PatternInterface.Invoke);
                invoke.Invoke();
                await Task.Delay(160);
            }

            async Task Capture(string name)
            {
                await Task.Delay(720);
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
            }
            await Capture("first-run");
            await Press(_panels[0], "Listen");
            if (!_modelRequest || Listening) throw new Exception("First Listen needs approval");
            await Press(_panels[0], "Cancel");
            _modelInfo = await Speech.Catalog(Lifetime);
            if (!_modelInfo.Select(m => m.Id).Order().SequenceEqual(SpeechModels.All.Select(m => m.Id).Order()) ||
                _modelInfo.Count(m => m.Recommended) != 1) throw new Exception("Model catalog mismatch");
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
            _forecast = new(62, 2, 66, 54, [new("3 PM", 2, 63, null, 10), new("4 PM", 3, 61, null, 20), new("5 PM", 61, 59, null, 55), new("6 PM", 63, 56, null, 80)],
                [new("Mon", 2, 65, 53, 10), new("Tue", 1, 67, 51, 0), new("Wed", 61, 58, 46, 90), new("Thu", 2, 63, 52, 20)]);
            _home = new([new("groups/1", "Office", true, 72, true), new("groups/2", "Lounge", true, 46, true), new("lights/3", "Desk lamp", false, 50, true)], [new("a", "Reading", "groups/1")]);
            _prefs.Pins.AddRange(_home.Lights.Select(l => l.Key));
            _track = new("Spotify", "Daylight", "Aster Lane", null, true, 43, 188, true, true, true, true); _trackUpdated = DateTimeOffset.UtcNow;
            for (int i = 0; i < 32; i++) _metrics.Add(new(38 + 14 * Math.Sin(i * .62), 62 + 20 * Math.Sin(i * .37), 45 + i * .36, 22 + 14 * Math.Sin(i * .83), 5 + 3 * Math.Sin(i * .28), "demo"));
            for (int i = 0; i < 1800; i++) _history.Add(DateTimeOffset.Now.AddSeconds(2 * i - 3598), 265 + 45 * Math.Cos(.022 * i) + 32 * Math.Sin(.03 * i) + 24 * Math.Sin(.7 * i));
            Relayout(false); await Capture("dashboard");
            await Press(_panels[0], "Listen");
            if (!Listening || !_compact || _speech.Buffer.Lines.Length != 2) throw new Exception("Listen");
            await Capture("listening");
            await Press(_panels[0], "Stop");
            if (_speech.Buffer.Lines.Length > 0 || _compact) throw new Exception("Stop");
            await Press(_bar, "Edit tile sizes");
            Layout.Resize(Tiles, 5, false, 750); PreviewResize(); await Capture("edit");
            await Press(_bar, "Save tile sizes");
            await Press(_bar, "Settings"); await Capture("settings");
            _prefs.Tiles[4].Enabled = false; Relayout(); HideSettings(); await Capture("five");
            _prefs.Tiles[4].Enabled = true; Relayout();
            if (_boxes[5].Width != 750) throw new Exception("Manual restore");
            await Press(_panels[4], "Show the next four days");
            if (!_days) throw new Exception("Forecast row");
            _palette = "groups/1"; LightsTile(); await Capture("palette");
            for (int i = 1; i < 5; i++) { Settings(i); await Task.Delay(100); }
            HideSettings();
            _root.RequestedTheme = ElementTheme.Dark;
            await Task.Delay(160);
            if (!Dark) throw new Exception("System theme change");
            _palette = null; _days = false; _prefs.Tiles[5].Preset(1); Relayout(false);
            await Capture("dark");
            await Press(_panels[0], "Listen");
            await Capture("dark-listening");
            await Press(_panels[0], "Stop");
            _prefs.Pins.RemoveRange(1, 2); LightsTile();
            await Capture("one-light");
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
                if (!_tray.Registered) File.WriteAllText("smoke.ok", "Windows, tray menu and exit passed. Explorer registration and recovery: " + trayAvailable);
            };
            _tray.TestMenu(3);
        }
        catch (Exception ex) { File.WriteAllText("crash.txt", ex.ToString()); Environment.Exit(1); }
    }
}
