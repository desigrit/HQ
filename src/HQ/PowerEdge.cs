using Microsoft.Graphics.Canvas.UI;
using Microsoft.Graphics.Canvas.UI.Xaml;
using System.Diagnostics;
using System.Numerics;

namespace HQ;

// This layer sits behind the Shelly controls. Changes in load interrupt the
// current fade without restarting the two lights travelling around the card.
internal sealed class PowerEdge : IDisposable
{
    readonly CanvasControl _surface = new() { IsHitTestVisible = false };
    readonly Stopwatch _clock = Stopwatch.StartNew();
    readonly Grid _host;
    readonly Action<PowerTone> _tint;
    readonly Action _finished;
    PowerEdgeArt? _art;
    int _width, _height;
    Vector2 _marker;
    double _from = PowerTone.Start, _target = PowerTone.Start, _changed, _nextFrame;
    public PowerTone Tone { get; private set; } = PowerTone.At(0);
    public int Frames { get; private set; }
    public bool Moving { get; private set; }

    public PowerEdge(Grid host, Action<PowerTone> tint, Action finished)
    {
        _host = host; _tint = tint; _finished = finished;
        _surface.CreateResources += CreateResources;
        _surface.Draw += Draw;
        _host.Children.Insert(0, _surface);
    }

    double Current(double now) => _from + (_target - _from) * PowerTone.Smooth((now - _changed) / .58);

    public void Update(Box box, Vector2 marker, double watts, bool motion)
    {
        if (_width != box.Width || _height != box.Height) ReleaseArt();
        _width = box.Width; _height = box.Height; _marker = marker;
        double now = _clock.Elapsed.TotalSeconds;
        double target = Math.Clamp(watts, PowerTone.Start, PowerTone.Red);
        if (target != _target)
        {
            _from = Current(now);
            _target = target;
            _changed = now;
        }
        if (!motion) _from = _target;
        if (motion != Moving)
        {
            if (motion) CompositionTarget.Rendering += Render;
            else CompositionTarget.Rendering -= Render;
            Moving = motion;
        }
        // A data refresh can replace the foreground brushes at any point in the fade.
        Tone = PowerTone.At(Current(now));
        _tint(Tone);
        _surface.Invalidate();
    }

    void Render(object? sender, object args)
    {
        double now = _clock.Elapsed.TotalSeconds;
        if (now + .001 < _nextFrame) return;
        _nextFrame = Math.Max(_nextFrame + 1d / 60, now);
        var next = PowerTone.At(Current(now));
        if (Tone != next) { Tone = next; _tint(next); }
        if (_target == PowerTone.Start && Tone.Strength == 0) { _finished(); return; }
        _surface.Invalidate();
    }

    void CreateResources(CanvasControl sender, CanvasCreateResourcesEventArgs args) => ReleaseArt();

    void Draw(CanvasControl sender, CanvasDrawEventArgs args)
    {
        if (Tone.Strength <= 0) return;
        _art ??= new PowerEdgeArt(sender.Device, _width, _height);
        _art.Draw(args.DrawingSession, Tone, _marker, Moving ? _clock.Elapsed.TotalSeconds : 0);
        Frames++;
    }

    void ReleaseArt() { _art?.Dispose(); _art = null; }

    public void Dispose()
    {
        if (Moving) CompositionTarget.Rendering -= Render;
        Moving = false;
        _surface.CreateResources -= CreateResources;
        _surface.Draw -= Draw;
        _host.Children.Remove(_surface);
        _surface.RemoveFromVisualTree();
        ReleaseArt();
    }
}
