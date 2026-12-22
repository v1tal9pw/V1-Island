using System.Windows.Media.Animation;
namespace V1Island;

internal static class GlassMaterial
{
    internal static Brush Edge(double intensity) => Gradient(new Point(.2, 0), new Point(.85, 1),
        (0, Color.FromArgb(Alpha(180, intensity), 214, 233, 255)),
        (.17, Color.FromArgb(Alpha(57, intensity), 175, 206, 243)),
        (.48, Color.FromArgb(Alpha(15, intensity), 155, 181, 221)),
        (.78, Color.FromArgb(Alpha(21, intensity), 148, 181, 224)),
        (1, Color.FromArgb(Alpha(123, intensity), 162, 191, 237)));

    internal static void Apply(Border surface, Preferences prefs)
    {
        byte alpha = prefs.Acrylic ? (byte)Math.Round(255 * Math.Clamp(prefs.Tint * .86, .35, .90)) : (byte)255;
        var (red, green, blue) = prefs.GlassColor switch
        {
            GlassColor.Ocean => (-6, 12, 14),
            GlassColor.Violet => (13, -3, 15),
            GlassColor.Amber => (18, 8, -8),
            GlassColor.Emerald => (-8, 24, 1),
            GlassColor.Rose => (32, -5, 6),
            GlassColor.Ice => (15, 28, 42),
            GlassColor.Copper => (33, 2, -15),
            _ => (0, 0, 0)
        };
        Color Tint(int r, int g, int b) => Color.FromArgb(alpha, (byte)(r + red), (byte)(g + green), (byte)(b + blue));
        surface.Background = Gradient(new Point(.12, 0), new Point(.82, 1),
            (0, Tint(45, 59, 80)), (.25, Tint(22, 30, 43)), (.68, Tint(13, 19, 30)), (1, Tint(29, 42, 63)));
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
