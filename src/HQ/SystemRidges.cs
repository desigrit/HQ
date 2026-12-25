using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Microsoft.Graphics.Canvas.Geometry;
using System.Numerics;
using Windows.UI;
using static System.MathF;
using Align = Microsoft.Graphics.Canvas.Text.CanvasHorizontalAlignment;

namespace HQ;

internal sealed partial class SystemFace
{
    void Ridgelines(CanvasDrawingSession ds)
    {
        float group = !_compact || !_network ? _w : _compute.Length == 0 ? 0 : _w * .5f;
        float height = _compact ? _h : _h - Footer;
        float x = _compact ? 12 : Margin;
        for (int j = 0; j < _compute.Length; j++)
        {
            int k = _compute[j];
            float step = (height - 8) / _compute.Length, cy = 4 + step * (j + .5f);
            float labelWidth = _w < 420 ? 125 : 140;
            float size = Min(21, step * .69f);
            Text(ds, Labels[k], x, cy, 68, size, _colors[k]);
            Text(ds, Reading(k), x + 54, cy, labelWidth - 54, Min(_w < 420 ? 22 : 26, step * .82f), _ink, Align.Right);
            float start = x + labelWidth + 13, h = Min(116, step * .84f);
            Trace(ds, k, start, cy - h / 2, group - start - x, h, _colors[k], 4);
        }
        if (!_network) return;
        NetworkRidges(ds, group, height);
    }

    void NetworkRidges(CanvasDrawingSession ds, float group, float height)
    {
        if (!_compact && _compute.Length != 0)
        {
            ds.DrawLine(Margin, height, _w - Margin, height, _line);
            Rates(ds, Margin, height, _w - 2 * Margin, Footer - 4);
            return;
        }

        // Mirror incoming and outgoing traffic around a shared zero line.
        float w = _compact ? _w - group : _w, left = _compact ? group : 0;
        if (_compact && group > 0) ds.DrawLine(left, 14, left, _h - 14, _line);
        bool stack = w < 525;
        float mid = stack ? _h * .67f : _h / 2;
        float plot = left + (stack ? Margin : 178), span = w - 2 * (plot - left);
        float amplitude = stack ? _h * .26f : Min(82, _h * .37f);
        for (int j = 0; j < 2; j++)
        {
            int k = 3 + j;
            float l = stack ? left + Margin + j * w / 2 : j == 0 ? left + 23 : left + w - 147;
            float y = stack ? _h * .18f : _h / 2;
            Arrow(ds, k, l + 7, y - 15, 17);
            Text(ds, Labels[k], l + 25, y - 15, 115, 18, _muted);
            Text(ds, Reading(k), l, y + 14, 140, 24, _ink);
            float direction = j == 0 ? 1 : -1;
            Trace(ds, k, plot, mid - direction * (amplitude + 3), span, direction * amplitude, _colors[k], 1);
        }
        ds.DrawLine(plot, mid, plot + span, mid, _line);
    }

    // Each continuous segment gets an independent contour and wash. The right
    // edge is anchored to the newest sample, so an unfilled day stays empty.
    void Trace(CanvasDrawingSession ds, int k, float x, float y, float w, float h, Color col, int contours)
    {
        if (w <= 0 || h == 0) return;
        float bottom = y + h;
        double slide = _style == MeterStyle.Ridgelines && _history.Length > 1
            ? (1 - _progress) * Math.Min(1, (_history[^1].At - _history[^2].At).TotalSeconds) : 0;
        using var clip = ds.CreateLayer(1, new Rect(x, Min(y, bottom) - 10, w + 11, Abs(h) + 20));
        Vector2 At(int j)
        {
            var sample = _history[j];
            double age = (_history[^1].At - sample.At).TotalSeconds;
            float value = (float)Load(sample, k) / (k >= 3 ? _speed : 100);
            if (slide > 0 && j == _history.Length - 1 && double.IsFinite(Load(_history[j - 1], k)))
            {
                float previous = (float)Load(_history[j - 1], k) / (k >= 3 ? _speed : 100);
                value = previous + (value - previous) * _progress;
            }
            return new(x + w * (1 - (float)Math.Max(0, age - slide) / _seconds), bottom - h * Math.Clamp(value, 0, 1));
        }
        float sign = Sign(h);
        for (int j = 0; j < _history.Length;)
        {
            if (!double.IsFinite(Load(_history[j], k))) { j++; continue; }
            int first = j;
            while (j + 1 < _history.Length && double.IsFinite(Load(_history[j + 1], k))) j++;
            int last = j++;
            var start = At(first);
            var tip = At(last);
            if (last > first)
            {
                using var stroke = new CanvasPathBuilder(ds);
                using var area = new CanvasPathBuilder(ds);
                stroke.BeginFigure(start);
                area.BeginFigure(start.X, bottom); area.AddLine(start);
                var p = start;
                for (int n = first + 1; n <= last; n++)
                {
                    var pt = At(n);
                    float cx = (pt.X + p.X) / 2;
                    var a = new Vector2(cx, p.Y); var b = new Vector2(cx, pt.Y);
                    stroke.AddCubicBezier(a, b, pt); area.AddCubicBezier(a, b, pt);
                    p = pt;
                }
                stroke.EndFigure(CanvasFigureLoop.Open);
                area.AddLine(tip.X, bottom); area.EndFigure(CanvasFigureLoop.Closed);
                using var curve = CanvasGeometry.CreatePath(stroke);
                if (contours > 0)
                {
                    using var fill = CanvasGeometry.CreatePath(area);
                    using var brush = new CanvasLinearGradientBrush(ds, Alpha(col, .48f), Alpha(col, .016f))
                    { StartPoint = new(x, y), EndPoint = new(x, bottom) };
                    ds.FillGeometry(fill, brush);
                    for (int n = 1; n <= contours; n++)
                        ds.DrawGeometry(curve, 0, sign * n * Min(3, Abs(h) * .06f), Alpha(col, .36f - .065f * n), 1);
                }
                ds.DrawGeometry(curve, contours > 0 ? col : Alpha(col, .65f), contours > 0 ? 1.95f : 1.12f);
            }
            if (contours == 4 || first == last)
            {
                if (contours == 4 && last == _history.Length - 1)
                {
                    ds.FillCircle(tip, 10, Alpha(col, .08f));
                    ds.FillCircle(tip, 6, Alpha(col, .15f));
                }
                ds.FillCircle(tip, contours == 4 ? 3.7f : 1.3f, col);
            }
        }
    }
}
