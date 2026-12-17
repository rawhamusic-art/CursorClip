using System.Globalization;
using CursorClip.Core.Models;
using static System.FormattableString;

namespace CursorClip.Core.Services;

public sealed class ColorConverterService
{
    public bool TryParse(string input, out ColorValue color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(input)) return false;
        var text = input.Trim();
        if (text[0] == '#')
        {
            var hex = text[1..];
            if (hex.Length is 3 or 4)
                hex = string.Concat(hex.Select(ch => new string(ch, 2)));
            if (hex.Length is not (6 or 8) || !hex.All(char.IsAsciiHexDigit)) return false;
            var bytes = Convert.FromHexString(hex);
            color = new(bytes[0], bytes[1], bytes[2], bytes.Length == 4 ? bytes[3] : byte.MaxValue);
            return true;
        }

        var open = text.IndexOf('(');
        if (open is < 3 or > 5 || !text.EndsWith(')')) return false;
        var name = text[..open].ToLowerInvariant();
        if (name is not ("rgb" or "rgba" or "hsl" or "hsla" or "oklch")) return false;
        var body = text[(open + 1)..^1];
        string[] parts;
        string? alpha;
        if (body.Contains(','))
        {
            if (name == "oklch") return false;
            parts = body.Split(',', 5, StringSplitOptions.TrimEntries);
            if (parts.Length != (name.EndsWith('a') ? 4 : 3)) return false;
            alpha = parts.Length == 4 ? parts[3] : null;
        }
        else
        {
            var slash = body.Split('/', 2, StringSplitOptions.TrimEntries);
            alpha = slash.Length == 2 ? slash[1] : null;
            parts = slash[0].Split((char[]?)null, 4, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 3) return false;
        }

        double opacity = 1;
        if (alpha != null && !Channel(alpha, 1, out opacity)) return false;
        var a = Byte(opacity);
        if (name is "rgb" or "rgba")
        {
            if (!Channel(parts[0], 255, out var r) || !Channel(parts[1], 255, out var g)
                || !Channel(parts[2], 255, out var b)) return false;
            color = new(Byte(r), Byte(g), Byte(b), a);
        }
        else if (name == "oklch")
        {
            if (!Channel(parts[0], 1, out var l) || !Number(parts[1], out var c)
                || c < 0 || !Hue(parts[2], out var h)) return false;
            color = FromOklch(l, c, h, a);
        }
        else
        {
            if (!Hue(parts[0], out var h) || !parts[1].EndsWith('%') || !parts[2].EndsWith('%')
                || !Channel(parts[1], 1, out var s) || !Channel(parts[2], 1, out var l)) return false;
            color = FromHsl(h, s, l, a);
        }
        return true;
    }

    private static bool Number(string token, out double value) =>
        double.TryParse(token, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint |
            NumberStyles.AllowExponent, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);

    private static bool Hue(string token, out double value) =>
        Number(token.EndsWith("deg", StringComparison.OrdinalIgnoreCase) ? token[..^3] : token, out value);

    private static bool Channel(string token, double scale, out double value)
    {
        var percent = token.EndsWith('%');
        if (!Number(percent ? token[..^1] : token, out value)) return false;
        value /= percent ? 100 : scale;
        return value is >= 0 and <= 1;
    }

    private static byte Byte(double value) =>
        (byte)Math.Round(255 * Math.Clamp(value, 0, 1), MidpointRounding.AwayFromZero);

    private static double Degrees(double h) => (h % 360 + 360) % 360;

    public string Format(ColorValue color, ColorFormatKind format)
    {
        var (r, g, b, a) = color;
        var alpha = Invariant($"{a / 255d:0.####}");
        switch (format)
        {
            case ColorFormatKind.Hex:
                return $"#{r:X2}{g:X2}{b:X2}" + (a == 255 ? "" : $"{a:X2}");
            case ColorFormatKind.Rgb:
                return a == 255 ? $"rgb({r}, {g}, {b})" : $"rgba({r}, {g}, {b}, {alpha})";
            case ColorFormatKind.Hsl:
                var (h, s, l) = ToHsl(color);
                var hsl = Invariant($"{h:0.####}, {s * 100:0.####}%, {l * 100:0.####}%");
                return a == 255 ? $"hsl({hsl})" : $"hsla({hsl}, {alpha})";
            case ColorFormatKind.Oklch:
                var (light, chroma, hue) = ToOklch(color);
                var channels = Invariant($"{light * 100:0.#####}% {chroma:0.#######} {hue:0.#####}");
                return a == 255 ? $"oklch({channels})" : $"oklch({channels} / {alpha})";
            default:
                throw new ArgumentOutOfRangeException(nameof(format));
        }
    }

    // Hue is in degrees. Saturation and lightness are fractions.
    public (double H, double S, double L) ToHsl(ColorValue color)
    {
        var r = color.R / 255d;
        var g = color.G / 255d;
        var b = color.B / 255d;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var l = (max + min) / 2;
        var d = max - min;
        if (d == 0) return (0, 0, l);
        var h = max == r ? (g - b) / d : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        return (Degrees(h * 60), Math.Min(1, d / (1 - Math.Abs(2 * l - 1))), l);
    }

    public ColorValue FromHsl(double h, double s, double l, byte a = 255)
    {
        var amplitude = s * Math.Min(l, 1 - l);
        byte Component(double offset)
        {
            var k = (offset + Degrees(h) / 30) % 12;
            return Byte(l - amplitude * Math.Clamp(Math.Min(k - 3, 9 - k), -1, 1));
        }
        return new(Component(0), Component(8), Component(4), a);
    }

    // Björn Ottosson's D65 OKLab matrices, with sRGB transfer at the boundaries.
    public (double L, double C, double H) ToOklch(ColorValue color)
    {
        static double Linear(double x) => x <= 0.04045 ? x / 12.92 : Math.Pow((x + .055) / 1.055, 2.4);
        var r = Linear(color.R / 255d);
        var g = Linear(color.G / 255d);
        var b = Linear(color.B / 255d);
        if (r == g && g == b) return (Math.Cbrt(r), 0, 0);

        var l = Math.Cbrt(.4122214708*r + .5363325363*g + .0514459929*b);
        var m = Math.Cbrt(.2119034982*r + .6806995451*g + .1073969566*b);
        var s = Math.Cbrt(.0883024619*r + .2817188376*g + .6299787005*b);
        var light = .2104542553*l + .7936177850*m - .0040720468*s;
        var x = 1.9779984951*l - 2.4285922050*m + .4505937099*s;
        var y = .0259040371*l + .7827717662*m - .8086757660*s;
        return (light, Math.Sqrt(x*x + y*y), Degrees(Math.Atan2(y, x) * 180 / Math.PI));
    }

    public ColorValue FromOklch(double l, double c, double h, byte a = 255)
    {
        static double Cube(double v) => v * v * v;
        static byte Srgb(double v) => Byte(v <= .0031308 ? 12.92*v : 1.055*Math.Pow(v, 1/2.4) - .055);
        var angle = Degrees(h) * Math.PI / 180;
        var x = c * Math.Cos(angle);
        var y = c * Math.Sin(angle);
        var u = Cube(l + .3963377774*x + .2158037573*y);
        var v = Cube(l - .1055613458*x - .0638541728*y);
        var w = Cube(l - .0894841775*x - 1.2914855480*y);
        return new(
            Srgb(4.0767416621*u - 3.3077115913*v + .2309699292*w),
            Srgb(-1.2684380046*u + 2.6097574011*v - .3413193965*w),
            Srgb(-.0041960863*u - .7034186147*v + 1.7076147010*w), a);
    }
}
