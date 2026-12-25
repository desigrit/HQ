namespace HQ;

public static class MeterRanges
{
    public static readonly int[] Seconds = [30, 60, 300, 3600, 86400];
    public static int Next(int seconds) => Seconds[(Array.IndexOf(Seconds, seconds) + 1) % Seconds.Length];
    public static string Label(int seconds) => seconds switch
    {
        60 => "60 s", 300 => "5 m", 3600 => "1 h", 86400 => "24 h", _ => "30 s"
    };
    public static string Description(int seconds) => seconds switch
    {
        60 => "60 seconds", 300 => "5 minutes", 3600 => "1 hour", 86400 => "24 hours", _ => "30 seconds"
    };
}

// The sampler runs once a second. Keep five minutes at full precision and build
// the two longer histories continuously so changing the range needs no warm-up.
public sealed class MeterHistory
{
    static readonly TimeSpan Gap = TimeSpan.FromSeconds(4);
    readonly Queue<Metrics> _recent = new();
    readonly Rollup _hour = new(10, 3600);
    readonly Rollup _day = new(240, 86400);
    DateTimeOffset _adapterStart;

    public Metrics? Latest { get; private set; }
    public int Count => _day.Count + (Latest == null ? 0 : 1);

    public void Clear()
    {
        Latest = null;
        _adapterStart = default;
        _recent.Clear();
        _hour.Clear();
        _day.Clear();
    }

    public void Add(Metrics sample)
    {
        // Hold the live reading outside the averages. Its marker is exact and
        // replacing a duplicate timestamp cannot double-count a measurement.
        if (Latest is { } last && (sample.At < last.At || sample.At - last.At > TimeSpan.FromDays(1))) Clear();
        var previous = Latest;
        Latest = sample;
        if (previous == null) return;
        if (previous.Adapter != sample.Adapter) _adapterStart = sample.At;
        if (sample.At == previous.At) return;
        _recent.Enqueue(previous);
        while (_recent.TryPeek(out var point) && (_recent.Count > 600 || sample.At - point.At > TimeSpan.FromMinutes(5)))
            _recent.Dequeue();
        _hour.Add(previous, sample.At);
        _day.Add(previous, sample.At);
    }

    public Metrics[] Window(int seconds)
    {
        if (Latest is not { } last) return [];
        var span = TimeSpan.FromSeconds(seconds);
        var result = new List<Metrics>(Math.Clamp(seconds, 0, 360) + 2);
        void Append(DateTimeOffset start, Metrics point)
        {
            if (last.At - point.At > span) return;
            if (result.Count != 0 && start - result[^1].At > Gap)
            {
                var end = result[^1].At;
                result.Add(new(double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, point.Adapter)
                    { At = end + (start - end) / 2 });
            }
            // Keep processor and network history across a display adapter change.
            result.Add(point.At < _adapterStart ? point with { Gpu = double.NaN, Vram = double.NaN } : point);
        }
        if (seconds <= 300)
            foreach (var point in _recent) Append(point.At, point);
        else (seconds <= 3600 ? _hour : _day).Collect(Append);
        Append(last.At, last);
        return result.ToArray();
    }

    // UTC-aligned intervals prevent older averages from drifting as the window
    // slides. Each long range needs at most 361 intervals, even at high rates.
    sealed class Rollup(int step, int duration)
    {
        readonly Queue<Bucket> _buckets = new();
        Bucket? _tail;
        public int Count { get; private set; }

        public void Clear()
        {
            _buckets.Clear();
            _tail = null;
            Count = 0;
        }

        public void Add(Metrics sample, DateTimeOffset now)
        {
            long id = sample.At.UtcTicks / (step * TimeSpan.TicksPerSecond);
            if (_tail == null || _tail.Id != id)
            {
                _tail = new(id, sample);
                _buckets.Enqueue(_tail);
            }
            else _tail.Add(sample);
            Count++;
            while (_buckets.TryPeek(out var head) && now - head.Last.At > TimeSpan.FromSeconds(duration))
                Count -= _buckets.Dequeue().Count;
            if (_buckets.Count == 0) _tail = null;
        }

        public void Collect(Action<DateTimeOffset, Metrics> append)
        {
            foreach (var bucket in _buckets)
            {
                if (bucket.FirstPart != null) append(bucket.Start, bucket.FirstPart);
                append(bucket.Since, bucket.Mean());
            }
        }
    }

    sealed class Bucket(long id, Metrics first)
    {
        public long Id => id;
        public DateTimeOffset Start { get; } = first.At;
        public DateTimeOffset Since { get; private set; } = first.At;
        public Metrics Last { get; private set; } = first;
        public int Count { get; private set; } = 1;
        public Metrics? FirstPart { get; private set; }
        Metrics? _mean;
        Average _cpu = new(first.Cpu), _gpu = new(first.Gpu), _vram = new(first.Vram),
            _down = new(first.Down), _up = new(first.Up);

        public void Add(Metrics sample)
        {
            // A sleep can begin and end in the same four-minute interval.
            // Preserve both ends, collapsing repeated gaps to a single break.
            if (sample.At - Last.At > Gap || sample.Adapter != Last.Adapter)
            {
                FirstPart ??= Mean();
                Since = sample.At;
                _cpu = _gpu = _vram = _down = _up = default;
            }
            _cpu.Add(sample.Cpu); _gpu.Add(sample.Gpu); _vram.Add(sample.Vram);
            _down.Add(sample.Down); _up.Add(sample.Up);
            Last = sample;
            _mean = null;
            Count++;
        }

        // Completed intervals are read again on every tick. Reuse their records.
        public Metrics Mean() => _mean ??= Last.At == Since ? Last : Last with
        {
            Cpu = _cpu.Value, Gpu = _gpu.Value, Vram = _vram.Value, Down = _down.Value, Up = _up.Value
        };
    }

    struct Average
    {
        double _sum;
        int _count;
        public Average(double value) : this() { Add(value); }
        public void Add(double value)
        {
            if (!double.IsFinite(value)) return;
            _sum += value;
            _count++;
        }
        public readonly double Value => _count == 0 ? double.NaN : _sum / _count;
    }
}
