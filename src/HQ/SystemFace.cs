using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Text;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Text;
using System.Diagnostics;
using System.Globalization;
using Windows.UI;
using static System.MathF;
using Align = Microsoft.Graphics.Canvas.Text.CanvasHorizontalAlignment;

namespace HQ;

// One surface per active view. Samples are collected independently of the style
// and only the short changeover from one reading to the next needs frame ticks.
internal sealed partial class SystemFace : IDisposable
{
    public static readonly Metrics Unavailable = new(double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, "");
    readonly CanvasControl _surface = new() { IsHitTestVisible = false };
    readonly MeterStyle _style;
    readonly bool _compact, _network;
    readonly int[] _compute;
    readonly Dictionary<(float, Align, bool), CanvasTextFormat> _fonts = [];
    readonly float _w, _h;
    readonly Color[] _colors;
    readonly Color _ink = ColorOf(Ink), _muted = ColorOf(Muted), _line = ColorOf(EdgeColor);
    readonly Stopwatch _clock = new();
    bool _motion, _moving;
    int _seconds;
    Metrics[] _history = [Unavailable];
    string[] _values = ["N/A", "N/A", "N/A", "N/A", "N/A"], _old;
    string _rateUnit = "Mbps";
    readonly float[] _start = new float[3], _target = new float[3], _peak = new float[3];
    float _progress = 1, _duration, _speed, _wavePhase;
    double _lastPaint;
    public int Frames { get; private set; }
    public bool Moving => _moving;

    public SystemFace(Canvas host, MeterStyle style, bool compact, bool[] meters)
    {
        _style = style;
        _compact = compact;
        _network = meters[2];
        _compute = meters[0] ? meters[1] ? [0, 1, 2] : [0] : meters[1] ? [1, 2] : [];
        _old = _values;
        _colors = style switch
        {
            MeterStyle.Tide when Dark => Palette("A1EACA", "AFC5FF", "E9C1FA", "A1EACA", "AFC5FF"),
            MeterStyle.Ridgelines when Dark => Palette("8AEDE1", "A9BAFF", "EBC6FF", "9FDDF7", "FFCA9A"),
            MeterStyle.TuningScale when Dark => Palette("FF8560", "80DFE0", "F7D898", "8DDEF2", "F7B197"),
            MeterStyle.TuningScale => Palette("BE401C", Teal, MemoryColor, Blue, Orange),
            _ => Palette(Teal, Blue, Purple, Teal, Blue)
        };
        _w = (float)host.Width;
        int y = compact ? 0 : 58;
        _h = (float)host.Height - y;
        _surface.Draw += Draw;
        host.At(_surface, 0, y, _w, _h);
    }

    static Color ColorOf(string hex)
    {
        uint rgb = Convert.ToUInt32(hex, 16);
        return Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    }
    static Color[] Palette(params string[] colors) => Array.ConvertAll(colors, ColorOf);
    static Color Alpha(Color color, float amount) =>
        Color.FromArgb((byte)Round(255 * Math.Clamp(amount, 0, 1)), color.R, color.G, color.B);
    static readonly string[] Labels = ["CPU", "GPU", "VRAM", "Download", "Upload"];
    string Unit(int k) => _values[k] == "N/A" ? "" : k < 2 ? "%" : k == 2 ? "G" : _rateUnit;
    string Reading(int k) => _values[k] + (k >= 2 && Unit(k) != "" ? " " : "") + Unit(k);
    static string Format(double value, int digits) => double.IsFinite(value)
        ? value.ToString(digits == 1 ? "0.0" : "0", CultureInfo.InvariantCulture) : "N/A";

    static double Load(Metrics sample, int k) => k switch
    {
        0 => sample.Cpu,
        1 => sample.Gpu,
        2 => sample.MemoryLoad,
        3 => sample.Down,
        _ => sample.Up
    };

    public static double NetworkScale(Metrics[] samples)
    {
        double peak = 0;
        foreach (var s in samples)
        {
            if (double.IsFinite(s.Down)) peak = Math.Max(peak, s.Down);
            if (double.IsFinite(s.Up)) peak = Math.Max(peak, s.Up);
        }
        return Math.Max(1, peak * 1.12);
    }

    public void Update(Metrics[] history, int seconds, bool animate)
    {
        var m = history[^1];
        bool gigabit = m.Down >= 1000 || m.Up >= 1000;
        string Speed(double v)
        {
            if (gigabit) v /= 1000;
            return Format(v, v >= 100 ? 0 : 1);
        }
        _old = _values;
        _values = [Format(m.Cpu, 0), Format(m.Gpu, 0), Format(m.Vram, 1), Speed(m.Down), Speed(m.Up)];
        _rateUnit = gigabit ? "Gbps" : "Mbps";
        _seconds = seconds;
        _history = history;
        _speed = (float)NetworkScale(history);
        bool changed = false;
        foreach (int k in _compute)
        {
            var load = Load(m, k);
            float target = double.IsFinite(load) ? (float)Math.Clamp(load / 100, 0, 1) : 0;
            _start[k] = _old[k] == "N/A" || !double.IsFinite(load) ? target : Current(k);
            _target[k] = _peak[k] = target;
            changed |= Math.Abs(_start[k] - target) > .0001f;
            foreach (var sample in history)
            {
                double n = Load(sample, k);
                if (double.IsFinite(n)) _peak[k] = Max(_peak[k], (float)Math.Clamp(n / 100, 0, 1));
            }
        }
        var ids = _network ? _compute.Concat([3, 4]) : _compute;
        _surface.Named(string.Join(", ", ids.Select(k => Labels[k] + " " + Reading(k))));
        _duration = _style switch
        {
            MeterStyle.SplitFlap when ids.Any(k => _old[k] != _values[k]) => .29f,
            MeterStyle.Ridgelines when seconds <= 300 => .98f,
            MeterStyle.Tide when changed => .68f,
            MeterStyle.TuningScale when changed => .46f,
            _ => 0
        };
        bool move = animate && _motion && _duration > 0;
        if (move) _wavePhase = (_wavePhase + _progress * .72f) % (2 * PI);
        _progress = move ? 0 : 1;
        _lastPaint = 0;
        if (move) _clock.Restart();
        Animate(move);
        _surface.Invalidate();
    }

