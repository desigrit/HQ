using Windows.UI;

namespace HQ;

// Visual thresholds only. The meter and history always use the original watts.
internal readonly record struct PowerTone(Color Edge, float Strength)
{
    public const double Start = 400, Gold = 500, Orange = 700, Red = 900;
    static readonly Color Yellow = Color.FromArgb(255, 255, 201, 60);
    static readonly Color Tangerine = Color.FromArgb(255, 255, 131, 29);
    static readonly Color Scarlet = Color.FromArgb(255, 255, 64, 56);
    public Color Highlight => Mix(Edge, Color.FromArgb(255, 255, 247, 232), .73);

    public static Color Mix(Color a, Color b, double t)
    {
        t = Math.Clamp(t, 0, 1);
        byte Channel(byte x, byte y) => (byte)Math.Round(x + (y - x) * t, MidpointRounding.AwayFromZero);
        return Color.FromArgb(255, Channel(a.R, b.R), Channel(a.G, b.G), Channel(a.B, b.B));
    }

    public static double Smooth(double t)
    {
        t = Math.Clamp(t, 0, 1);
        return t * t * (3 - 2 * t);
    }

    static double Blend(double t) => .42 * Math.Clamp(t, 0, 1) + .58 * Smooth(t);

    public static PowerTone At(double watts)
    {
        if (!double.IsFinite(watts) || watts <= Start) return new(Yellow, 0);
        double k = Math.Clamp((watts - Start) / (Red - Start), 0, 1);
        double hot = (watts - Orange) / (Red - Orange);
        Color color = watts <= Orange ? Mix(Yellow, Tangerine, Blend((watts - Gold) / (Orange - Gold)))
            : Mix(Tangerine, Scarlet, Blend(hot));
        return new(color, (float)((k + .14 * k * (1 - k)) * (1 + .13 * Smooth(hot))));
    }
}
