using System.Numerics;
using Microsoft.UI.Xaml.Hosting;

namespace HQ;

internal static partial class Ui
{
    public static bool Animations { get; set; } = true;
    public static Action<Button>? Activated { get; set; }

    // LottieGen compiles the original JSON into native composition visuals at build time.
    public static AnimatedVisualPlayer Art(IAnimatedVisualSource source, double width, double height,
        bool loop = false, bool play = true)
    {
        var art = new AnimatedVisualPlayer
        {
            AutoPlay = false, Source = source, Width = width, Height = height, IsHitTestVisible = false
        };
        art.Loaded += (_, _) =>
        {
            if (Animations && play) _ = art.PlayAsync(0, 1, loop);
            else art.SetProgress(0);
        };
        art.Unloaded += (_, _) => art.Stop();
        return art;
    }

    // Use the compositor for feedback so pointer capture and layout stay in the same place.
    public static void Bounce(FrameworkElement element, float depth = .065f)
    {
        if (!Animations) return;
        float w = (float)element.ActualWidth, h = (float)element.ActualHeight;
        if (w <= 0 || h <= 0) return;
        depth = Math.Min(depth, 12 / Math.Max(w, h));
        var visual = ElementCompositionPreview.GetElementVisual(element);
        visual.CenterPoint = new Vector3(w / 2, h / 2, 0);
        var spring = visual.Compositor.CreateVector3KeyFrameAnimation();
        void Key(float time, float scale) => spring.InsertKeyFrame(time, new Vector3(scale, scale, 1));
        Key(0, 1); Key(.19f, 1 - depth); Key(.54f, 1 + depth * .39f); Key(.79f, 1 - depth * .09f); Key(1, 1);
        spring.Duration = TimeSpan.FromMilliseconds(330);
        visual.StartAnimation("Scale", spring);
    }

    public static void Arrive(FrameworkElement element, double distance = 12)
    {
        if (!Animations) return;
        var move = new TranslateTransform();
        element.RenderTransform = move;
        Animate(move, "Y", distance, 0, 265);
        Animate(element, "Opacity", .36, 1, 200);
    }
}

internal sealed partial class MainWindow
{
    void Feedback(Button button)
    {
        if (!Motion || button.XamlRoot == null || button.ActualWidth <= 0 || button.ActualHeight <= 0) return;
        Bounce(button);
        var rect = button.TransformToVisual(_stage).TransformBounds(new(0, 0, button.ActualWidth, button.ActualHeight));
        Point p = _lastTouch is { } touch && rect.Contains(touch) ? touch :
            new Point(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
        _lastTouch = null;
        var ink = button.Foreground is SolidColorBrush fg ? fg.Color : Brush(Ink).Color;
        Effect(Art(new MotionArt.Touch { Color_FFFFFF = ink }, 64, 64), p);
    }

    async void Effect(AnimatedVisualPlayer player, Point center)
    {
        Canvas.SetZIndex(player, 250);
        _stage.At(player, center.X - player.Width / 2, center.Y - player.Height / 2, player.Width, player.Height);
        await Task.Delay(540);
        if (!_closed) _stage.Children.Remove(player);
    }
}
