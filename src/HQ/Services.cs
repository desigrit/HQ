namespace HQ;

internal sealed partial class MainWindow
{
    readonly Media _media = new();
    readonly SemaphoreSlim _mediaSignal = new(0, 1), _lightSignal = new(0, 1), _powerSignal = new(0, 1), _weatherSignal = new(0, 1);
    Hue? _hue;
    Shelly? _shelly;
    CancellationTokenSource? _bridgeLife;
    static void Wake(SemaphoreSlim gate)
    {
        try { gate.Release(); } catch (SemaphoreFullException) { }
    }
    void WakeMedia() => Wake(_mediaSignal);
    void StartServices()
    {
        _media.Invalidated += WakeMedia;
        _media.ConfigureVlc(_prefs.VlcPort, Preferences.Reveal(_prefs.VlcPassword));
        ConnectHue(); ConnectShelly();
        _ = Task.Run(MonitorLoop);
        _ = Repeat(AudioRead, _audioSignal, 5000);
        _ = Repeat(ChargeRead, _batterySignal, 60000);
        _ = Repeat(AzureRead, _azureSignal, AzureInterval);
        _ = Repeat(ReadGitHubAllowance, _allowanceSignal, AllowanceInterval);
        _ = Repeat(GitHubRead, _gitSignal, () =>
            _githubError != null ? 60000 : _builds?.Runs.Any(r => r.Active) == true ? 15000 : 30000);
        _ = Repeat(MediaUpdate, _mediaSignal, 1600);
        _ = Repeat(WeatherUpdate, _weatherSignal, 600000);
        _ = Repeat(PowerUpdate, _powerSignal, 2000);
        _ = Repeat(HueUpdate, _lightSignal, 8000);
    }
    void StopServices()
    {
        _bridgeLife?.Cancel(); _hue?.Dispose(); _shelly?.Dispose(); _media.Invalidated -= WakeMedia; _media.Dispose();
    }
    Task Repeat(Func<Task> read, SemaphoreSlim signal, int period) => Repeat(read, signal, () => period);
    async Task Repeat(Func<Task> read, SemaphoreSlim signal, Func<int> period)
    {
        while (!_closed)
        {
            try
            {
                await read();
                await signal.WaitAsync(period(), Lifetime);
                await Task.Delay(80, Lifetime);
            }
            catch (OperationCanceledException) when (_closed) { return; }
            catch (Exception e) { System.Diagnostics.Debug.WriteLine(e.GetType()); await Task.Delay(2500); }
        }
    }
    async Task MonitorLoop()
    {
        using var sampler = new Sampler();
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            do
            {
                try { var m = sampler.Read(); Post(() => Sample(m)); }
                catch (Exception e) { System.Diagnostics.Debug.WriteLine(e.GetType()); }
            } while (await timer.WaitForNextTickAsync(Lifetime));
        }
        catch (OperationCanceledException) { }
    }
    async Task MediaUpdate()
    {
        if (!_prefs.Tiles[2].Enabled || _seeking) return;
        Track? next;
        try { next = await _media.Read(Lifetime); }
        catch { next = null; }
        if (_closed || _seeking) return;
        bool redraw = (_track is null ? null : _track with { Position = 0 }) != (next is null ? null : next with { Position = 0 });
        _track = next; _trackUpdated = DateTimeOffset.UtcNow;
        if (redraw) MediaTile(); else MediaPosition();
    }
    async Task WeatherUpdate()
    {
        if (_prefs.Location is not { } place || !_prefs.Tiles[4].Enabled) return;
        bool unit = _prefs.Fahrenheit;
        try
        {
            var forecast = await Forecast.Read(place, unit, Lifetime);
            if (_closed || _prefs.Location != place || _prefs.Fahrenheit != unit) return;
            _forecast = forecast; _weatherStale = false;
        }
        catch
        {
            if (_closed || _prefs.Location != place || _prefs.Fahrenheit != unit) return;
            _weatherStatus = "Weather offline"; _weatherStale = true;
            _ = RetryWeather();
        }
        WeatherTile();
    }
    async Task RetryWeather()
    {
        try { await Task.Delay(60000, Lifetime); if (_weatherStale) Wake(_weatherSignal); }
        catch (OperationCanceledException) { }
    }
    void RefreshWeather()
    {
        _forecast = null; _weatherStale = false; _weatherStatus = "Refreshing forecast"; WeatherTile(); Wake(_weatherSignal); Save();
    }
    void ConnectShelly()
    {
        _shelly?.Dispose(); _shelly = null;
        if (_prefs.Plug.Length == 0) return;
        try { _shelly = new Shelly(_prefs.Plug, _prefs.PlugUser, Preferences.Reveal(_prefs.PlugPassword)); }
        catch { _powerMessage = "Check the address in Settings"; }
        Wake(_powerSignal);
    }
    async Task PowerUpdate()
    {
        if (_shelly is not { } plug) return;
        double watts;
        try { watts = await plug.Watts(Lifetime); } catch { watts = double.NaN; }
        if (plug != _shelly || _closed) return;
        var now = DateTimeOffset.Now;
        if (double.IsFinite(watts)) { _lastGood = now; _powerMessage = ""; }
        else _powerMessage = _lastGood == default ? "Offline · Check Shelly settings" : "Offline · Last reading at " + _lastGood.ToString("t");
        _history.Add(now, watts); UpdatePower();
    }
    void ConnectHue()
    {
        _bridgeLife?.Cancel(); _bridgeLife?.Dispose();
        _hue?.Dispose(); _hue = null; _home = new([], []); _writes.Clear(); _optimistic.Clear();
        string key = Preferences.Reveal(_prefs.HueKey);
        if (key.Length == 0) return;
        try { _hue = new Hue(_prefs.Bridge, key, _prefs.Certificate); }
        catch { _hueOffline = true; return; }
        _bridgeLife = CancellationTokenSource.CreateLinkedTokenSource(Lifetime);
        Wake(_lightSignal); _ = Events(_hue, _bridgeLife.Token);
    }
    async Task Events(Hue bridge, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try { await bridge.Watch(() => Wake(_lightSignal), token); }
            catch { if (token.IsCancellationRequested) return; }
            try { await Task.Delay(15000, token); } catch (OperationCanceledException) { return; }
        }
    }
    async Task HueUpdate()
    {
        if (_hue is not { } bridge) return;
        try
        {
            var next = await bridge.Read(Lifetime);
            if (bridge != _hue || _closed) return;
            for (int i = 0; i < next.Lights.Length; i++)
            {
                var key = next.Lights[i].Key;
                if ((_optimistic.GetValueOrDefault(key) > DateTimeOffset.UtcNow || _sliding == key || _writes.ContainsKey(key))
                    && _home.Lights.FirstOrDefault(l => l.Key == key) is { } local) next.Lights[i] = local;
            }
            bool listChange = !_home.Lights.Select(l => (l.Key, l.Name)).SequenceEqual(next.Lights.Select(l => (l.Key, l.Name)));
            bool redraw = _hueOffline || !_home.Lights.SequenceEqual(next.Lights) || !_home.Scenes.SequenceEqual(next.Scenes);
            _home = next; _hueOffline = false;
            if (redraw) LightsTile();
            if (listChange && _settings != null && _page == 1) Settings(1);
        }
        catch
        {
            if (_closed || bridge != _hue) return;
            _hueOffline = true; LightsTile();
        }
    }
}
