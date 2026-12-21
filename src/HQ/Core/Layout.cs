namespace HQ;

public readonly record struct Box(int X, int Y, int Width, int Height)
{
    public int Area => Width * Height;
    public bool Intersects(Box other) => X < other.X + other.Width && X + Width > other.X
        && Y < other.Y + other.Height && Y + Height > other.Y;
}

public static class Layout
{
    public static readonly string[] Titles = ["Live captions", "Favorite lights", "Now playing", "Shelly plug", "Weather", "PC performance"];
    public static int Mask(Tile[] tiles) => Enumerable.Range(0, 6).Sum(i => tiles[i].Enabled ? 1 << i : 0);
    const int Gap = 16, Span = 1884, Base = 345;
    static int Limit(double x, int min, int max) => Math.Clamp((int)Math.Round(x), min, max);

    public static Dictionary<int, Box> Arrange(Tile[] tiles, bool listening = false)
    {
        int mask = Mask(tiles);
        if (mask == 0) return [];
        if (listening && tiles[0].Enabled) return Solve(tiles, mask, true, null);
        // Recalculate from the saved proportions every time. Never round-trip the projected rectangles.
        double[]? area = null;
        var last = tiles.SelectMany(t => new[] { (t.OrderW, t.SetW), (t.OrderH, t.SetH) }).Max();
        int origin = last.Item1 == 0 ? 63 : last.Item2 & 63;
        if (mask != 63 || origin != 63)
        {
            var all = Solve(tiles, 63, false, null);
            area = Enumerable.Range(0, 6).Select(i => (double)all[i].Area).ToArray();
            if (origin != mask && origin is > 0 and < 63)
            {
                var basis = Solve(tiles, origin, false, area);
                double ratio = basis.Keys.Sum(i => area[i]) / basis.Values.Sum(b => b.Area);
                foreach (var (id, b) in basis) area[id] = ratio * b.Area;
            }
        }
        return Solve(tiles, mask, false, area);
    }