    public void AllowMotion(bool enabled)
    {
        _motion = enabled;
        if (enabled || !_moving) return;
        Animate(false); _progress = 1; _surface.Invalidate();
    }
    void Animate(bool move)
    {
        if (move == _moving) return;
        if (move) CompositionTarget.Rendering += Render;
        else { CompositionTarget.Rendering -= Render; _clock.Stop(); }
        _moving = move;
    }
    void Render(object? sender, object args)
    {
        double now = _clock.Elapsed.TotalSeconds;
        if (now - _lastPaint < 1d / (_style is MeterStyle.SplitFlap or MeterStyle.TuningScale ? 60 : 30)) return;
        _lastPaint = now;
        _progress = Math.Clamp((float)now / _duration, 0, 1);
        if (_progress >= 1) Animate(false);
        _surface.Invalidate();
    }
    float Current(int k)
    {
        float ease = _progress * _progress * (3 - 2 * _progress);
        return _start[k] + (_target[k] - _start[k]) * ease;
    }

    void Draw(CanvasControl sender, CanvasDrawEventArgs args)
    {
        var ds = args.DrawingSession;
        if (_compute.Length == 0 && _style is MeterStyle.Tide or MeterStyle.TuningScale)
            NetworkRidges(ds, 0, _h);
        else switch (_style)
            {
                case MeterStyle.Tide: Tide(ds); break;
                case MeterStyle.Ridgelines: Ridgelines(ds); break;
                case MeterStyle.SplitFlap: SplitFlap(ds); break;
                case MeterStyle.TuningScale: TuningScale(ds); break;
            }
        Frames++;
    }

    void Text(CanvasDrawingSession ds, string value, float x, float y, float width, float size, Color color,
        Align align = Align.Left, bool strong = true)
    {
        if (!_fonts.TryGetValue((size, align, strong), out var format))
        {
            format = new()
            {
                FontFamily = "Segoe UI",
                FontSize = size,
                FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal,
                HorizontalAlignment = align,
                VerticalAlignment = CanvasVerticalAlignment.Center,
                WordWrapping = CanvasWordWrapping.NoWrap
            };
            _fonts.Add((size, align, strong), format);
        }
        ds.DrawText(value, new Rect(x, y - size, width, 2 * size), color, format);
    }

    void Arrow(CanvasDrawingSession ds, int k, float x, float y, float size)
    {
        float d = k == 3 ? size / 2 : -size / 2;
        ds.DrawLine(x, y - d, x, y + d, _colors[k], 2);
        ds.DrawLine(x - size * .35f, y + d * .3f, x, y + d, _colors[k], 2);
        ds.DrawLine(x + size * .35f, y + d * .3f, x, y + d, _colors[k], 2);
    }

    void Rate(CanvasDrawingSession ds, int k, float x, float y, float width, float size)
    {
        Arrow(ds, k, x + size * .4f, y, size * .8f);
        float offset = size + 3;
        float w = Min(width - offset, size * 4.4f);
        float n = Min(size, w / 4.4f);
        float value = 2.22f * n;
        Text(ds, _values[k], x + offset, y, value, n, _ink, Align.Right);
        Text(ds, Unit(k), x + offset + value + 5, y + n * .1f, w - value, n * .65f, _muted, Align.Left, false);
    }

    // Body layout is independent of the header, even at the minimum 345 x 244.
    float Margin => _w < 420 ? 18 : 24;
    float Footer => !_network ? 0 : _compute.Length == 0 ? _h : Math.Clamp(_h * .29f, 55, 91);

    void Rates(CanvasDrawingSession ds, float left, float y, float width, float height)
    {
        float cell = width / 2, n = Min(28, Min(cell / 6.6f, height * .43f));
        for (int k = 3; k <= 4; k++)
        {
            float x = left + (k - 3) * cell + Max(0, (cell - n * 5.5f) * .5f);
            Rate(ds, k, x, y + height / 2, cell, n);
        }
    }

    public void Dispose()
    {
        Animate(false);
        _surface.Draw -= Draw;
        if (_surface.Parent is Canvas host) host.Children.Remove(_surface);
        _surface.RemoveFromVisualTree();
        foreach (var format in _fonts.Values) format.Dispose();
        _fonts.Clear();
    }
}
