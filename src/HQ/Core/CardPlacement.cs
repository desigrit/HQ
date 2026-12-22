namespace HQ;

public static partial class Layout
{
    public const int MaxColumns = (Span + Gap) / (Base + Gap);
    public readonly record struct Slot(bool Bottom, int Index);

    // A row is a preference attached to the card, not a preset tied to a count.
    // Pick the break that moves the fewest visible cards, then favor equal rows.
    static int RowBreak(Tile[] tiles, int[] ids)
    {
        int best = 0, loss = int.MaxValue;
        for (int n = Math.Max(1, ids.Length - MaxColumns); n <= Math.Min(MaxColumns, ids.Length - 1); n++)
        {
            int cost = Math.Abs(ids.Length - 2 * n);
            for (int i = 0; i < ids.Length; i++)
                if (tiles[ids[i]].Bottom is bool lower && lower != (i >= n)) cost += Count;
            if (cost < loss) { best = n; loss = cost; }
        }
        return best;
    }

    // Use the original hit map for the whole gesture, even while the cards move aside.
    public static Slot? FindSlot(Dictionary<int, Box> boxes, int source, double x, double y)
    {
        if (!boxes.ContainsKey(source) || x < 0 || x > 1920 || y < Top || y > Top + Height) return null;
        bool lower = boxes.Count > 3 && y >= Top + Height / 2;
        foreach (var b in boxes.Values)
        {
            if (x < b.X || x >= b.X + b.Width || y < b.Y || y >= b.Y + b.Height) continue;
            lower = b.Y > Top;
            break;
        }
        int index = 0;
        foreach (var (id, b) in boxes)
            if (id != source && (b.Y > Top) == lower && x > b.X + b.Width * .5) index++;
        return new(lower, index);
    }

    public static bool Insert(Tile[] tiles, Dictionary<int, Box> boxes, int source, Slot slot)
    {
        if (!boxes.TryGetValue(source, out var item) || boxes.Count < 2 || (slot.Bottom && boxes.Count <= 3)) return false;
        var visible = boxes.OrderBy(p => p.Value.Y > Top).ThenBy(p => p.Value.X).Select(p => p.Key).ToArray();
        var first = visible.Where(id => boxes[id].Y == Top).ToList();
        var second = visible.Skip(first.Count).ToList();
        var from = item.Y == Top ? first : second;
        var to = slot.Bottom ? second : first;
        int old = from.IndexOf(source);
        from.RemoveAt(old);
        int index = Math.Clamp(slot.Index, 0, to.Count);
        if (from == to && old == index) return false;
        // At capacity, make space on the far side of the insertion point.
        // This also keeps both rows usable when moving their last card.
        if (from != to && (to.Count == MaxColumns || from.Count == 0))
        {
            int displaced = index <= to.Count / 2 ? to.Count - 1 : 0;
            from.Insert(old, to[displaced]);
            to.RemoveAt(displaced);
            if (displaced < index) index--;
        }
        to.Insert(index, source);

        int[] result = [..first, ..second];
        bool rememberRows = boxes.Count > 3 && (from != to || visible.Any(i => tiles[i].Bottom.HasValue));
        var order = Order(tiles);
        int next = 0;
        for (int pos = 0; pos < order.Length; pos++)
        {
            int id = order[pos];
            if (tiles[id].Enabled)
            {
                id = result[next];
                if (rememberRows)
                    tiles[id].Bottom = next >= first.Count;
                next++;
            }
            tiles[id].Position = pos;
        }
        return true;
    }

    static void FitFavorites(int[] available, int[] widths, int height, int pins)
    {
        int rows = HomeLayout.MaxRows(height);
        int wanted = (pins + rows - 1) / rows;
        int spare = available.Where(i => i != 1).Sum(i => widths[i] - Base);
        int columns = Math.Min(wanted, HomeLayout.Columns(widths[1] + spare));
        int needed = HomeLayout.WidthForColumns(columns) - widths[1];
        if (needed <= 0) return;
        // Borrow only the pixels needed for a whole column. Never shrink a
        // neighbor below its touch minimum or take pixels from a locked card.
        foreach (int id in available.Where(i => i != 1))
        {
            int extra = widths[id] - Base;
            if (extra == 0) continue;
            int take = (int)Math.Round((double)needed * extra / spare);
            widths[id] -= take;
            widths[1] += take;
            needed -= take;
            spare -= extra;
        }
    }
}
