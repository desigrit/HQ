using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Microsoft.Graphics.Canvas.Effects;
using Microsoft.Graphics.Canvas.Geometry;
using System.Numerics;
using Windows.Graphics.DirectX;
using Windows.UI;
using static System.MathF;

namespace HQ;

// The routes and timings are in the 460 x 302 coordinate system of the Branch flow design.
// Scale the artwork, but keep the rounded border and the masks under the labels in card DIPs.
internal sealed class BranchArt : IDisposable
{
    static readonly Vector2[][] Tracks =
    [
        [new(-12,221), new(80,221), new(158,143), new(201,143), new(258,86), new(332,86), new(383,35), new(475,35)],
        [new(-12,180), new(105,180), new(174,111), new(213,111), new(258,66), new(299,66), new(353,12), new(397,12), new(425,-16)],
        [new(-12,282), new(95,282), new(162,215), new(162,180), new(199,143), new(250,143), new(307,86), new(332,86), new(373,45), new(476,45)],
        [new(53,-15), new(92,24), new(92,43), new(133,84), new(152,84), new(185,117), new(234,117), new(264,147), new(299,147), new(368,78), new(428,78), new(471,35)],
        [new(166,326), new(190,302), new(190,226), new(235,181), new(235,158), new(274,119), new(316,119), new(349,86), new(399,86), new(473,160)],
        [new(209,316), new(209,242), new(282,169), new(338,169), new(389,118), new(453,118), new(478,93)],
        [new(62,315), new(160,217), new(226,217), new(272,171), new(317,171), new(365,219), new(431,219), new(482,270)],
        [new(146,-17), new(146,49), new(183,86), new(237,86), new(316,7), new(316,-14)]
    ];
    static readonly Vector2[] Nodes = [new(161,143), new(201,143), new(258,86), new(324,86), new(190,231),
        new(196,111), new(146,32), new(308,119), new(234,175), new(354,153)];

    readonly CanvasDevice _device;
    readonly CanvasGeometry _clip;
    readonly CanvasStrokeStyle _round;
    readonly CanvasLinearGradientBrush _trail;
    readonly CanvasRadialGradientBrush _shade;
    readonly Dictionary<Color, CanvasRadialGradientBrush> _spots = [];
    readonly Dictionary<Color, CanvasImageBrush> _edges = [];
    readonly List<IDisposable> _owned = [];
    readonly (CanvasGeometry Path, float Length, double Phase)[] _routes;
    readonly Color _gold, _amber, _hot, _base;
    readonly float _width, _height;

