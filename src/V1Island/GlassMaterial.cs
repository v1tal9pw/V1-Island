using System.Windows.Media.Animation;
namespace V1Island;

internal static class GlassMaterial
{
    internal static Brush Edge(double intensity)
    {
        byte value = Ui.WhiteTheme ? (byte)0 : (byte)255;
        Color Tone(int strength) => Color.FromArgb(Alpha(strength,intensity),value,value,value);
        return Gradient(new Point(.2,0),new Point(.85,1),(0,Tone(165)),(.28,Tone(54)),(.64,Tone(30)),(1,Tone(126)));
    }

    internal static void Apply(Border surface, Preferences prefs)
    {
        byte alpha = prefs.Acrylic ? (byte)Math.Round(255 * (.55 + .4 * prefs.Tint)) : (byte)255;
        Color Tone(byte depth)
        {
            byte value = prefs.WhiteTheme ? (byte)(255-depth) : depth;
            return Color.FromArgb(alpha,value,value,value);
        }
        surface.Background = Gradient(new Point(.12,0),new Point(.82,1),
            (0,Tone(10)),(.35,Tone(3)),(.72,Tone(0)),(1,Tone(7)));
        surface.BorderBrush = Edge(prefs.GlassEdge);
    }

    internal static void RevealEdge(Border surface, double milliseconds)
    {
        if (surface.BorderBrush is not LinearGradientBrush edge) return;
        var moving = edge.Clone();
        var time = TimeSpan.FromMilliseconds(milliseconds);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        moving.BeginAnimation(LinearGradientBrush.StartPointProperty,
            new PointAnimation(new Point(.52, 0), edge.StartPoint, time)
                { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
        moving.BeginAnimation(LinearGradientBrush.EndPointProperty,
            new PointAnimation(new Point(1, .66), edge.EndPoint, time)
                { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
        surface.BorderBrush = moving;
    }

    private static byte Alpha(int value, double intensity) => (byte)Math.Clamp(Math.Round(value * intensity), 0, 255);

    private static GradientBrush Gradient(Point start, Point end, params (double Offset, Color Color)[] stops)
    {
        var brush = new LinearGradientBrush { StartPoint = start, EndPoint = end };
        foreach (var (offset, color) in stops) brush.GradientStops.Add(new GradientStop(color, offset));
        brush.Freeze();
        return brush;
    }
}
