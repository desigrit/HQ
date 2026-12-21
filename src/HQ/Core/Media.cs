using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Windows.Media.Control;
using Windows.Storage.Streams;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using Manager = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;
using State = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

namespace HQ;

public record Track(string App, string Title, string Artist, byte[]? Art, bool Playing, double Position, double Length,
    bool Previous, bool Toggle, bool Next, bool Seek);
public enum Transport { Previous, Toggle, Next, Seek }

public sealed class Media : IDisposable
{
    Manager? _manager;
    Session? _selected;
    HttpClient? _vlc;
    bool _external;
    byte[]? _art;
    string _key = "";
    public event Action? Invalidated;
    public void ConfigureVlc(int port, string password)
    {
        _vlc?.Dispose();
        _vlc = string.IsNullOrEmpty(password) ? null : Lan.Client(new HttpClientHandler
        {
            Credentials = new NetworkCredential("", password),
            PreAuthenticate = true
        }, $"http://127.0.0.1:{port}/requests/");
        if (_vlc != null) _vlc.Timeout = TimeSpan.FromMilliseconds(900);
    }
    public static T? Choose<T>(IList<T> all, T? current, T? previous, Func<T, bool> playing) where T : class
    {
        var active = all.Where(playing).ToArray();
        if (active.Length == 1) return active[0];
        if (current != null && playing(current)) return current;
        if (previous != null && active.Contains(previous)) return previous;
        if (active.Length > 0) return active[0];
        if (previous != null && all.Contains(previous)) return previous;
        return current ?? all.FirstOrDefault();
    }
    static bool IsPlaying(Session s) => s.GetPlaybackInfo()?.PlaybackStatus == State.Playing;
    static string Label(string id)
    {
        var key = id.ToLowerInvariant();
        if (key.Contains("spotify")) return "Spotify";
        if (key.Contains("vlc")) return "VLC";
        if (key.Contains("wmplayer")) return "Windows Media Player";
        if (key.Contains("zunemusic")) return "Media Player";
        if (key.Contains("chrome")) return "Chrome";
        if (key.Contains("msedge")) return "Edge";
        if (key.Contains("firefox")) return "Firefox";
        return Path.GetFileNameWithoutExtension(id.Split('!')[0]);
    }
    void Changed(Manager sender, CurrentSessionChangedEventArgs args) => Invalidated?.Invoke();
    void Changed(Manager sender, SessionsChangedEventArgs args) => Invalidated?.Invoke();
    void Changed(Session sender, PlaybackInfoChangedEventArgs args) => Invalidated?.Invoke();
    void Changed(Session sender, MediaPropertiesChangedEventArgs args) => Invalidated?.Invoke();
    void Select(Session? session)
    {
        if (_selected == session) return;
        if (_selected != null) { _selected.PlaybackInfoChanged -= Changed; _selected.MediaPropertiesChanged -= Changed; }
        _selected = session;
        if (session != null) { session.PlaybackInfoChanged += Changed; session.MediaPropertiesChanged += Changed; }
    }
    public async Task<Track?> Read(CancellationToken token)
    {
        if (_manager == null)
        {
            _manager = await Manager.RequestAsync();
            if (_manager != null) { _manager.CurrentSessionChanged += Changed; _manager.SessionsChanged += Changed; }
        }
        var sessions = _manager?.GetSessions();
        var all = new Session[sessions?.Count ?? 0];
        for (int i = 0; i < all.Length; i++) all[i] = sessions![i];
        var s = Choose(all, _manager?.GetCurrentSession(), _selected, IsPlaying);
        Select(s);
        _external = false;
        if (_vlc != null && !all.Any(x => Label(x.SourceAppUserModelId) == "VLC") && (s == null || !IsPlaying(s)))
        {
            try
            {
                var status = await _vlc.GetFromJsonAsync<JsonElement>("status.json", token);
                string? state = status.GetProperty("state").GetString();
                if (state == "playing" || (s == null && state == "paused"))
                {
                    var meta = status.GetProperty("information").GetProperty("category").GetProperty("meta");
                    string? Tag(string name) => meta.TryGetProperty(name, out var value) ? value.GetString() : null;
                    double length = status.GetProperty("length").GetDouble();
                    _external = true;
                    return new("VLC", Tag("title") ?? Tag("filename") ?? "VLC", Tag("artist") ?? "", null, state == "playing",
                        status.GetProperty("time").GetDouble(), length, true, true, true, length > 0);
                }
            }
            catch (Exception e) when (e is HttpRequestException or JsonException or OperationCanceledException or KeyNotFoundException or InvalidOperationException) { }
        }
        if (s == null) return null;
        var info = s.GetPlaybackInfo(); var c = info.Controls;
        var metaData = await s.TryGetMediaPropertiesAsync();
        var timeline = s.GetTimelineProperties();
        bool playing = info.PlaybackStatus == State.Playing;
        double duration = timeline.EndTime.TotalSeconds;
        double pos = timeline.Position.TotalSeconds;
        if (playing && timeline.LastUpdatedTime.Year >= 2000)
            pos += Math.Max(0, (DateTimeOffset.UtcNow - timeline.LastUpdatedTime).TotalSeconds) * (info.PlaybackRate ?? 1);
        string key = s.SourceAppUserModelId + "|" + metaData.Title + "|" + metaData.Artist;
        if (_key != key)
        {
            _key = key; _art = null;
            if (metaData.Thumbnail != null)
                try
                {
                    using var file = await metaData.Thumbnail.OpenReadAsync();
                    if (file.Size is > 0 and < 12000000)
                    {
                        using var reader = new DataReader(file.GetInputStreamAt(0));
                        uint n = await reader.LoadAsync((uint)file.Size);
                        byte[] buffer = new byte[n]; reader.ReadBytes(buffer); _art = buffer;
                    }
                }
                catch { _art = null; }
        }
        return new(Label(s.SourceAppUserModelId), metaData.Title, metaData.Artist, _art, playing,
            duration > 0 ? Math.Clamp(pos, 0, duration) : Math.Max(0, pos), duration, c.IsPreviousEnabled,
            c.IsPlayPauseToggleEnabled || (playing ? c.IsPauseEnabled : c.IsPlayEnabled), c.IsNextEnabled, c.IsPlaybackPositionEnabled && duration > 0);
    }
    public async Task Command(Transport action, double seconds = 0)
    {
        if (_external && _vlc != null)
        {
            string cmd = action switch { Transport.Previous => "pl_previous", Transport.Next => "pl_next", Transport.Toggle => "pl_pause", _ => "seek&val=" + (int)seconds };
            using var response = await _vlc.GetAsync("status.json?command=" + cmd);
            response.EnsureSuccessStatusCode();
        }
        else if (_selected is { } s)
        {
            bool result = action switch
            {
                Transport.Previous => await s.TrySkipPreviousAsync(),
                Transport.Next => await s.TrySkipNextAsync(),
                Transport.Seek => await s.TryChangePlaybackPositionAsync(TimeSpan.FromSeconds(seconds).Ticks),
                _ when s.GetPlaybackInfo().Controls.IsPlayPauseToggleEnabled => await s.TryTogglePlayPauseAsync(),
                _ when IsPlaying(s) => await s.TryPauseAsync(),
                _ => await s.TryPlayAsync()
            };
            if (!result) throw new InvalidOperationException("Player declined control");
        }
        Invalidated?.Invoke();
    }
    public void Dispose()
    {
        Select(null);
        if (_manager != null) { _manager.CurrentSessionChanged -= Changed; _manager.SessionsChanged -= Changed; }
        _vlc?.Dispose();
    }
}