    static Color Rgb(uint rgb, float opacity = 1) => Color.FromArgb((byte)Round(Math.Clamp(opacity, 0, 1) * 255),
        (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    static Color Alpha(Color c, float opacity) => Color.FromArgb((byte)Round(Math.Clamp(opacity, 0, 1) * 255), c.R, c.G, c.B);
    static CanvasGradientStop Stop(float at, Color color) => new() { Position = at, Color = color };
    static float Fract(double n) => (float)(n - Math.Floor(n));
    static float Smooth(float end, float value)
    {
        float u = Math.Clamp(value / end, 0, 1);
        return u * u * (3 - 2 * u);
    }

    public BranchArt(CanvasDevice device, int width, int height, bool dark)
    {
        _device = device;
        _width = width; _height = height;
        _gold = Rgb(dark ? 0xffd06bu : 0xc28100u);
        _amber = Rgb(dark ? 0xffb431u : 0xc67300u);
        _hot = Rgb(dark ? 0xfff3bau : 0x995000u);
        _base = Rgb(dark ? 0x27292du : 0xfafaf9u);
        _clip = Own(CanvasGeometry.CreateRoundedRectangle(device, 0, 0, width, height, 32, 32));
        _round = Own(new CanvasStrokeStyle { StartCap = CanvasCapStyle.Round, EndCap = CanvasCapStyle.Round, LineJoin = CanvasLineJoin.Round });
        _trail = Own(new CanvasLinearGradientBrush(device, [Stop(0, Rgb(0xffad16, 0)),
            Stop(.65f, Rgb(0xffc041, .627f)), Stop(1, dark ? Rgb(0xffedaf) : _hot)]));
        _shade = Own(new CanvasRadialGradientBrush(device, [Stop(0, _base), Stop(.52f, _base), Stop(1, Alpha(_base, 0))]));
        _routes = Tracks.Select((points, i) =>
        {
            var curve = Own(Route(points));
            double phase = Fract(Math.Sin((i + 12) * 78.233 + 4.34) * 43758.5453);
            return (curve, curve.ComputePathLength(), phase);
        }).ToArray();
    }

    T Own<T>(T resource) where T : IDisposable { _owned.Add(resource); return resource; }
    public void Dispose()
    {
        for (int i = _owned.Count - 1; i >= 0; i--) _owned[i].Dispose();
        _owned.Clear();
    }

    CanvasGeometry Route(Vector2[] points)
    {
        static Vector2 Toward(Vector2 a, Vector2 b) => Vector2.Lerp(a, b, Min(.46f, 23 / Vector2.Distance(a,b)));
        using var path = new CanvasPathBuilder(_device);
        path.BeginFigure(points[0]);
        for (int i = 1; i < points.Length - 1; i++)
        {
            path.AddLine(Toward(points[i], points[i-1]));
            path.AddQuadraticBezier(points[i], Toward(points[i], points[i+1]));
        }
        path.AddLine(points[^1]);
        path.EndFigure(CanvasFigureLoop.Open);
        return CanvasGeometry.CreatePath(path);
    }

    static void Ellipse(CanvasDrawingSession ds, CanvasRadialGradientBrush brush, float x, float y, float rx, float ry, float opacity)
    {
        brush.Center = new(x, y); brush.RadiusX = rx; brush.RadiusY = ry; brush.Opacity = opacity;
        ds.FillEllipse(x, y, rx, ry, brush);
    }
    void Spot(CanvasDrawingSession ds, float x, float y, float rx, float ry, Color color, float alpha)
    {
        if (!_spots.TryGetValue(color, out var brush))
            _spots[color] = brush = Own(new CanvasRadialGradientBrush(_device, [Stop(0, color),
                Stop(.36f, Alpha(color, .537f)), Stop(1, Alpha(color, 0))]));
        Ellipse(ds, brush, x, y, rx, ry, alpha);
    }

    void Pulse(CanvasDrawingSession ds, int i, float phase, float tail, float width, float opacity)
    {
        var (path, length, _) = _routes[i];
        float distance = phase * (length + tail) - tail * .32f;
        if (distance <= 0) return;
        float start = Max(0, distance - tail), end = Min(length, distance);
        float fade = opacity * Min(end / 14, 1 - (distance - end) / tail);
        // Distance along the curve keeps each spark moving evenly through forks and tight bends.
        var a = path.ComputePointOnPath(start);
        var b = path.ComputePointOnPath(end);
        using var section = new CanvasPathBuilder(_device);
        section.BeginFigure(a);
        for (int j = 1; j < 18; j++) section.AddLine(path.ComputePointOnPath(start + (end - start) * j / 18));
        section.AddLine(b); section.EndFigure(CanvasFigureLoop.Open);
        using var ray = CanvasGeometry.CreatePath(section);
        _trail.StartPoint = a; _trail.EndPoint = b;
        _trail.Opacity = .09f * fade; ds.DrawGeometry(ray, _trail, width * 5, _round);
        _trail.Opacity = .23f * fade; ds.DrawGeometry(ray, _trail, width * 2.6f, _round);
        _trail.Opacity = fade; ds.DrawGeometry(ray, _trail, width, _round);
        if (distance >= length) return;
        float r = width * 1.24f, light = fade * Smooth(12, length - distance);
        Spot(ds, b.X, b.Y, 9*r, 9*r, _amber, .26f * light);
        Spot(ds, b.X, b.Y, 3*r, 3*r, _gold, .6f * light);
        ds.FillCircle(b, r, Alpha(_hot, light));
        if (r <= 1.5f) return;
        ds.DrawLine(b.X-3.7f*r, b.Y, b.X+3.7f*r, b.Y, Alpha(_hot, .6f * light), .6f);
        ds.DrawLine(b.X, b.Y-2.15f*r, b.X, b.Y+2.15f*r, Alpha(_hot, .56f * light), .55f);
    }

    void Branches(CanvasDrawingSession ds, double time, float alpha)
    {
        ds.Transform = Matrix3x2.CreateScale(_width / 460, _height / 302);
        float t = (float)time;
        Spot(ds, 220+62*Sin(t*1.26f), 119, 192, 183, Rgb(0x995008), .24f*alpha);
        Spot(ds, 168, 210+38*Cos(t*1.57f), 122, 165, Rgb(0xffad17), .08f*alpha);
        for (int i = 0; i < _routes.Length; i++)
        {
            var (path, _, phase) = _routes[i];
            bool major = i % 3 == 0, fine = i % 2 == 1;
            ds.DrawGeometry(path, Alpha(fine ? _amber : _gold, (major ? .27f : .17f)*alpha), fine ? .95f : 1.45f, _round);
            Pulse(ds, i, Fract(time * (.285 + i * .006) + phase), 95, major ? 1.85f : 1.29f, .92f*alpha);
            if (major) Pulse(ds, i, Fract(time * .285 + phase + .54), 60, 1.3f, .76f*alpha);
        }
        for (int i = 0; i < Nodes.Length; i++)
        {
            var p = Nodes[i];
            float glow = Pow(.5f + .5f * Cos(3*t-i*1.47f), 3);
            Spot(ds, p.X, p.Y, 19, 19, _amber, .32f*glow*alpha);
            ds.FillCircle(p, 3.4f, Alpha(_base, alpha));
            ds.DrawCircle(p, 3.3f, Alpha(_amber, alpha), 1.25f);
            ds.FillCircle(p, 2.25f, Alpha(_hot, glow*alpha));
        }
        ds.Transform = Matrix3x2.Identity;
    }

    // A small cached angular texture supplies the two light peaks. Only its transform
    // rotates. The actual stroke and its blur follow the card corners at any aspect ratio.
    CanvasImageBrush Edge(Color color)
    {
        const int size = 256;
        ReadOnlySpan<(float Position, int Alpha)> stops =
            [(0,38),(.19f,22),(.33f,52),(.45f,190),(.475f,255),(.499f,38),(.5f,38)];
        var pixels = new byte[size * size * 4];
        for (int y = 0, n = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float p = Atan2(y-127.5f, x-127.5f) / Tau;
            if (p < 0) p += .5f;
            int j = 1;
            while (j < stops.Length-1 && p > stops[j].Position) j++;
            var a = stops[j-1]; var b = stops[j];
            int opacity = (int)Round(a.Alpha + (b.Alpha-a.Alpha)*(p-a.Position)/(b.Position-a.Position));
            pixels[n++] = (byte)(color.B * opacity / 255);
            pixels[n++] = (byte)(color.G * opacity / 255);
            pixels[n++] = (byte)(color.R * opacity / 255);
            pixels[n++] = (byte)opacity;
        }
        var bitmap = Own(CanvasBitmap.CreateFromBytes(_device, pixels, size, size, DirectXPixelFormat.B8G8R8A8UIntNormalized));
        return Own(new CanvasImageBrush(_device, bitmap));
    }

    void Rim(CanvasDrawingSession ds, float t, Color color, float strength)
    {
        if (!_edges.TryGetValue(color, out var brush)) _edges[color] = brush = Edge(color);
        brush.Transform = Matrix3x2.CreateTranslation(-128, -128)
            * Matrix3x2.CreateScale(Sqrt(_width*_width + _height*_height) / 254)
            * Matrix3x2.CreateRotation(t*.72f) * Matrix3x2.CreateTranslation(_width/2, _height/2);
        brush.Opacity = strength;
        using var stroke = new CanvasCommandList(_device);
        using (var pen = stroke.CreateDrawingSession())
            pen.DrawRoundedRectangle(1, 1, _width-2, _height-2, 31, 31, brush, 1.7f);
        using var glow = new GaussianBlurEffect { BlurAmount = 2.75f, Source = stroke };
        ds.DrawImage(glow);
        ds.DrawImage(stroke);
    }

    public void Draw(CanvasDrawingSession ds, double time, int rows, float rowHeight, Build? finished, int index, float age)
    {
        using var clip = ds.CreateLayer(1, _clip);
        float alpha = finished == null ? Smooth(.26f, (float)time) : 1 - Smooth(.48f, age);
        float left = _width < 430 ? 18 : 24, split = 62 + rows * rowHeight;
        if (alpha > 0)
        {
            Branches(ds, time, alpha*.94f);
            Rim(ds, (float)time, _gold, .8f*alpha);
            Spot(ds, _width-105, (split+_height)/2, 137, 102, _base, .77f*alpha);
        }
        if (finished != null)
        {
            Color tone = finished.Failed ? Rgb(0xff9b84) : Rgb(0x6cdcc6);
            float fade = 1-Smooth(.57f, age-.83f), k = Smooth(1.11f, age);
            float x = left+10, y = 57+(index+.5f)*rowHeight;
            Spot(ds, x, y, 118+k*283, 92+k*219, tone, .21f*(1-k)*fade);
            ds.DrawCircle(x, y, 11+k*385, Alpha(tone, .45f*(1-k)*fade), 1.6f);
            Rim(ds, 2.4f+age, tone, .96f*fade);
        }
        // Dim the moving artwork under text without shading the interactive foreground.
        Ellipse(ds, _shade, 69,33,105,40,.75f);
        Ellipse(ds, _shade, _width-64,33,94,36,.75f);
        for (int i = 0; i < rows; i++)
        {
            float y = 57+(i+.5f)*rowHeight;
            Ellipse(ds, _shade, left+57,y+10,128,44,.79f);
            Ellipse(ds, _shade, _width-left-30,y,84,32,.8f);
        }
        float middle = (split+_height)/2;
        Ellipse(ds, _shade, left+45,middle-20,97,71,.75f);
        Ellipse(ds, _shade, left+50,middle+16,105,51,.78f);
    }
}
