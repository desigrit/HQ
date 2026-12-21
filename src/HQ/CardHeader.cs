namespace HQ;

// One optical size and baseline for all of the instrument headings.
internal static class CardHeader
{
    public enum Mark { Bulb, Plug, Pin, Cloud, Performance, Playback }

    public static void Heading(this Canvas c, Mark mark, string title, double width, double reserve = 22)
    {
        bool narrow = width < 448;
        bool dynamicTitle = mark is Mark.Pin or Mark.Playback;
        double inset = narrow ? 18 : 24;
        double icon = narrow ? 20 : 22;
        double start = inset + icon + 8;
        FrameworkElement symbol = mark switch
        {
            Mark.Performance => Art(new MotionArt.SystemMeter { Color_FFFFFF = Brush(Ink).Color }, icon, icon),
            Mark.Playback when title == "Playing" => Art(new MotionArt.Voice { Color_FFFFFF = Brush(Muted).Color }, icon, icon, true),
            Mark.Playback => Wave(true, Muted),
            _ => Symbol(mark)
        };
        if (mark == Mark.Performance) icon += 3;
        c.At(symbol, inset, 33 - icon / 2, icon, icon);
        c.Label(title, start, 13, width - start - reserve, 40,
            narrow ? 20 : dynamicTitle ? 22 : 24, dynamicTitle ? Muted : Ink, true).Type(600, -25);
    }

    public static Viewbox Symbol(Mark mark)
    {
        var drawing = new Canvas { Width = 24, Height = 24 };
        var path = new PathGeometry();
        PathFigure part = new();
        void Move(double x, double y)
        {
            part = new PathFigure { StartPoint = new(x, y), IsFilled = false };
            path.Figures.Add(part);
        }
        void Line(double x, double y) => part.Segments.Add(new LineSegment { Point = new(x, y) });
        void Curve(double x1, double y1, double x2, double y2, double x, double y) =>
            part.Segments.Add(new BezierSegment { Point1 = new(x1, y1), Point2 = new(x2, y2), Point3 = new(x, y) });
        void Oval(double x, double y, double width, double height) =>
            drawing.At(new Ellipse { Stroke = Brush(Ink), StrokeThickness = 1.8 }, x, y, width, height);
        switch (mark)
        {
            case Mark.Plug:
                Move(8.5, 2); Line(8.5, 7); Move(15.5, 2); Line(15.5, 7);
                Move(5, 7); Line(19, 7); Line(19, 10.5); Curve(19, 15, 16.1, 18, 12, 18);
                Curve(7.9, 18, 5, 15, 5, 10.5); Line(5, 7);
                Move(12, 18); Line(12, 22);
                break;
            case Mark.Bulb:
                Move(9.5, 18); Curve(9.5, 14.5, 5, 14, 5, 8.8);
                Curve(5, -.1, 19, -.1, 19, 8.8); Curve(19, 14, 14.5, 14.5, 14.5, 18);
                Line(9.5, 18); Move(10.6, 21.5); Line(13.4, 21.5);
                break;
            case Mark.Pin:
                Move(12, 22); Curve(11, 21, 4.2, 14.7, 4.2, 9.6);
                Curve(4.2, -.7, 19.8, -.7, 19.8, 9.6); Curve(19.8, 14.7, 13, 21, 12, 22);
                Oval(8.65, 6.35, 6.7, 6.7);
                break;
            case Mark.Cloud:
                Move(6.4, 18.7); Curve(.7, 18.7, .3, 10.3, 5.6, 9.8);
                Curve(7.2, 2.2, 17.5, 2.5, 18.7, 10.3);
                Curve(23.8, 11.2, 22.9, 18.7, 17.8, 18.7); Line(6.4, 18.7);
                break;
        }
        drawing.Children.Add(new Microsoft.UI.Xaml.Shapes.Path
        {
            Data = path, Stroke = Brush(mark == Mark.Pin ? Muted : Ink), StrokeThickness = 1.8,
            StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        });
        return new Viewbox { Child = drawing, IsHitTestVisible = false };
    }
}
