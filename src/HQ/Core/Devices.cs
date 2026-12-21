using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;

namespace HQ;

public static class Lan
{
    public static string Host(string s)
    {
        if (IPAddress.TryParse(s.Trim(), out var ip) &&
            ip.GetAddressBytes() is [10, _, _, _] or [192, 168, _, _] or [172, >= 16 and <= 31, _, _] or [169, 254, _, _]) return ip.ToString();
        throw new ArgumentException("Enter the device’s local IPv4 address.");
    }
    public static HttpClient Client(HttpClientHandler handler, string address)
    {
        handler.AllowAutoRedirect = false;
        handler.UseProxy = false;
        return new(handler) { BaseAddress = new Uri(address), Timeout = TimeSpan.FromSeconds(6) };
    }
}

public sealed class Shelly : IDisposable
{
    readonly HttpClient _web;
    int _generation;
    public Shelly(string ip, string user, string password)
    {
        var h = new HttpClientHandler();
        if (password.Length > 0) h.Credentials = new NetworkCredential(user, password);
        _web = Lan.Client(h, "http://" + Lan.Host(ip) + "/");
    }
    public static double Parse(JsonElement status)
    {
        if (status.TryGetProperty("apower", out var active)) return active.GetDouble();
        if (status.TryGetProperty("meters", out var meters) && meters.GetArrayLength() > 0)
        {
            var m = meters[0];
            if (m.TryGetProperty("is_valid", out var valid) && !valid.GetBoolean()) throw new InvalidDataException();
            return m.GetProperty("power").GetDouble();
        }
        throw new InvalidDataException("A metering Shelly plug is required.");
    }
    public async Task<double> Watts(CancellationToken token)
    {
        if (_generation == 0)
        {
            var info = await _web.GetFromJsonAsync<JsonElement>("shelly", token);
            _generation = info.TryGetProperty("gen", out var gen) ? gen.GetInt32() : 1;
        }
        return Parse(await _web.GetFromJsonAsync<JsonElement>(_generation == 1 ? "status" : "rpc/Switch.GetStatus?id=0", token));
    }
    public void Dispose() => _web.Dispose();
}

public record Reading(DateTimeOffset At, double Watts);
public sealed class History
{
    readonly List<Reading> _points = [];
    public IReadOnlyList<Reading> Samples => _points;
    public void Add(DateTimeOffset now, double watts)
    {
        if (_points.Count != 0 && now < _points[^1].At) _points.Clear();
        _points.Add(new(now, watts));
        _points.RemoveAll(p => now - p.At > TimeSpan.FromHours(1));
    }
    public Reading? Inspect(DateTimeOffset stamp)
    {
        var nearest = _points.MinBy(p => Math.Abs((stamp - p.At).TotalSeconds));
        return nearest != null && Math.Abs((nearest.At - stamp).TotalSeconds) < 5 ? nearest : null;
    }

    // Anchor the display averages to the clock so old data slides without changing shape.
    // Inspection always reads the unmodified samples above.
    public IEnumerable<Reading> Plot(DateTimeOffset now, double width)
    {
        long span = TimeSpan.FromSeconds(Math.Ceiling(3600 * 3 / Math.Max(1, width))).Ticks;
        long current = -1;
        int count = 0;
        double sum = 0;
        DateTimeOffset last = default;
        foreach (var sample in _points)
        {
            if (now - sample.At > TimeSpan.FromHours(1) || sample.At > now) continue;
            long group = sample.At.UtcTicks / span;
            bool missing = !double.IsFinite(sample.Watts);
            bool gap = count > 0 && (sample.At - last).TotalSeconds > 8;
            if (count > 0 && (missing || gap || current != group))
            {
                yield return new(last, sum / count);
                count = 0; sum = 0;
            }
            if (missing || gap) yield return new(sample.At, double.NaN);
            if (missing) continue;
            last = sample.At; current = group; count++; sum += sample.Watts;
        }
        if (count > 0) yield return new(last, sum / count);
    }
}

public record Light(string Key, string Name, bool On, int? Level, bool Color, string? Tint = null);
public record Scene(string Key, string Name, string Group);
public record BridgeState(Light[] Lights, Scene[] Scenes);

