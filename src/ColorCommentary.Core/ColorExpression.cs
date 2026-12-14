using System.Globalization;
using System.Text;

namespace ColorCommentary.Core;

// Sublime's color language: hex, CSS names, rgb(), hsl(), hwb(), var(name), and
// color(base adjusters...) with a(), l(), s(), blend(), blenda() and min-contrast().
public static class ColorExpression
{
    public static bool TryEvaluate(string expression, Func<string, string?> lookup, out Rgba color, out string? error)
    {
        // Fonts, styles and numbers (system, dark, 0.5) are common and never colors: say so without throwing,
        // as every redraw checks them all and the debugger reports each throw.
        var plain = expression.Trim();
        var number = double.TryParse(plain, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _);
        if (number || (plain.Length > 0 && plain.All(c => char.IsLetter(c) || c is '_' or '-') && !Parser.IsName(plain)))
        {
            color = default;
            error = number ? $"{plain} is a number, not a color." : $"{plain} isn't a color name.";
            return false;
        }
        try
        {
            color = Evaluate(expression, lookup);
            error = null;
            return true;
        }
        catch (FormatException e)
        {
            color = default;
            error = e.Message;
            return false;
        }
    }

    // Throws FormatException with a short reason when it isn't a color.
    public static Rgba Evaluate(string expression, Func<string, string?> lookup)
    {
        var parser = new Parser(Expand(expression, lookup));
        var color = parser.Color();
        // Sublime overlooks a stray closing bracket at the end; one of its own themes has one.
        parser.SkipStrayClosers();
        if (!parser.AtEnd) throw parser.Error("Unexpected text");
        return color.Clamped;
    }

    // Replaces each var(name) with that variable's own expression, all the way down. Variables may hold
    // half an expression, such as "l(- 5%)", so this works on the text before anything is parsed.
    public static string Expand(string expression, Func<string, string?> lookup) =>
        Expand(expression, lookup, new HashSet<string>(StringComparer.Ordinal), 0);

    private static string Expand(string text, Func<string, string?> lookup, HashSet<string> using_, int depth)
    {
        if (depth > 64) throw new FormatException("The variables refer to each other too deeply.");
        var result = new StringBuilder();
        var i = 0;
        while (i < text.Length)
        {
            var at = text.IndexOf("var(", i, StringComparison.Ordinal);
            if (at < 0)
            {
                result.Append(text, i, text.Length - i);
                break;
            }
            // Part of a longer name, so not a var( at all.
            if (at > 0 && (char.IsLetterOrDigit(text[at - 1]) || text[at - 1] is '_' or '-'))
            {
                result.Append(text, i, at + 4 - i);
                i = at + 4;
                continue;
            }
            result.Append(text, i, at - i);
            var close = text.IndexOf(')', at + 4);
            if (close < 0) throw new FormatException("A var( is never closed.");
            var name = text[(at + 4)..close].Trim();
            if (!using_.Add(name)) throw new FormatException($"{name} refers to itself.");
            var value = lookup(name) ?? throw new FormatException($"There's no variable called {name}.");
            result.Append(Expand(value, lookup, using_, depth + 1));
            // Variables that use each other twice over can grow without end.
            if (result.Length > 10_000) throw new FormatException("The variables add up to too long an expression.");
            using_.Remove(name);
            i = close + 1;
        }
        return result.ToString();
    }

    private sealed class Parser(string text)
    {
        private int _at;
        private int _depth;

        public bool AtEnd => _at >= text.Length;

        public FormatException Error(string what) =>
            new(AtEnd ? $"{what} at the end." : $"{what} at \"{text[_at..].Trim()}\".");

        public void SkipStrayClosers()
        {
            while (!AtEnd && (char.IsWhiteSpace(text[_at]) || text[_at] == ')')) _at++;
        }

        public void SkipSpace()
        {
            while (!AtEnd && char.IsWhiteSpace(text[_at])) _at++;
        }

        private bool Next(char c)
        {
            SkipSpace();
            if (AtEnd || text[_at] != c) return false;
            _at++;
            return true;
        }

        private void Expect(char c)
        {
            if (!Next(c)) throw Error($"Expected \"{c}\"");
        }

        private string Word()
        {
            SkipSpace();
            var start = _at;
            while (!AtEnd && (char.IsLetterOrDigit(text[_at]) || text[_at] is '-' or '_')) _at++;
            return text[start.._at];
        }

