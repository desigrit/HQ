namespace HQ;

public readonly record struct Box(int X, int Y, int Width, int Height)
{
    public int Area => Width * Height;
    public bool Intersects(Box other) => X < other.X + other.Width && X + Width > other.X
        && Y < other.Y + other.Height && Y + Height > other.Y;
}

public static partial class Layout
{
    public static readonly string[] Titles = ["Live captions", "Home", "Now playing", "Shelly plug", "Weather", "System info", "GitHub", "Azure"];
    public const int Count = 8, Shelly = 3, GitHub = 6, Azure = 7, StripControls = 202;
    public const int DimmerExpansion = 348;
    public static string Time(DateTime now) => now.ToString("h:mm tt", System.Globalization.CultureInfo.InvariantCulture);
    public static int Mask(Tile[] tiles) => Enumerable.Range(0, Count).Sum(i => tiles[i].Enabled ? 1 << i : 0);
    const int Gap = 16, Span = 1884, Base = 345, Top = 84, Height = 620;
    public const int MinHeight = 244;
    static int Limit(double x, int min, int max) => Math.Clamp((int)Math.Round(x), min, max);

    // Keep tile IDs stable for services, visibility masks and per-card settings.
    static bool HasOrder(Tile[] tiles) => tiles.All(t => t.Position is >= 0 and < Count)
        && tiles.Select(t => t.Position).Distinct().Count() == Count;

    public static int[] Order(Tile[] tiles)
    {
        var ids = Enumerable.Range(0, Count);
        return (HasOrder(tiles) ? ids.OrderBy(i => tiles[i].Position) : ids).ToArray();
    }

    public static bool Swap(Tile[] tiles, int source, int target)
    {
        if (source == target || (uint)source >= Count || (uint)target >= Count ||
            !tiles[source].Enabled || !tiles[target].Enabled) return false;
        if (!HasOrder(tiles))
        {
            // A four- or five-card layout may already have been balanced into
            // a different order. Start from what the user sees, leaving holes
            // for hidden cards so bringing them back preserves their places.
            var boxes = Arrange(tiles);
            var visible = boxes.OrderBy(p => p.Value.Y != Top).ThenBy(p => p.Value.X)
                .Select(p => p.Key).ToArray();
            int next = 0;
            for (int slot = 0; slot < tiles.Length; slot++)
                tiles[tiles[slot].Enabled ? visible[next++] : slot].Position = slot;
        }
        (tiles[source].Position, tiles[target].Position) = (tiles[target].Position, tiles[source].Position);
        (tiles[source].Bottom, tiles[target].Bottom) = (tiles[target].Bottom, tiles[source].Bottom);
        return true;
    }

    public static int DropTarget(Dictionary<int, Box> boxes, int source, double x, double y)
    {
        foreach (var (id, b) in boxes)
            if (source != id && x >= b.X && x < b.X + b.Width && y >= b.Y && y < b.Y + b.Height)
                return id;
        return -1;
    }

    public static Dictionary<int, Box> Arrange(Tile[] tiles, bool listening = false, int pins = 0)
    {
        int mask = Mask(tiles);
        if (mask == 0) return [];
        if (listening && tiles[0].Enabled) return Solve(tiles, mask, true, null);
        // Recalculate from the saved proportions every time. Never round-trip the projected rectangles.
        double[]? area = null;
        var last = tiles.SelectMany(t => new[] { (t.OrderW, t.SetW), (t.OrderH, t.SetH) }).Max();
        const int allMask = (1 << Count) - 1;
        int origin = last.Item1 == 0 ? 0 : last.Item2 & allMask;
        // Preserve the six- and seven-card geometry when optional cards are hidden.
        int baseline = mask | ((1 << GitHub) - 1);
        if (origin == 0) origin = baseline;
        if (mask != baseline || (origin != baseline && (origin & baseline) == origin))
        {
            var all = Solve(tiles, baseline, false, null);
            area = Enumerable.Range(0, Count).Select(i => (double)all.GetValueOrDefault(i).Area).ToArray();
            if (origin != mask && origin != baseline && (origin & baseline) == origin)
            {
                var basis = Solve(tiles, origin, false, area);
                double ratio = basis.Keys.Sum(i => area[i]) / basis.Values.Sum(b => b.Area);
                foreach (var (id, b) in basis) area[id] = ratio * b.Area;
            }
        }
        return Solve(tiles, mask, false, area, pins);
    }

