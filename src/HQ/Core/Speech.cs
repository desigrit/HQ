using System.Diagnostics;
using System.Text.Json;

namespace HQ;

public sealed class CaptionBuffer
{
    public int Session { get; private set; }
    public bool Live { get; private set; }
    public DateTimeOffset? Expiry { get; private set; }
    public string Status { get; private set; } = "";
    public string? Device { get; private set; }
    readonly SortedDictionary<int, string> _lines = [];
    readonly HashSet<int> _final = [];
    public string[] Lines => _lines.Values.Where(line => line.Length != 0).ToArray();
    public int Start()
    {
        // A source change restarts the engine's line IDs while the same conversation continues.
        var recent = Live ? Lines.TakeLast(4).ToArray() : [];
        _lines.Clear(); _final.Clear();
        for (int i = 0; i < recent.Length; i++) _lines[i - recent.Length] = recent[i];
        Live = true; Expiry = null; Device = null; Status = "Preparing captions";
        return ++Session;
    }
    public void Stop(DateTimeOffset now)
    {
        if (!Live) return;
        Live = false; Session++; _lines.Clear(); _final.Clear(); Status = ""; Device = null; Expiry = now.AddMinutes(5);
    }
    public bool Apply(int session, string kind, int id, string text)
    {
        if (!Live || session != Session) return false;
        if (kind == "status") { Status = text; return true; }
        if (kind == "device" && text is "cpu" or "cuda") { Device = text; return true; }
        if (_final.Contains(id)) return false;
        if (kind == "discard") _lines.Remove(id);
        else if (kind is "partial" or "final")
        {
            _lines[id] = text.Trim();
            if (kind == "final") _final.Add(id);
        }
        else return false;
        while (_lines.Count > 12) { int key = _lines.First().Key; _lines.Remove(key); _final.Remove(key); }
        return true;
    }
}

public sealed class Speech : IDisposable
{
    public CaptionBuffer Buffer { get; } = new();
    public event Action? Changed;
    public event Action<string>? Failed;
    static readonly string[] Inputs = ["microphone", "loopback", "combined"];
    readonly Action<Action> _post;
    Process? _engine;
    CancellationTokenSource? _idle;
    public Speech(Action<Action> post) => _post = post;

    public string CurrentModel { get; private set; } = "base";
    string? _engineModel;

    public void Start(int input, string model = "base")
    {
        _idle?.Cancel();
        CurrentModel = SpeechModels.Find(model).Id;
        int id = Buffer.Start();
        Changed?.Invoke();
        _post(() => BeginCapture(id, input));
    }

    static ProcessStartInfo Adapter()
    {
        string root = Path.Combine(AppContext.BaseDirectory, "backend");
        var info = new ProcessStartInfo(Path.Combine(root, "python", "python.exe"))
        {
            WorkingDirectory = root,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        info.ArgumentList.Add("-u"); info.ArgumentList.Add(Path.Combine(root, "hq_speech.py"));
        info.Environment["Sunno_DATA_DIR"] = Path.Combine(Preferences.Folder, "Speech");
        info.Environment["PYTHONNOUSERSITE"] = "1";
        info.Environment["PYTHONPATH"] = root;
        info.Environment["PYTHONUTF8"] = "1";
        info.Environment["HF_HUB_DISABLE_TELEMETRY"] = "1";
        info.Environment["HF_HUB_DISABLE_XET"] = "1";
        return info;
    }

    public static async Task<ModelStatus[]> Catalog(CancellationToken token)
    {
        var info = Adapter();
        info.ArgumentList.Add("--catalog");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(40));
        using var worker = Process.Start(info)!;
        try
        {
            worker.BeginErrorReadLine();
            var data = await worker.StandardOutput.ReadToEndAsync(timeout.Token).ConfigureAwait(false);
            await worker.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            return JsonSerializer.Deserialize<ModelStatus[]>(data, new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? [];
        }
        finally
        {
            if (!worker.HasExited) worker.Kill(true);
        }
    }

    void BeginCapture(int id, int input)
    {
        if (Buffer.Session != id || !Buffer.Live) return;
        try
        {
            if (_engineModel != CurrentModel || _engine is not { HasExited: false })
            {
                Close();
                _engine = Process.Start(Adapter())!;
                _engineModel = CurrentModel;
                _engine.BeginErrorReadLine();
                _ = ReadAsync(_engine);
            }
            _engine.StandardInput.WriteLine(JsonSerializer.Serialize(new { session = id, source = Inputs[input], model = CurrentModel }));
        }
        catch (Exception e) { Fail(e is System.ComponentModel.Win32Exception ? "Speech runtime missing. Extract the complete release." : "Couldn’t start captions. Tap Listen to retry."); }
    }

    async Task ReadAsync(Process process)
    {
        try
        {
            while (await process.StandardOutput.ReadLineAsync().ConfigureAwait(false) is string line)
            {
                using var json = JsonDocument.Parse(line);
                var m = json.RootElement;
                int id = m.GetProperty("session").GetInt32(), key = m.GetProperty("key").GetInt32();
                string kind = m.GetProperty("kind").GetString()!, text = m.GetProperty("text").GetString()!;
                _post(() => { if (_engine == process && Buffer.Apply(id, kind, key, text)) Changed?.Invoke(); });
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or JsonException or InvalidOperationException) { }
        _post(() => { if (_engine == process && Buffer.Live) Fail("Check your audio devices and speech model download, then retry."); });
    }
    void Fail(string error)
    {
        Close(); Buffer.Stop(DateTimeOffset.UtcNow); Changed?.Invoke(); Failed?.Invoke(error);
    }
    public void Stop()
    {
        if (!Buffer.Live) return;
        Buffer.Stop(DateTimeOffset.UtcNow);
        try { _engine?.StandardInput.WriteLine("{\"source\":null}"); } catch { Close(); }
        Changed?.Invoke();
        _idle?.Cancel(); _idle?.Dispose(); _idle = new();
        _ = UnloadAsync(_idle.Token);
    }
    async Task UnloadAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(5), token).ConfigureAwait(false);
            _post(() => { if (!token.IsCancellationRequested && !Buffer.Live) Close(); });
        }
        catch (OperationCanceledException) { }
    }
    void Close()
    {
        var p = _engine; _engine = null; _engineModel = null;
        if (p == null) return;
        try { if (!p.HasExited) p.Kill(true); }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException)
        {
            // A closed input stream also instructs the adapter to release capture and exit.
            try { p.StandardInput.Close(); } catch (IOException) { }
        }
        p.Dispose();
    }
    public void Dispose() { _idle?.Cancel(); _idle?.Dispose(); Close(); }
}