        public Rgba Color()
        {
            if (++_depth > 32) throw new FormatException("The colors are nested too deeply.");
            try
            {
                SkipSpace();
                if (!AtEnd && text[_at] == '#') return Hex();
                var name = Word();
                if (name.Length == 0) throw Error("Expected a color");
                if (Next('(')) return Function(name.ToLowerInvariant());
                return Named(name);
            }
            finally { _depth--; }
        }

        private Rgba Hex()
        {
            var start = ++_at;
            while (!AtEnd && Uri.IsHexDigit(text[_at])) _at++;
            var hex = text[start.._at];
            int Digit(int i) => Convert.ToInt32(hex.Substring(i, 1), 16) * 17;
            int Pair(int i) => Convert.ToInt32(hex.Substring(i, 2), 16);
            return hex.Length switch
            {
                3 => new(Digit(0), Digit(1), Digit(2)),
                4 => new(Digit(0), Digit(1), Digit(2), Digit(3) / 255.0),
                6 => new(Pair(0), Pair(2), Pair(4)),
                8 => new(Pair(0), Pair(2), Pair(4), Pair(6) / 255.0),
                _ => throw new FormatException($"#{hex} isn't a hex color.")
            };
        }

        public static bool IsName(string name)
        {
            if (name.Equals("transparent", StringComparison.OrdinalIgnoreCase)) return true;
            var known = System.Drawing.Color.FromName(name.Replace("grey", "gray", StringComparison.OrdinalIgnoreCase));
            return known.IsKnownColor && !known.IsSystemColor;
        }

        private static Rgba Named(string name)
        {
            // CSS's transparent is black; .NET's is white.
            if (name.Equals("transparent", StringComparison.OrdinalIgnoreCase)) return new(0, 0, 0, 0);
            // CSS spells gray both ways; .NET only knows one.
            var known = System.Drawing.Color.FromName(name.Replace("grey", "gray", StringComparison.OrdinalIgnoreCase));
            if (!known.IsKnownColor || known.IsSystemColor) throw new FormatException($"{name} isn't a color name.");
            return new(known.R, known.G, known.B, known.A / 255.0);
        }

        private Rgba Function(string name)
        {
            switch (name)
            {
                case "rgb" or "rgba":
                {
                    var n = Numbers(3, 4);
                    double Channel(int i) => n[i].Percent ? n[i].Value * 2.55 : n[i].Value;
                    return new(Channel(0), Channel(1), Channel(2), n.Count > 3 ? Fraction(n[3]) : 1);
                }
                case "hsl" or "hsla":
                {
                    var n = Numbers(3, 4);
                    return Rgba.FromHsl(n[0].Value, n[1].Value / 100, n[2].Value / 100, n.Count > 3 ? Fraction(n[3]) : 1);
                }
                case "hwb":
                {
                    var n = Numbers(3, 4);
                    double white = n[1].Value / 100, black = n[2].Value / 100;
                    var alpha = n.Count > 3 ? Fraction(n[3]) : 1;
                    if (white + black >= 1) return new(255 * white / (white + black), 255 * white / (white + black), 255 * white / (white + black), alpha);
                    var pure = Rgba.FromHsl(n[0].Value, 1, 0.5);
                    double Mix(double c) => c * (1 - white - black) + 255 * white;
                    return new(Mix(pure.R), Mix(pure.G), Mix(pure.B), alpha);
                }
                case "color":
                {
                    var color = Color();
                    while (!Next(')'))
                    {
                        var adjuster = Word().ToLowerInvariant();
                        if (adjuster.Length == 0) throw Error("Expected an adjuster such as l() or a()");
                        Expect('(');
                        color = Adjust(color, adjuster);
                        Expect(')');
                    }
                    return color;
                }
                default: throw new FormatException($"{name}() isn't a color function.");
            }
        }

        private static double Fraction((double Value, bool Percent) n) => n.Percent ? n.Value / 100 : n.Value;

