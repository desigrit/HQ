using System.Globalization;
using System.Text.Json;

namespace HQ;

public record Outlook(string When, int Code, int High, int? Low, int Rain);
public record Forecast(int Degrees, int Code, int High, int Low, Outlook[] Hours, Outlook[] Days)
{
    static readonly HttpClient Web = new() { Timeout = TimeSpan.FromSeconds(15) };
    public static string Description(int code) => code switch
    {
        0 => "Clear",
        1 => "Mostly clear",
        2 => "Partly cloudy",
        3 => "Cloudy",
        45 or 48 => "Fog",
        >= 51 and <= 57 => "Drizzle",
        >= 71 and <= 77 or 85 or 86 => "Snow",
        >= 95 => "Thunderstorms",
        >= 80 => "Showers",
        _ => "Rain"
    };

    public static async Task<Place[]> Search(string name, CancellationToken token)
    {
        string url = "https://geocoding-api.open-meteo.com/v1/search?count=8&language=en&name=" + Uri.EscapeDataString(name.Trim());
        using var json = JsonDocument.Parse(await Web.GetStringAsync(url, token));
        if (!json.RootElement.TryGetProperty("results", out var places)) return [];
        return places.EnumerateArray().Where(p => p.TryGetProperty("timezone", out _)).Select(p => new Place(
            string.Join(", ", new[] { "name", "admin1", "country_code" }.Where(k => p.TryGetProperty(k, out _)).Select(k => p.GetProperty(k).GetString()).Distinct()),
            p.GetProperty("latitude").GetDouble(), p.GetProperty("longitude").GetDouble(), p.GetProperty("timezone").GetString()!)).ToArray();
    }

    public static async Task<Forecast> Read(Place place, bool fahrenheit, CancellationToken token)
    {
        string url = FormattableString.Invariant($"https://api.open-meteo.com/v1/forecast?latitude={place.Latitude}&longitude={place.Longitude}")
            + "&timezone=" + Uri.EscapeDataString(place.Timezone) + "&temperature_unit=" + (fahrenheit ? "fahrenheit" : "celsius")
            + "&forecast_days=6&current=temperature_2m,weather_code&hourly=temperature_2m,weather_code,precipitation_probability"
            + "&daily=temperature_2m_max,temperature_2m_min,weather_code,precipitation_probability_max";
        return Parse(await Web.GetStringAsync(url, token));
    }

    public static Forecast Parse(string data)
    {
        using var json = JsonDocument.Parse(data);
        var root = json.RootElement;
        var now = root.GetProperty("current"); var hours = root.GetProperty("hourly"); var days = root.GetProperty("daily");
        static int N(JsonElement p, string key, int? i = null)
        {
            var v = p.GetProperty(key);
            if (i.HasValue) v = v[i.Value];
            return v.ValueKind == JsonValueKind.Null && key.StartsWith("precipitation") ? -1 : (int)Math.Round(v.GetDouble());
        }
        static DateTime At(JsonElement p, int i) => p.GetProperty("time")[i].GetDateTime();
        int first = Enumerable.Range(0, hours.GetProperty("time").GetArrayLength()).First(i => At(hours, i) > now.GetProperty("time").GetDateTime());
        return new(N(now, "temperature_2m"), N(now, "weather_code"), N(days, "temperature_2m_max", 0), N(days, "temperature_2m_min", 0),
            Enumerable.Range(first, 4).Select(i => new Outlook(At(hours, i).ToString("h tt", CultureInfo.InvariantCulture), N(hours, "weather_code", i), N(hours, "temperature_2m", i), null, N(hours, "precipitation_probability", i))).ToArray(),
            Enumerable.Range(1, 4).Select(i => new Outlook(At(days, i).ToString("ddd"), N(days, "weather_code", i), N(days, "temperature_2m_max", i), N(days, "temperature_2m_min", i), N(days, "precipitation_probability_max", i))).ToArray());
    }
}
