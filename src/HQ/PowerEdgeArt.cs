using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Microsoft.Graphics.Canvas.Geometry;
using System.Numerics;
using Windows.UI;
using static System.MathF;

namespace HQ;

internal sealed class PowerEdgeArt : IDisposable
{
    const float Radius = 32, Inset = .85f, Bend = Radius - Inset;
    readonly CanvasDevice _device;
    readonly CanvasGeometry _clip;
    readonly float _w, _h;
    Palette? _palette;

    public PowerEdgeArt(CanvasDevice device, int width, int height)
    {
        _device = device;
        _w = width; _h = height;
        _clip = CanvasGeometry.CreateRoundedRectangle(device, 0, 0, _w, _h, Radius, Radius);
    }

    static float Opacity(float n) => Math.Clamp(n, 0, 1);
    static Color Alpha(Color c, float a) => Color.FromArgb((byte)Round(255 * Opacity(a)), c.R, c.G, c.B);
    static CanvasGradientStop Stop(float p, Color c, float a = 1) => new() { Position = p, Color = Alpha(c, a) };

    // Reuse brushes across frames, including the full gold and red ranges.
    sealed class Palette : IDisposable
    {
        public readonly Color Color;
        public readonly CanvasLinearGradientBrush Side;
        public readonly CanvasRadialGradientBrush Corner, Glow, Light, Edge, Tip;

        public Palette(CanvasDevice device, PowerTone tone)
        {
            var c = Color = tone.Edge;
            var lit = tone.Highlight;
            CanvasGradientStop[] wash = [Stop(0,c,.25f), Stop(.05f,c,.17f), Stop(.15f,c,.095f),
                Stop(.33f,c,.056f), Stop(.66f,c,.018f), Stop(1,c,0)];
            Side = new(device, wash);
            Corner = new(device, wash.Reverse().Select(s => new CanvasGradientStop
                { Position = 1 - s.Position, Color = s.Color }).ToArray()) { RadiusX = Radius, RadiusY = Radius };
            Glow = new(device, [Stop(0,c), Stop(.38f,c,.43f), Stop(1,c,0)]);
            Light = new(device, [Stop(0,lit), Stop(.38f,lit,.43f), Stop(1,lit,0)]);
            Edge = new(device, [Stop(0,lit), Stop(.16f,c,.845f), Stop(1,c,0)]);
            Tip = new(device, [Stop(0,Windows.UI.Color.FromArgb(255,255,252,232)), Stop(1,lit,0)]);
        }

        public void Dispose()
        {
            Side.Dispose(); Corner.Dispose(); Glow.Dispose(); Light.Dispose(); Edge.Dispose(); Tip.Dispose();
        }
    }

    // Traverse the real perimeter in DIPs so a resized card keeps circular corners.
    Vector2 Orbit(double turn)
    {
        float u = (float)(turn - Math.Floor(turn)) * 2;
        float h = _w / 2 - Radius, v = _h - 2 * Radius, arc = PI * Bend / 2;
        float s = (u < 1 ? u : 2 - u) * (2 * h + v + 2 * arc);
        float x, y;
        if (s < h) { x = s; y = _h - Inset; }
        else if ((s -= h) < arc)
        {
            float a = PI / 2 - s / Bend;
            x = h + Bend * Cos(a); y = _h - Radius + Bend * Sin(a);
        }
        else if ((s -= arc) < v) { x = _w / 2 - Inset; y = _h - Radius - s; }
        else if ((s -= v) < arc)
        {
            float a = s / Bend;
            x = h + Bend * Cos(a); y = Radius - Bend * Sin(a);
        }
        else { x = h - (s - arc); y = Inset; }
        return new(_w / 2 + (u < 1 ? x : -x), y);
    }

    void Bloom(CanvasDrawingSession ds, Palette p, float strength)
    {
        const float r = Radius;
        p.Side.Opacity = p.Corner.Opacity = Opacity(strength);
        void Side(float x, float y, float w, float h, Vector2 start, Vector2 end)
        {
            p.Side.StartPoint = start; p.Side.EndPoint = end;
            ds.FillRectangle(x, y, w, h, p.Side);
        }
        Side(r, 0, _w-2*r, r, new(0,0), new(0,r));
        Side(r, _h-r, _w-2*r, r, new(0,_h), new(0,_h-r));
        Side(0, r, r, _h-2*r, new(0,0), new(r,0));
        Side(_w-r, r, r, _h-2*r, new(_w,0), new(_w-r,0));
        for (int i = 0; i < 4; i++)
        {
            bool left = (i & 1) == 0, top = i < 2;
            p.Corner.Center = new(left ? r : _w-r, top ? r : _h-r);
            ds.FillRectangle(left ? 0 : _w-r, top ? 0 : _h-r, r, r, p.Corner);
        }
        ds.DrawRoundedRectangle(Inset, Inset, _w-2*Inset, _h-2*Inset, Bend, Bend, Alpha(p.Color, strength*.63f), 1.35f);
    }

    static void Haze(CanvasDrawingSession ds, CanvasRadialGradientBrush b, Vector2 center, float rx, float ry, float alpha)
    {
        b.Center = center; b.RadiusX = rx; b.RadiusY = ry; b.Opacity = Opacity(alpha);
        ds.FillEllipse(center.X, center.Y, rx, ry, b);
    }

    void Glint(CanvasDrawingSession ds, Palette p, Vector2 center, float power)
    {
        Haze(ds, p.Glow, center, 121.9f, 121.9f, .16f*power);
        Haze(ds, p.Glow, center, 39.1f, 39.1f, .27f*power);
        Haze(ds, p.Light, center, 9, 9, .33f*power);
        void Highlight(CanvasRadialGradientBrush b, float radius, float alpha, float width)
        {
            b.Center = center; b.RadiusX = b.RadiusY = radius; b.Opacity = Opacity(alpha);
            ds.DrawRoundedRectangle(Inset, Inset, _w-2*Inset, _h-2*Inset, Bend, Bend, b, width);
        }
        Highlight(p.Edge, 141.45f, power*1.16f, 1.85f);
        Highlight(p.Tip, 24.15f, power, 1.22f);
    }

    public void Draw(CanvasDrawingSession ds, PowerTone tone, Vector2 marker, double time)
    {
        if (_palette == null || _palette.Color != tone.Edge)
        {
            _palette?.Dispose();
            _palette = new Palette(_device, tone);
        }
        using var clip = ds.CreateLayer(1, _clip);
        var p = _palette;
        float k = tone.Strength, t = (float)time;
        Bloom(ds, p, k*.96f);
        Haze(ds, p.Glow, new(_w-42, _h*.55f), 196, 230, .08f*k);
        float glow = k * (1+.07f*Sin(t*1.85f));
        double turn = .168 + time / 10.6;
        Glint(ds, p, Orbit(turn), glow*1.22f);
        Glint(ds, p, Orbit(turn+.5), glow*1.18f);
        float beat = k * (.92f+.08f*Sin(t*2.35f));
        Haze(ds, p.Glow, marker, 66, 62, beat*.16f);
        Haze(ds, p.Glow, marker, 25, 25, beat*.4f);
    }

    public void Dispose() { _palette?.Dispose(); _clip.Dispose(); }
}