    static Dictionary<int, Box> Solve(Tile[] t, int mask, bool live, double[]? area)
    {
        Dictionary<int, Box> rects = [];
        bool strip = live && (mask & 32) != 0;
        int y = strip ? new[] { 86, 104, 126 }[t[5].Size] : 84, height = 704 - y;
        if (strip) rects[5] = new(184, 4, 1414, y - 8);
        int[] ids = Enumerable.Range(0, strip ? 5 : 6).Where(i => (mask & 1 << i) != 0).ToArray();
        bool Fixed(int i) => !live && t[i].SetW == mask && t[i].W > 0;
        double Weight(int i) => area?[i] ?? (t[i].Size switch { 0 => .45, 2 => 1.9, _ => 1 });
        void Row(int[] items, int x, int top, int width, int h)
        {
            if (items.Length == 0) return;
            int remain = width - Gap * (items.Length - 1);
            int[] locked = items.Where(Fixed).OrderByDescending(i => t[i].OrderW).Take(items.Length - 1).ToArray();
            int[] widths = new int[6];
            int left = items.Length;
            foreach (int i in locked)
            {
                widths[i] = Limit(t[i].W, Base, remain - Base * --left);
                remain -= widths[i];
            }
            if (items.Length == 3 && locked.Length == 1 && locked[0] == items[1] && t[items[1]].Anchor > 0)
            {
                widths[items[0]] = Limit(t[items[1]].Anchor, Base, remain - Base);
                widths[items[2]] = remain - widths[items[0]];
            }
            else
            {
                var free = items.Except(locked).OrderBy(Weight).ToArray();
                double total = free.Sum(Weight);
                foreach (int i in free)
                {
                    double share = Weight(i) / total;
                    var ideal = area == null ? Base + (remain - left * Base) * share : remain * share;
                    widths[i] = left == 1 ? remain : Limit(ideal, Base, remain - (left - 1) * Base);
                    left--; remain -= widths[i]; total -= Weight(i);
                }
            }
            foreach (int i in items) { rects[i] = new(x, top, widths[i], h); x += widths[i] + Gap; }
        }
        void Grid(int[] items, int x, int w)
        {
            if (items.Length < 3) { Row(items, x, y, w, height); return; }
            int n = (items.Length + 1) / 2;
            var upper = items[..n]; var lower = items[n..];
            int h = height - Gap;
            double a = upper.Average(Weight), b = lower.Average(Weight);
            int split = Limit(area != null ? h * a / (a + b) : 274 + (h - 548) * a / (a + b), 274, h - 274);
            if (!live)
            {
                int id = items.Where(i => t[i].SetH == mask && t[i].H > 0).OrderByDescending(i => t[i].OrderH).FirstOrDefault(-1);
                if (id >= 0) split = Limit(upper.Contains(id) ? t[id].H : h - t[id].H, 274, h - 274);
            }
            Row(upper, x, y, w, split); Row(lower, x, y + split + Gap, w, h - split);
        }
        // Prefer reading order when several arrangements give the same area ratios.
        (int[] Order, double Loss) Split(int[] r, int room)
        {
            int[][] orders = [r, [r[0], r[2], r[1], r[3]], [r[0], r[3], r[1], r[2]]];
            var best = r; double loss = double.PositiveInfinity;
            foreach (var seq in orders)
            {
                double target = 604 * seq[..2].Sum(Weight) / seq.Sum(Weight);
                double cost = Math.Abs(target - Limit(target, 274, 330)) / 302;
                foreach (var pair in seq.Chunk(2))
                {
                    double one = room * Weight(pair[0]) / pair.Sum(Weight);
                    cost += Math.Max(0, Base - Math.Min(one, room - one)) / Base;
                }
                if (cost + .002 < loss) { best = seq; loss = cost; }
            }
            return (best, loss);
        }
        if (live)
        {
            var other = ids[1..];
            rects[0] = new(18, y, other.Length == 0 ? Span : 1150, height);
            if (other.Length == 2)
            {
                int p = 274 + (int)Math.Round((height - Gap - 548) * Weight(other[0]) / other.Sum(Weight));
                Row(other[..1], 1184, y, 718, p); Row(other[1..], 1184, y + p + Gap, 718, height - p - Gap);
            }
            else Grid(other, 1184, 718);
        }
        else if (ids.Length == 5)
        {
            int side = 0, wide = 0; int[] rest = []; double loss = double.PositiveInfinity;
            foreach (int i in new int[] { 0, 2, 1, 3, 4, 5 }.Where(ids.Contains))
            {
                var r = ids.Where(j => i != j).ToArray();
                double target = (Span - 2 * Gap) * 604 * Weight(i) / (620 * r.Sum(Weight) + 604 * Weight(i));
                int guess = Limit(target, Base, 1162);
                var fit = Split(r, Span - 2 * Gap - guess);
                double cost = fit.Loss + Math.Abs(target - guess) / target;
                if (cost + .004 < loss) { side = i; rest = fit.Order; loss = cost; wide = guess; }
            }
            if (Fixed(side)) wide = Limit(t[side].W, Base, 1162);
            rects[side] = new(18, y, wide, height);
            Grid(rest, 18 + wide + Gap, Span - wide - Gap);
        }
        else if (ids.Length <= 3) Row(ids, 18, y, Span, height);
        else Grid(ids.Length == 4 ? Split(ids, Span - Gap).Order : ids, 18, Span);
        return rects;
    }

    public static (bool Reverse, int Max, int Anchor) Edge(Dictionary<int, Box> boxes, int id, bool vertical)
    {
        var b = boxes[id];
        if (vertical) return (b.Y > 84, b.Height == 620 ? 0 : 330, 0);
        if (b.Height == 620 && boxes.Count == 5) return (false, 1162, 0);
        var peers = boxes.Values.Where(x => x.Y == b.Y && x.Height == b.Height).OrderBy(x => x.X).ToArray();
        if (peers.Length < 2) return (false, 0, 0);
        int anchor = peers.Length == 3 && peers[1] == b ? peers[0].Width : 0;
        return (peers[^1] == b, peers.Sum(x => x.Width) - Base * (peers.Length - 1) - Math.Max(0, anchor - Base), anchor);
    }
    public static void Resize(Tile[] tiles, int id, bool vertical, int value, int anchor = 0)
    {
        int order = tiles.Max(t => Math.Max(t.OrderW, t.OrderH)) + 1;
        var t = tiles[id];
        if (vertical) { t.SetH = Mask(tiles); t.OrderH = order; t.H = value; }
        else { t.SetW = Mask(tiles); t.OrderW = order; t.W = value; t.Anchor = anchor; }
    }
}