        private Rgba Adjust(Rgba color, string adjuster)
        {
            switch (adjuster)
            {
                case "a" or "alpha":
                {
                    var (op, value, percent) = Amount();
                    var amount = percent ? value / 100 : value;
                    return color with { A = Math.Clamp(Apply(op, color.A, amount), 0, 1) };
                }
                case "l" or "lightness" or "s" or "saturation":
                {
                    var (op, value, percent) = Amount();
                    var (h, s, l) = color.ToHsl();
                    // A plain number is a fraction (0.9 is 90%), and with * a factor.
                    var amount = percent ? value / 100 : value;
                    if (adjuster[0] == 'l') l = Math.Clamp(Apply(op, l, amount), 0, 1);
                    else s = Math.Clamp(Apply(op, s, amount), 0, 1);
                    return Rgba.FromHsl(h, s, l, color.A);
                }
                case "blend" or "blenda":
                {
                    var other = Color();
                    var (_, value, _) = Amount();
                    var keep = Math.Clamp(value / 100, 0, 1);
                    var mode = Word().ToLowerInvariant();
                    if (adjuster == "blend")
                        return mode == "hsl" ? MixHsl(color, other, keep) with { A = color.A } : Mix(color, other, keep) with { A = color.A };
                    // blenda weighs each color by how opaque it is, so a clear color adds nothing.
                    var alpha = color.A * keep + other.A * (1 - keep);
                    if (alpha <= 0) return new Rgba(0, 0, 0, 0);
                    var weight = color.A * keep / alpha;
                    return (mode == "hsl" ? MixHsl(color, other, weight) : Mix(color, other, weight)) with { A = alpha };
                }
                case "min-contrast":
                {
                    var other = Color();
                    var (_, ratio, _) = Amount();
                    return MinContrast(color, other, ratio);
                }
                default: throw new FormatException($"{adjuster}() isn't an adjuster.");
            }
        }

        private static double Apply(char? op, double current, double amount) => op switch
        {
            '+' => current + amount,
            '-' => current - amount,
            '*' => current * amount,
            _ => amount
        };

        private static Rgba Mix(Rgba a, Rgba b, double keep) =>
            new(a.R * keep + b.R * (1 - keep), a.G * keep + b.G * (1 - keep), a.B * keep + b.B * (1 - keep), a.A);

        private static Rgba MixHsl(Rgba a, Rgba b, double keep)
        {
            var (h1, s1, l1) = a.ToHsl();
            var (h2, s2, l2) = b.ToHsl();
            // A gray has no hue of its own, so it takes the other one's.
            if (s1 == 0) h1 = h2;
            if (s2 == 0) h2 = h1;
            // The shorter way round; exactly opposite goes clockwise.
            var dh = h2 - h1;
            if (dh > 180) dh -= 360;
            else if (dh <= -180) dh += 360;
            return Rgba.FromHsl((h1 + dh * (1 - keep) + 360) % 360, s1 * keep + s2 * (1 - keep), l1 * keep + l2 * (1 - keep), a.A);
        }

        // Moves toward white or black, keeping the hue, just far enough to reach the contrast.
        private static Rgba MinContrast(Rgba color, Rgba against, double ratio)
        {
            if (Rgba.Contrast(color, against) >= ratio) return color;
            Rgba white = new(255, 255, 255, color.A), black = new(0, 0, 0, color.A);
            var lighter = color.Luminance >= against.Luminance;
            foreach (var target in lighter ? new[] { white, black } : [black, white])
            {
                if (Rgba.Contrast(target, against) < ratio) continue;
                double low = 0, high = 1;
                for (var i = 0; i < 30; i++)
                {
                    var middle = (low + high) / 2;
                    if (Rgba.Contrast(Mix(target, color, middle), against) >= ratio) high = middle;
                    else low = middle;
                }
                return Mix(target, color, high);
            }
            return Rgba.Contrast(white, against) >= Rgba.Contrast(black, against) ? white : black;
        }

        // An optional +, - or * (a space after it is usual), then a number.
        private (char? Op, double Value, bool Percent) Amount()
        {
            SkipSpace();
            char? op = null;
            if (!AtEnd && text[_at] is '+' or '-' or '*')
            {
                op = text[_at];
                _at++;
            }
            var (value, percent) = Number();
            return (op, value, percent);
        }

        private List<(double Value, bool Percent)> Numbers(int min, int max)
        {
            var numbers = new List<(double, bool)>();
            while (!Next(')'))
            {
                if (numbers.Count > 0 && !Next(',')) Next('/');
                numbers.Add(Number());
            }
            if (numbers.Count < min || numbers.Count > max) throw new FormatException($"Expected {min} or {max} numbers.");
            return numbers;
        }

        private (double Value, bool Percent) Number()
        {
            SkipSpace();
            var start = _at;
            if (!AtEnd && text[_at] is '-' or '+') _at++;
            while (!AtEnd && (char.IsDigit(text[_at]) || text[_at] == '.')) _at++;
            if (!double.TryParse(text[start.._at], NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
            {
                _at = start;
                throw Error("Expected a number");
            }
            if (!AtEnd && text[_at] == '%')
            {
                _at++;
                return (value, true);
            }
            if (text.AsSpan(_at).StartsWith("deg", StringComparison.OrdinalIgnoreCase)) _at += 3;
            return (value, false);
        }
    }
}