public sealed class Hue : IDisposable
{
    readonly HttpClient _web;
    readonly string _root;
    static HttpClient Connect(string ip, string cert, Action<string>? first = null)
    {
        var h = new HttpClientHandler();
        h.ServerCertificateCustomValidationCallback = (_, remote, _, _) =>
        {
            if (remote == null) return false;
            string hash = remote.GetCertHashString(HashAlgorithmName.SHA256);
            if (first != null) { first(hash); return true; }
            return cert.Length != 0 && hash == cert;
        };
        return Lan.Client(h, "https://" + Lan.Host(ip) + "/");
    }
    public static async Task<(string Key, string Certificate)> Pair(string ip, CancellationToken token)
    {
        string fingerprint = "";
        using var web = Connect(ip, "", s => fingerprint = s);
        using var response = await web.PostAsJsonAsync("api", new { devicetype = "hq#companion" }, token);
        response.EnsureSuccessStatusCode();
        var answer = await response.Content.ReadFromJsonAsync<JsonElement>(token);
        if (answer[0].TryGetProperty("success", out var ok))
            return (ok.GetProperty("username").GetString()!, fingerprint);
        throw new InvalidOperationException("Press the round Hue Bridge button, then tap Pair again.");
    }
    public Hue(string ip, string key, string cert)
    {
        _web = Connect(ip, cert);
        _root = "api/" + Uri.EscapeDataString(key) + "/";
        _web.DefaultRequestHeaders.Add("hue-application-key", key);
    }
    static string? Tint(JsonElement state)
    {
        if (!state.TryGetProperty("xy", out var xy) || xy.ValueKind != JsonValueKind.Array || xy.GetArrayLength() != 2 ||
            !xy[0].TryGetDouble(out var x) || !xy[1].TryGetDouble(out var y) || y <= 0 || x < 0 || x + y > 1.001) return null;
        // Convert the bridge's CIE xy chromaticity to a full-brightness display colour.
        double a = x / y, b = (1 - x - y) / y;
        double r = 3.2406 * a - 1.5372 - .4986 * b;
        double g = -.9689 * a + 1.8758 + .0415 * b;
        double blue = .0557 * a - .204 + 1.057 * b;
        double scale = Math.Max(.001, Math.Max(r, Math.Max(g, blue)));
        byte Channel(double n)
        {
            double v = Math.Clamp(n / scale, 0, 1);
            return (byte)Math.Round(255 * (v <= .0031308 ? 12.92 * v : 1.055 * Math.Pow(v, 1 / 2.4) - .055));
        }
        return $"{Channel(r):X2}{Channel(g):X2}{Channel(blue):X2}";
    }

    public static BridgeState Parse(JsonElement root)
    {
        List<Light> lights = []; List<Scene> scenes = [];
        foreach (var type in new[] { "groups", "lights" })
            foreach (var item in root.GetProperty(type).EnumerateObject())
            {
                bool group = type == "groups";
                var obj = item.Value;
                if (group && obj.GetProperty("type").GetString() is not ("Room" or "Zone")) continue;
                var state = obj.GetProperty("state"); var values = group ? obj.GetProperty("action") : state;
                int? level = values.TryGetProperty("bri", out var bri) ? Math.Clamp((int)Math.Round(bri.GetInt32() * 100d / 254), 1, 100) : null;
                lights.Add(new(type + "/" + item.Name, obj.GetProperty("name").GetString()!, state.GetProperty(group ? "any_on" : "on").GetBoolean(), level, values.TryGetProperty("xy", out _), Tint(values)));
            }
        if (root.TryGetProperty("scenes", out var s))
            foreach (var item in s.EnumerateObject())
                if (item.Value.TryGetProperty("group", out var group))
                    scenes.Add(new(item.Name, item.Value.GetProperty("name").GetString()!, "groups/" + group.GetString()));
        return new(lights.ToArray(), scenes.ToArray());
    }
    public async Task<BridgeState> Read(CancellationToken token) => Parse(await _web.GetFromJsonAsync<JsonElement>(_root, token));
    public async Task Change(string key, object payload, CancellationToken token)
    {
        var path = _root + key + (key.StartsWith("groups/") ? "/action" : "/state");
        using var response = await _web.PutAsJsonAsync(path, payload, token);
        response.EnsureSuccessStatusCode();
        var results = await response.Content.ReadFromJsonAsync<JsonElement>(token);
        if (results.EnumerateArray().Any(e => e.TryGetProperty("error", out _))) throw new InvalidOperationException("Light unavailable");
    }
    public async Task Watch(Action changed, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "eventstream/clip/v2");
        request.Headers.Accept.ParseAdd("text/event-stream");
        using var response = await _web.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(token));
        while (await reader.ReadLineAsync(token) is { } line)
            if (line.StartsWith("data:")) changed();
    }
    public void Dispose() => _web.Dispose();
}
