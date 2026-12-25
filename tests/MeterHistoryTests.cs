using HQ;
using System.Text.Json;

internal static class MeterHistoryTests
{
    static readonly DateTimeOffset Start = DateTimeOffset.UnixEpoch;
    static Metrics Sample(double seconds) => new(40, 70, 7.5, 12, 1, "one") { At = Start.AddSeconds(seconds) };

    public static void Verify(Action<bool, string> check)
    {
        int[] ranges = [30, 60, 300, 3600, 86400];
        check(MeterRanges.Seconds.SequenceEqual(ranges) &&
            ranges.Select(MeterRanges.Next).SequenceEqual([60, 300, 3600, 86400, 30]), "cycle through all history ranges");
        check(ranges.Select(MeterRanges.Label).SequenceEqual(["30 s", "60 s", "5 m", "1 h", "24 h"]) &&
            ranges.Select(MeterRanges.Description).SequenceEqual(["30 seconds", "60 seconds", "5 minutes", "1 hour", "24 hours"]),
            "short meter labels and spoken durations");
        foreach (var style in Enum.GetValues<MeterStyle>())
        foreach (var seconds in ranges)
        {
            var json = JsonSerializer.Serialize(new Preferences { MeterSeconds = seconds, MeterStyle = style });
            var prefs = Preferences.Normalize(JsonSerializer.Deserialize<Preferences>(json));
            check(prefs.MeterSeconds == seconds && prefs.MeterStyle == style, "history and style round trip");
        }
        check(Preferences.Normalize(JsonSerializer.Deserialize<Preferences>("""{"MeterSeconds":60}""")) is
            { MeterStyle: MeterStyle.Classic, MeterSeconds: 60 }, "existing layout keeps the classic design");
        check(Preferences.Normalize(new() { MeterStyle = (MeterStyle)99, MeterSeconds = 999, Source = 2 }) is
            { MeterStyle: MeterStyle.Classic, MeterSeconds: 30, Source: 2 }, "repair unknown meter choices in isolation");

        var history = new MeterHistory();
        check(history.Count == 0 && history.Latest == null && history.Window(86400).Length == 0, "empty history");
        history.Add(Sample(0));
        var replacement = Sample(0) with { Cpu = 20 };
        history.Add(replacement);
        check(history.Count == 1 && history.Latest == replacement && history.Window(30).Single() == replacement,
            "same timestamp replaces the live reading");
        for (int i = 1; i <= 10; i++)
            history.Add(Sample(i) with { Gpu = double.NaN, Up = i == 5 ? 10 : double.NaN });
        var average = history.Window(3600);
        check(average.Length == 2 && average[0].At == Start.AddSeconds(9) && average[0].Cpu == 38 &&
            average[0].Gpu == 70 && average[0].Up == 5.5 && average[^1] == history.Latest,
            "aggregate available observations per counter without counting the live reading twice");
        check(double.IsNaN(history.Window(60)[1].Gpu), "preserve missing samples at full precision");
        for (int i = 11; i <= 20; i++) history.Add(Sample(i) with { Gpu = double.NaN });
        check(double.IsNaN(history.Window(3600)[1].Gpu), "an unavailable counter stays missing across its interval");
        history.Add(Sample(0));
        check(history.Count == 1 && ranges.All(s => history.Window(s).Single() == Sample(0)), "clock rollback resets every range");
        history.Add(Sample(1.25));
        history.Add(Sample(8.5));
        history.Add(Sample(9.5));
        foreach (int seconds in ranges)
        {
            var points = history.Window(seconds);
            var gap = points.Single(p => !double.IsFinite(p.Cpu));
            check(gap.At > Start.AddSeconds(1.25) && gap.At < Start.AddSeconds(8.5) &&
                double.IsNaN(gap.Gpu) && double.IsNaN(gap.MemoryLoad) && double.IsNaN(gap.Down) && double.IsNaN(gap.Up)
                && points[^1] == history.Latest, "sleep inside a bucket breaks every trace");
        }
        history.Add(Sample(3700));
        history.Add(Sample(3701));
        check(history.Window(3600).All(p => p.At >= Start.AddSeconds(3700)) &&
            history.Window(86400).Count(p => double.IsNaN(p.Cpu)) == 2, "sleep across intervals preserves older day data");
        history.Add(Sample(3702) with { Adapter = "two", Capacity = 8 });
        history.Add(Sample(3703) with { Adapter = "two", Capacity = 8 });
        foreach (int seconds in ranges)
        {
            var points = history.Window(seconds);
            check(points.Any(p => p.Cpu == 40 && p.Down == 12 && double.IsNaN(p.Gpu) && double.IsNaN(p.MemoryLoad)) &&
                points[^1].MemoryLoad == 93.75, "switch adapters without discarding CPU or network history");
        }
        history.Add(Sample(3704));
        check(history.Window(30).SkipLast(1).All(p => double.IsNaN(p.Gpu)), "switching back cannot revive stale GPU data");

        history.Clear();
        check(history.Count == 0 && history.Latest == null && ranges.All(s => history.Window(s).Length == 0), "clear all ranges");
        history.Add(Sample(0.9));
        history.Add(Sample(1.1));
        history.Add(Sample(3.9));
        history.Add(Sample(4.2));
        check(history.Window(30).Select(p => p.At).SequenceEqual(new[] { 0.9, 1.1, 3.9, 4.2 }.Select(Start.AddSeconds)),
            "preserve real timestamps with jitter and bursts");
        history.Clear();
        for (int i = 0; i <= 90000; i++) history.Add(Sample(i) with { Cpu = i % 10 });
        foreach (int seconds in ranges)
        {
            var points = history.Window(seconds);
            check(points[^1] == history.Latest &&
                points[0].At >= Start.AddSeconds(90000 - seconds) &&
                points.Zip(points.Skip(1)).All(p => p.First.At < p.Second.At) &&
                points.All(p => double.IsFinite(p.Cpu)), "ordered history within the requested interval");
            if (seconds <= 300)
                check(points.Length == seconds + 1 && points[^2].Cpu == 9, "retain each second of short histories");
            else
                check(points.Length == 361 && points.SkipLast(1).All(p => p.Cpu == 4.5), "bounded UTC averages over a full history");
        }
        var stable = history.Window(86400)[20];
        history.Add(Sample(90001));
        check(history.Window(86400).Contains(stable), "old intervals keep their timestamp and shape as the chart scrolls");
        history.Add(Sample(90002) with { Cpu = 98 });
        var partial = history.Window(86400);
        check(partial[^2].Cpu == 20 && partial[^1].Cpu == 98, "the active average advances and the tip stays exact");
        history.Add(Sample(190000));
        check(history.Count == 1 && history.Window(86400).Single() == history.Latest, "discard all readings after a day away");
    }
}