    static Dictionary<int, Box> Solve(Tile[] t, int mask, bool live, double[]? area, int pins = 0)
    {
        Dictionary<int, Box> rects = [];
        bool strip = live && (mask & 32) != 0;
        int y = strip ? new[] { 86, 104, 126 }[t[5].Size] : Top, height = Top + Height - y;
        if (strip) rects[5] = new(214, 4, 1408 - StripControls, y - 8);
        bool ordered = HasOrder(t);
        int[] ids = Order(t).Where(i => (!strip || i != 5) && (mask & 1 << i) != 0).ToArray();
        bool placed = !live && ids.Length >= 4 && ids.Any(id => t[id].Bottom.HasValue);
        bool Fixed(int i) => !live && t[i].SetW == mask && t[i].W > 0;
        bool Sized(int i) => !live && t[i].SetH == mask && t[i].H > 0;
        int SingleHeight(int i) => Sized(i) ? Math.Clamp(t[i].H, MinHeight, Height) : height;
        double Weight(int i) => area?[i] ?? (t[i].Size switch { 0 => .45, 2 => 1.9, _ => 1 });
        void Row(int[] items, int x, int top, int width, int h)
        {
            if (items.Length == 0) return;
            int remain = width - Gap * (items.Length - 1);
            int[] locked = items.Where(Fixed).OrderByDescending(i => t[i].OrderW).Take(items.Length - 1).ToArray();
            int[] widths = new int[Count];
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
            if (!live && pins > 2 && items.Contains(1) && !Fixed(1))
                FitFavorites(items.Except(locked).ToArray(), widths, h, pins);
            foreach (int i in items) { rects[i] = new(x, top, widths[i], h); x += widths[i] + Gap; }
        }
        void Grid(int[] items, int x, int w)
        {
            if (items.Length < 3) { Row(items, x, y, w, height); return; }
            int n = placed ? RowBreak(t, items) : items.Length == 7 ? 3 : (items.Length + 1) / 2;
            var upper = items[..n]; var lower = items[n..];
            int h = height - Gap;
            double a = upper.Average(Weight), b = lower.Average(Weight);
            int split = Limit(area != null ? h * a / (a + b) : 274 + (h - 548) * a / (a + b), 274, h - 274);
            Row(upper, x, y, w, split); Row(lower, x, y + split + Gap, w, h - split);
            if (!items.Any(Sized)) return;

            // Widths may be staggered. Only cards facing one another share vertical
            // space. Resolve each shared edge independently, including the gutter.
            var sizes = items.ToDictionary(i => i, _ => h - MinHeight);
            foreach (int u in upper)
            foreach (int l in lower)
            {
                var above = rects[u]; var below = rects[l];
                if (above.X + above.Width + Gap <= below.X || below.X + below.Width + Gap <= above.X) continue;
                int edge = split;
                if (Sized(u) && (!Sized(l) || t[u].OrderH >= t[l].OrderH)) edge = t[u].H;
                else if (Sized(l)) edge = h - t[l].H;
                edge = Math.Clamp(edge, MinHeight, h - MinHeight);
                sizes[u] = Math.Min(sizes[u], edge);
                sizes[l] = Math.Min(sizes[l], h - edge);
            }
            foreach (int i in upper) rects[i] = rects[i] with { Height = sizes[i] };
            foreach (int i in lower) rects[i] = rects[i] with { Height = sizes[i], Y = y + height - sizes[i] };
        }
        // Prefer reading order when several arrangements give the same area ratios.
        (int[] Order, double Loss) Split(int[] r, int room)
        {
            if (ordered) return (r, 0);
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
            var other = ids.Where(i => i != 0).ToArray();
            int controls = other.Length > 4 ? 1085 : 718;
            rects[0] = new(18, y, other.Length == 0 ? Span : Span - Gap - controls, height);
            if (other.Length == 2)
            {
                int p = 274 + (int)Math.Round((height - Gap - 548) * Weight(other[0]) / other.Sum(Weight));
                Row(other[..1], 1184, y, 718, p); Row(other[1..], 1184, y + p + Gap, 718, height - p - Gap);
            }
            else Grid(other, 1902 - controls, controls);
        }
        else if (ids.Length == 5 && !placed)
        {
            int side = 0, wide = 0; int[] rest = []; double loss = double.PositiveInfinity;
            var candidates = ordered ? ids.Take(1) : new int[] { 0, 2, 1, 3, 4, 5, GitHub, Azure }.Where(ids.Contains);
            foreach (int i in candidates)
            {
                var r = ids.Where(j => i != j).ToArray();
                double target = (Span - 2 * Gap) * 604 * Weight(i) / (620 * r.Sum(Weight) + 604 * Weight(i));
                int guess = Limit(target, Base, 1162);
                var fit = Split(r, Span - 2 * Gap - guess);
                double cost = fit.Loss + Math.Abs(target - guess) / target;
                if (cost + .004 < loss) { side = i; rest = fit.Order; loss = cost; wide = guess; }
            }
            if (Fixed(side)) wide = Limit(t[side].W, Base, 1162);
            rects[side] = new(18, y, wide, SingleHeight(side));
            Grid(rest, 18 + wide + Gap, Span - wide - Gap);
        }
        else if (ids.Length <= 3)
        {
            Row(ids, 18, y, Span, height);
            foreach (int i in ids) rects[i] = rects[i] with { Height = SingleHeight(i) };
        }
        else Grid(ids.Length == 4 && !placed ? Split(ids, Span - Gap).Order : ids, 18, Span);
        return rects;
    }

    public static (bool Reverse, int Max, int Anchor) Edge(Dictionary<int, Box> boxes, int id, bool vertical)
    {
        var b = boxes[id];
        bool hasSide = boxes.Count == 5 && !boxes.Values.Any(v => v.X == 18 && v.Y > Top);
        bool Side(Box box) => hasSide && box.X == 18;
        if (vertical) return (b.Y > Top, boxes.Count <= 3 || Side(b) ? Height : Height - Gap - MinHeight, 0);
        if (Side(b)) return (false, 1162, 0);
        var peers = boxes.Values.Where(x => !Side(x) && (x.Y == Top) == (b.Y == Top)).OrderBy(x => x.X).ToArray();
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
