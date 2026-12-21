using Microsoft.Graphics.Canvas.UI;
using Microsoft.Graphics.Canvas.UI.Xaml;
using System.Diagnostics;

namespace HQ;

// One surface per active GitHub card. Routine data and foreground refreshes leave
// the phase of the branches and the border untouched.
internal sealed class BranchFlow : IDisposable
{
    readonly CanvasControl _surface = new() { IsHitTestVisible = false };
    readonly Grid _host;
    readonly Action _onDone;
    readonly Stopwatch _clock = Stopwatch.StartNew();
    BranchArt? _art;
    int _width, _height, _rows, _resultRow;
    float _rowHeight;
    bool _dark;
    Build? _result;
    double _nextFrame, _completed;
    public int Frames { get; private set; }
    public bool Finishing => _result != null;

    public BranchFlow(Grid host, Action onDone)
    {
        _host = host; _onDone = onDone;
        _surface.CreateResources += CreateResources;
        _surface.Draw += Draw;
        _host.Children.Insert(0, _surface);
        CompositionTarget.Rendering += Render;
    }

    public void Update(Box box, int rows, double rowHeight, bool dark, Build? result, int resultRow)
    {
        if (box.Width != _width || box.Height != _height || _dark != dark) ReleaseArt();
        _width = box.Width; _height = box.Height; _dark = dark;
        _rows = rows; _rowHeight = (float)rowHeight;
        _result = result; _resultRow = resultRow;
        if (result != null) _completed = _clock.Elapsed.TotalSeconds;
    }

    void Render(object? sender, object args)
    {
        double now = _clock.Elapsed.TotalSeconds;
        if (_result != null && now - _completed >= 1.52) { _onDone(); return; }
        if (now + .001 < _nextFrame) return;
        _nextFrame = Math.Max(_nextFrame + 1d / 60, now);
        _surface.Invalidate();
    }

    void CreateResources(CanvasControl sender, CanvasCreateResourcesEventArgs args) => ReleaseArt();

    void Draw(CanvasControl sender, CanvasDrawEventArgs args)
    {
        _art ??= new BranchArt(sender.Device, _width, _height, _dark);
        double now = _clock.Elapsed.TotalSeconds;
        _art.Draw(args.DrawingSession, _result == null ? now : _completed,
            _rows, _rowHeight, _result, _resultRow, (float)(now - _completed));
        Frames++;
    }

    void ReleaseArt()
    {
        _art?.Dispose(); _art = null;
    }

    public void Dispose()
    {
        CompositionTarget.Rendering -= Render;
        _surface.CreateResources -= CreateResources;
        _surface.Draw -= Draw;
        _host.Children.Remove(_surface);
        _surface.RemoveFromVisualTree();
        ReleaseArt();
    }
}
