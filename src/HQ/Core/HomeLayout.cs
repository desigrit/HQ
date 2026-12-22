namespace HQ;

public enum LampAction { None, Toggle, Palette }

public static class HomeLayout
{
    public const double Inset = 18, Gap = 10;
    public static int Columns(double width) => Math.Max(1, (int)((width - 2 * Inset + Gap) / 270));
    public static int WidthForColumns(int columns) => (int)(270 * columns + 2 * Inset - Gap);
    public static int MaxRows(double height) => height > 450 ? 4 : height >= 274 ? 3 : 2;
    public static int Rows(double height, int columns, int pins) =>
        Math.Clamp((pins + columns - 1) / columns, 2, MaxRows(height));

    public static double ButtonWidth(double width, int total, int countInRow)
    {
        // A lone favorite stays compact in a multi-column card. In a single column
        // every button goes all the way to the trailing inset.
        if (total == 1 && Columns(width) > 1) return Math.Min(286, width - 2 * Inset);
        return (width - 2 * Inset - (countInRow - 1) * Gap) / countInRow;
    }

    public static LampAction Tap(double x, double y, double width, double height,
        bool hasPalette, double sceneWidth, bool dragged)
    {
        if (dragged || x < 0 || x > width || y < 0 || y > height) return LampAction.None;
        double baseline = height / 2 + (height < 77 ? 12 : 16);
        double right = Math.Min(width - 86, Math.Max(112, 105 + sceneWidth + 6));
        return hasPalette && x >= 66 && x < right && y >= height / 2 - 4 && Math.Abs(y - baseline) <= 23
            ? LampAction.Palette : LampAction.Toggle;
    }
}
