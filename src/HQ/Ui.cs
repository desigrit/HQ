global using Microsoft.UI.Xaml;
global using Microsoft.UI.Xaml.Automation;
global using Microsoft.UI.Xaml.Controls;
global using Microsoft.UI.Xaml.Controls.Primitives;
global using Microsoft.UI.Xaml.Input;
global using Microsoft.UI.Xaml.Media;
global using Microsoft.UI.Xaml.Media.Animation;
global using Microsoft.UI.Xaml.Shapes;
global using Windows.Foundation;
global using Windows.System;
global using static HQ.Ui;
global using Mark = HQ.CardHeader.Mark;
global using Path = System.IO.Path;
using Windows.UI;
using Microsoft.UI.Text;

namespace HQ;

internal static partial class Ui
{
    public const string Accent = "FFC93C", Black = "26231E", White = "F8F9FA", Clear = "00000000";
    public static bool Dark;
    public static string Bg => Dark ? "101114" : "DFE2E6";
    public static string Card => Dark ? "27292D" : "FAFAF9";
    public static string Ink => Dark ? "F6F7FA" : "202226";
    public static string Muted => Dark ? "BBC0CA" : "545B66";
    public static string Pad => Dark ? "393D44" : "E8EBEF";
    public static string Teal => Dark ? "6CDCC6" : "097A72";
    public static string Purple => Dark ? "C1A6FF" : "7254A6";
    public static string Blue => Dark ? "85C5FF" : "2969A6";
    public static string Orange => Dark ? "F8AE77" : "AC531C";
    public static string Sunno => Dark ? "42B795" : "1F8A70";
    public static string SunnoText => Dark ? "72DABC" : "12634F";
    public static string CaptionFace => Dark ? "212327" : "2B2D31";
    public static string SunnoPad => Dark ? "293D39" : "DEEFE9";
    public static string SunnoOn => Dark ? "10251F" : "FFFFFF";
    public static string EdgeColor => Dark ? "454954" : "C8CDD5";
    public static string MemoryColor => Dark ? "FFD06B" : "874D00";

    public static TextBlock Type(this TextBlock text, ushort weight, int tracking)
    {
        text.FontWeight = new() { Weight = weight };
        text.CharacterSpacing = tracking;
        return text;
    }

