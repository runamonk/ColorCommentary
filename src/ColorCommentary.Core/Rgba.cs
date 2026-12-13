using System.Globalization;

namespace ColorCommentary.Core;

// Red, green and blue run 0-255, alpha 0-1.
public readonly record struct Rgba(double R, double G, double B, double A = 1)
{
    public Rgba Clamped => new(Math.Clamp(R, 0, 255), Math.Clamp(G, 0, 255), Math.Clamp(B, 0, 255), Math.Clamp(A, 0, 1));

    public string ToHex()
    {
        var c = Clamped;
        var hex = $"#{(int)Math.Round(c.R):X2}{(int)Math.Round(c.G):X2}{(int)Math.Round(c.B):X2}";
        return c.A >= 0.999 ? hex : hex + ((int)Math.Round(c.A * 255)).ToString("X2");
    }

    public override string ToString() => ToHex();

    // Hue 0-360, saturation and lightness 0-1.
    public (double H, double S, double L) ToHsl()
    {
        var c = Clamped;
        double r = c.R / 255, g = c.G / 255, b = c.B / 255;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        var l = (max + min) / 2;
        if (max - min < 1e-9) return (0, 0, l);
        var d = max - min;
        var s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
        double h;
        if (max == r) h = (g - b) / d + (g < b ? 6 : 0);
        else if (max == g) h = (b - r) / d + 2;
        else h = (r - g) / d + 4;
        return (h * 60, s, l);
    }

    public static Rgba FromHsl(double h, double s, double l, double a = 1)
    {
        h = ((h % 360) + 360) % 360 / 360;
        s = Math.Clamp(s, 0, 1);
        l = Math.Clamp(l, 0, 1);
        if (s < 1e-9) return new(l * 255, l * 255, l * 255, a);
        var q = l < 0.5 ? l * (1 + s) : l + s - l * s;
        var p = 2 * l - q;
        double Channel(double t)
        {
            if (t < 0) t += 1;
            if (t > 1) t -= 1;
            if (t < 1.0 / 6) return p + (q - p) * 6 * t;
            if (t < 0.5) return q;
            if (t < 2.0 / 3) return p + (q - p) * (2.0 / 3 - t) * 6;
            return p;
        }
        return new(Channel(h + 1.0 / 3) * 255, Channel(h) * 255, Channel(h - 1.0 / 3) * 255, a);
    }

    // WCAG relative luminance, ignoring alpha.
    public double Luminance
    {
        get
        {
            static double Linear(double v)
            {
                v /= 255;
                return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
            }
            var c = Clamped;
            return 0.2126 * Linear(c.R) + 0.7152 * Linear(c.G) + 0.0722 * Linear(c.B);
        }
    }

    public static double Contrast(Rgba a, Rgba b)
    {
        double x = a.Luminance, y = b.Luminance;
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    // This color drawn over another, as the eye sees it.
    public Rgba Over(Rgba under)
    {
        var a = Math.Clamp(A, 0, 1);
        return new(R * a + under.R * (1 - a), G * a + under.G * (1 - a), B * a + under.B * (1 - a), 1);
    }

    public static string Format(double value) => Math.Round(value, 3).ToString(CultureInfo.InvariantCulture);
}
