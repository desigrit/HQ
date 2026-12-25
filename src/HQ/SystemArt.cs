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
    // A meter's whole interior represents 0 to 100%, including the area behind
    // the type. A small stationary notch at the right shows the window high.
    void Tide(CanvasDrawingSession ds)
    {
        float top = _compact ? 10 : 8, left = _compact ? 6 : Margin;
        float bottom = _compact ? _h - 10 : _h - Footer - 9;
        float group = _compact && _network ? _w * _compute.Length / (_compute.Length + 3) : _w;
        float h = bottom - top;
        for (int j = 0; j < _compute.Length; j++)
        {
            int k = _compute[j];
            float cell = (group - 2 * left + 10) / _compute.Length, w = cell - 10, x = left + j * cell;
            var col = _colors[k];
            float r = Min(_compact ? 17 : 23, w * .21f);
            using var mask = CanvasGeometry.CreateRoundedRectangle(ds, x, top, w, h, r, r);
            ds.FillGeometry(mask, ColorOf(Dark ? "303539" : "EAEDF0"));
            using (ds.CreateLayer(1, mask))
            {
                float fraction = Current(k);
                if (fraction > 0)
                {
                    float level = bottom - fraction * h;
                    float lift = Min(5, h * .046f) * Sin(PI * fraction);
                    // Keep the crest in the same place across consecutive updates.
                    float phase = k * 2 + _wavePhase + _progress * .72f;
                    float distance = _compact ? Abs(level - (top + h * .5f))
                        : Min(Abs(level - (top + h * .23f)), Abs(level - (top + h * .52f)));
                    float contrast = Math.Clamp((distance - 10) / 14, 0, 1);
                    for (int n = 0; n < 2; n++)
                    {
                        float Y(float u) => level + lift * (.72f * Sin(6 * u + phase + n * 2) + .25f * Sin(11 * u - phase + n));
                        using var curve = new CanvasPathBuilder(ds);
                        using var crest = new CanvasPathBuilder(ds);
                        curve.BeginFigure(x, bottom + 1);
                        crest.BeginFigure(x, Y(0));
                        curve.AddLine(x, Y(0));
                        for (int a = 1; a <= 48; a++)
                        {
                            var p = new Vector2(x + w * a / 48, Y(a / 48f));
                            curve.AddLine(p);
                            crest.AddLine(p);
                        }
                        curve.AddLine(x + w, bottom + 1);
                        curve.EndFigure(CanvasFigureLoop.Closed);
                        crest.EndFigure(CanvasFigureLoop.Open);
                        using var water = CanvasGeometry.CreatePath(curve);
                        using var edge = CanvasGeometry.CreatePath(crest);
                        using var fill = new CanvasLinearGradientBrush(ds, Alpha(col, (n == 0 ? .11f : .24f) * (.62f + .38f * contrast)), Alpha(col, .09f))
                        { StartPoint = new(x, level - 1), EndPoint = new(x, bottom + 1) };
                        ds.FillGeometry(water, fill);
                        ds.DrawGeometry(edge, Alpha(col, (n == 0 ? .15f : .58f) * (.1f + .9f * contrast)), 1.35f);
                    }
                }
                float peak = bottom - h * _peak[k];
                if (_peak[k] > fraction + .025f)
                    ds.DrawLine(x + w - 8, peak, x + w, peak, col, 2);
            }
            if (_compact)
            {
                Text(ds, Labels[k], x + 12, top + h / 2, w / 2, 19, _ink);
                Text(ds, Reading(k), x + 5, top + h / 2, w - 18, w < 174 ? 22 : 25, _ink, Align.Right);
            }
            else
            {
                float size = Min(38, Min(w * .32f, h * .26f));
                Text(ds, Labels[k], x, top + h * .23f, w, Min(21, w * .2f), _ink, Align.Center);
                Text(ds, Reading(k), x, top + h * .52f, w, size, _ink, Align.Center);
            }
        }
        if (!_network) return;
        if (_compact)
        {
            float cell = (_w - group) / 2;
            for (int j = 0; j < 2; j++)
            {
                float x = group + j * cell + (cell - 190) / 2;
                Arrow(ds, 3 + j, x + 13, _h / 2, 27);
                Text(ds, Labels[3 + j], x + 48, _h / 2 - 17, 156, 19, _muted);
                Text(ds, Reading(3 + j), x + 48, _h / 2 + 15, 159, 26, _ink);
            }
        }
        else Rates(ds, Margin, _h - Footer, _w - 2 * Margin, Footer - 4);
    }

    void TuningScale(CanvasDrawingSession ds)
    {
        bool cpu = _compute.Contains(0), gpu = _compute.Contains(1);
        float end = _compact ? gpu ? _network ? _w * .50f : _w * .68f : _network ? _w * .65f : _w : _w;
        float footer = gpu || _network ? Math.Clamp(_h * .4f, 75, 126) : 0;
        float topH = _compact || _compute.Length == 0 ? _h : _h - footer;
        float margin = _compact ? 16 : Margin;
        if (cpu || gpu)
        {
            float x = _compact ? 176 : margin + 5, width = end - x - margin - 6;
            float cy = topH / 2;
            int count = width < 350 ? 30 : 50;
            for (int i = 0; i <= count; i++)
            {
                float u = x + width * i / count, mark = i % (count / 5) == 0 ? 12 : i % 5 == 0 ? 7 : 4;
                ds.DrawLine(u, cy - mark, u, cy + mark, mark == 12 ? _muted : _line, 1.45f);
            }
            foreach (int k in _compute)
            {
                if (k == 2) continue;
                int sign = k == 0 ? -1 : 1;
                float y = cy + sign * (_compact ? 21 : Min(49, cy - 14));
                float right = _compact ? 150 : _w - margin;
                Text(ds, Labels[k], margin, y, 66, 20, _colors[k]);
                Text(ds, Reading(k), right - 85, y, 85, _compact ? 24 : 27, _ink, Align.Right);
                if (_values[k] == "N/A") continue;
                float pos = x + Current(k) * width;
                var col = _colors[k];
                float tip = cy + sign * 13;
                ds.DrawLine(pos, cy + sign, pos, tip, col, 3);
                using var marker = CanvasGeometry.CreatePolygon(ds, [new(pos - 5, tip + sign * 6), new(pos + 5, tip + sign * 6), new(pos, tip - sign)]);
                ds.FillGeometry(marker, col);
                float peak = x + _peak[k] * width;
                if (peak > pos + 7) ds.DrawLine(peak, cy + sign * 7, peak, cy + sign * 14, col, 2);
            }
        }
        float rightX = _compact ? end : 0;
        float startY = _compact ? 0 : topH;
        float mid = _compact || _compute.Length == 0 ? _h / 2 : topH + footer / 2;
        if (!_compact && _compute.Length > 0 && (gpu || _network)) ds.DrawLine(margin, topH, _w - margin, topH, _line);
        if (gpu)
        {
            float w = _network ? (_w - rightX) * .46f : _w - rightX;
            float cx = rightX + w / 2;
            if (_compact) ds.DrawLine(rightX, 17, rightX, _h - 17, _line);
            float left = cx - Min(85, w * .42f);
            Text(ds, "VRAM", left, mid - 18, 90, 18, _muted);
            double cap = _history[^1].Capacity;
            string total = cap > 0 && double.IsFinite(cap)
                ? " of " + Format(cap, 0) + " G" : "";
            float size = w < 178 ? 18 : 22;
            Text(ds, Reading(2) + total, left, mid + 15, w - 10, size, _ink);
            rightX += w;
            if (_network) ds.DrawLine(rightX, startY + 14, rightX, _h - 14, _line);
        }
        if (!_network) return;
        float available = _w - rightX;
        for (int j = 0; j < 2; j++)
        {
            int k = 3 + j;
            float y = mid + (j == 0 ? -18 : 18);
            if (available < 265) Rate(ds, k, rightX + 13, y, available - 24, 23);
            else
            {
                Arrow(ds, k, rightX + 25, y, 18);
                Text(ds, Labels[k], rightX + 47, y, 102, 18, _muted);
                Text(ds, Reading(k), rightX + 130, y, available - 149, 22, _ink, Align.Right);
            }
        }
    }

    void SplitFlap(CanvasDrawingSession ds)
    {
        float group = _compact && _network ? _w * _compute.Length / (_compute.Length + 3) : _w;
        float topH = _compact || !_network ? _h : _compute.Length == 0 ? 0 : _h * .52f;
        if (!_compact && _network && topH > 0) ds.DrawLine(Margin, topH, _w - Margin, topH, _line);
        for (int j = 0; j < _compute.Length; j++)
        {
            int k = _compute[j];
            float cell = (group - 14) / _compute.Length, cx = 7 + (j + .5f) * cell;
            Text(ds, Labels[k] + "  " + Unit(k), cx - cell / 2, topH * .215f, cell, 18, _muted, Align.Center);
            Flaps(ds, k, cx, topH * .625f, Min(_compact ? 34 : 45, Min(topH * .38f, cell / (k == 2 ? 3.25f : 2.65f))), cell);
            if (_compact && _network && j == _compute.Length - 1) ds.DrawLine(group, 16, group, _h - 16, _line);
        }
        if (!_network) return;
        float left = _compact ? group : 0, w = (_w - left) / 2, h = _compact ? _h : _h - topH;
        for (int j = 0; j < 2; j++)
        {
            int k = 3 + j;
            float x = left + (j + .5f) * w, y = (_compact ? 0 : topH) + h * .215f;
            Arrow(ds, k, x - 36, y, 17);
            Text(ds, _rateUnit, x - 19, y, 70, 18, _muted);
            Flaps(ds, k, x, (_compact ? 0 : topH) + h * .61f, Min(35, h * .35f), w);
        }
    }

    void Flaps(CanvasDrawingSession ds, int k, float cx, float cy, float size, float cell)
    {
        string value = _values[k];
        var color = ColorOf(k < 2 ? "FFCF65" : "F1EEE4");
        float step = size * .74f, w = step - 3, h = size * 1.29f;
        float x = cx - (value.Length * step - 3) / 2;
        for (int j = 0; j < value.Length; j++, x += step)
        {
            int before = _old[k].Length - value.Length + j;
            char old = before < 0 ? ' ' : _old[k][before];
            ds.FillRoundedRectangle(x, cy - h / 2, w, h, 4, 4, ColorOf("141517"));
            ds.FillRoundedRectangle(x, cy - h / 2, w, h / 2, 3, 3, ColorOf("1E1F21"));
            if (_progress >= 1 || old == value[j] || _old[k] == "N/A" || value == "N/A")
                Text(ds, value[j].ToString(), x, cy - 1, w, size, color, Align.Center);
            else
            {
                void Half(char digit, bool top, float scale)
                {
                    if (scale <= .005f) return;
                    using var clip = ds.CreateLayer(1, new Rect(x, top ? cy - h / 2 : cy, w, h / 2));
                    var original = ds.Transform;
                    ds.Transform = Matrix3x2.CreateScale(1, scale, new Vector2(x, cy)) * original;
                    if (scale < 1) ds.FillRectangle(x, cy - h / 2, w, h, ColorOf("1B1C1F"));
                    Text(ds, digit.ToString(), x, cy - 1, w, size, color, Align.Center);
                    ds.Transform = original;
                }
                Half(value[j], true, 1); Half(old, false, 1);
                float angle = Cos(PI * _progress);
                Half(angle >= 0 ? old : value[j], angle >= 0, Abs(angle));
            }
            ds.DrawLine(x, cy, x + w, cy, Alpha(ColorOf("000000"), .7f), 1);
        }
        // Keep a thin history trace directly under each set of digits.
        float span = Min(cell - 24, Min(112, size * 2.75f));
        Trace(ds, k, cx - span / 2, cy + h / 2 + 3, span, 6, color, 0);
    }
}