    public static Viewbox Wave(bool small, string color)
    {
        double[] heights = small ? [6, 16, 10, 4] : [5, 12, 22, 16, 9, 4];
        var face = new Canvas { Width = small ? 20 : 36, Height = small ? 22 : 28 };
        for (int i = 0; i < heights.Length; i++)
        {
            double x = small ? new double[] { 2, 7, 13, 18 }[i] : 3 + 6 * i;
            face.Children.Add(new Line { X1 = x, X2 = x, Y1 = (face.Height - heights[i]) / 2,
                Y2 = (face.Height + heights[i]) / 2, Stroke = Brush(color), StrokeThickness = small ? 2.5 : 3.2,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
        }
        return new Viewbox { Child = face, IsHitTestVisible = false };
    }

    // Sunno's 48-unit speech bubble, adapted from app/SunnoMark.xaml. See engine/LICENSE.Sunno.txt.
    public static Viewbox SunnoMark()
    {
        var face = new Canvas { Width = 48, Height = 48 };
        var bubble = new PathFigure { StartPoint = new(13, 4), IsClosed = true, IsFilled = true };
        void To(double x, double y) => bubble.Segments.Add(new LineSegment { Point = new(x, y) });
        void Arc(double x, double y) => bubble.Segments.Add(new ArcSegment
        {
            Size = new(9, 9), Point = new(x, y), SweepDirection = SweepDirection.Clockwise
        });
        To(35, 4); Arc(44, 13); To(44, 29); Arc(35, 38);
        To(23.5, 38); To(16.3, 45.8); To(15, 38); To(13, 38);
        Arc(4, 29); To(4, 13); Arc(13, 4);
        face.Children.Add(new Microsoft.UI.Xaml.Shapes.Path
        {
            Data = new PathGeometry { Figures = { bubble } }, Fill = Brush(Sunno), Opacity = .26
        });
        for (int i = 0; i < 3; i++)
            face.At(Round(Sunno, 1.8), 11, 11.2 + i * 8.4, i == 2 ? 16 : 26.4, 3.6);
        return new Viewbox { Child = face, IsHitTestVisible = false };
    }

    public static SolidColorBrush Brush(string hex)
    {
        uint n = Convert.ToUInt32(hex, 16);
        return new(Color.FromArgb(hex.Length == 8 ? (byte)(n >> 24) : (byte)255, (byte)(n >> 16), (byte)(n >> 8), (byte)n));
    }
    public static T At<T>(this Canvas parent, T child, double x, double y, double width, double height) where T : FrameworkElement
    {
        child.Place(x, y, width, height); parent.Children.Add(child); return child;
    }
    public static void Place(this FrameworkElement e, double x, double y, double w, double h)
    {
        Canvas.SetLeft(e, x); Canvas.SetTop(e, y);
        e.Width = Math.Max(0, w); e.Height = Math.Max(0, h);
    }
    public static void Show(this UIElement e, bool on) => e.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
    public static void Named(this DependencyObject e, string name) => AutomationProperties.SetName(e, name);
    public static TextBlock Text(string value, double size, string? color = null, bool strong = false, TextAlignment align = TextAlignment.Left)
        => new()
        {
            Text = value,
            FontSize = size,
            Foreground = Brush(color ?? Ink),
            FontWeight = strong ? FontWeights.SemiBold : new() { Weight = 500 },
            FontFamily = new FontFamily("Segoe UI Variable, Segoe UI"),
            CharacterSpacing = strong ? -25 : -12,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextAlignment = align,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };
    public static TextBlock Label(this Canvas panel, string value, double x, double y, double w, double h, double size, string? color = null, bool strong = false, TextAlignment align = TextAlignment.Left)
    {
        var label = Text(value, size, color, strong, align);
        panel.At(new Grid { Children = { label } }, x, y, w, h); return label;
    }
    public static TextBlock Tabular(this TextBlock text)
    {
        Microsoft.UI.Xaml.Documents.Typography.SetNumeralAlignment(text, FontNumeralAlignment.Tabular);
        return text;
    }
    public static FontIcon Icon(string glyph, double size, string? color = null) => new()
    {
        Glyph = glyph,
        FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
        FontSize = size,
        Foreground = Brush(color ?? Ink),
        IsHitTestVisible = false
    };
    public static Button Btn(string name, Action action, string? glyph = null, double size = 23, string? bg = null, string? color = null, bool iconOnly = false)
    {
        var stack = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        if (glyph != null) stack.Children.Add(Icon(glyph, size, color));
        if (!iconOnly) stack.Children.Add(Text(name, size, color, true));
        var button = new Button
        {
            Background = Brush(bg ?? Pad),
            Foreground = Brush(color ?? Ink),
            Content = stack,
            Padding = new(0),
            BorderThickness = new(0),
            CornerRadius = new(26),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            MinWidth = 0,
            MinHeight = 0,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        button.Named(name);
        Restyle(button, bg ?? Pad, color ?? Ink);
        button.Click += (_, _) => { Activated?.Invoke(button); action(); };
        return button;
    }
    public static void Restyle(Button b, string background, string text)
    {
        b.Background = Brush(background);
        var surface = Brush(background == Clear ? Pad : background).Color;
        var ink = Brush(text).Color;
        SolidColorBrush Blend(double amount)
        {
            byte Mix(byte a, byte z) => (byte)Math.Round(a + (z - a) * amount);
            return new(Color.FromArgb(255, Mix(surface.R, ink.R), Mix(surface.G, ink.G), Mix(surface.B, ink.B)));
        }
        b.Resources["ButtonBackgroundPointerOver"] = Blend(.055);
        b.Resources["ButtonBackgroundPressed"] = Blend(.14);
        if (background == Clear) b.Resources["ButtonBackgroundDisabled"] = Brush(Clear);
        if (b.Content is StackPanel stack)
            foreach (var child in stack.Children)
            {
                if (child is TextBlock t) t.Foreground = Brush(text);
                if (child is FontIcon i) i.Foreground = Brush(text);
            }
    }
    public static Button ActionIcon(string name, string glyph, Action action, double size = 26, string? bg = null, string? fg = null)
        => Btn(name, action, glyph, size, bg ?? Clear, fg, true);
    public static Border Round(string bg, double radius = 18) => new() { Background = Brush(bg), CornerRadius = new(radius) };
    public static Button Switch(string label, bool state, Action toggle)
    {
        var btn = Btn(label, toggle, iconOnly: true, bg: Clear);
        var track = new Grid { Width = 60, Height = 34, Background = Brush(state ? Teal : Muted), CornerRadius = new(18) };
        track.Children.Add(new Ellipse { Height = 26, Width = 26, Fill = Brush(state && Dark ? Black : White), HorizontalAlignment = state ? HorizontalAlignment.Right : HorizontalAlignment.Left, Margin = new(4, 0, 4, 0) });
        btn.Content = track; btn.Named(label + (state ? ", on" : ", off")); return btn;
    }
    public static void Animate(DependencyObject obj, string property, double from, double to, int duration = 340)
    {
        if (Math.Abs(to - from) < .0001 || duration <= 0) return;
        var a = new DoubleAnimation { From = from, To = to, Duration = new Duration(TimeSpan.FromMilliseconds(duration)), EasingFunction = new ExponentialEase { Exponent = 5, EasingMode = EasingMode.EaseOut } };
        Storyboard.SetTarget(a, obj); Storyboard.SetTargetProperty(a, property);
        new Storyboard { Children = { a } }.Begin();
    }
    public static void Move(FrameworkElement element, Box before, Box after, int duration = 260)
    {
        element.Place(after.X, after.Y, after.Width, after.Height);
        var tx = new CompositeTransform(); element.RenderTransform = tx;
        if (before == after) return;
        if (before.Area > 0)
        {
            Animate(tx, "TranslateX", before.X - after.X, 0, duration);
            Animate(tx, "TranslateY", before.Y - after.Y, 0, duration);
            Animate(tx, "ScaleX", (double)before.Width / after.Width, 1, duration);
            Animate(tx, "ScaleY", (double)before.Height / after.Height, 1, duration);
        }
        else Animate(element, "Opacity", 0, 1, 200);
    }
    public static ScrollViewer Scroll(UIElement child) => new()
    {
        Content = child,
        HorizontalScrollMode = ScrollMode.Disabled,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        ZoomMode = ZoomMode.Disabled
    };
    public static TextBox Field(string label, string value)
    {
        var e = new TextBox { Text = value, PlaceholderText = label, FontSize = 23, Padding = new(14, 8, 10, 8), CornerRadius = new(14), VerticalContentAlignment = VerticalAlignment.Center };
        e.Named(label); return e;
    }
}
