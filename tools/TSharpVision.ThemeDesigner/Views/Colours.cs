using System.Globalization;

namespace TSharpVision.ThemeDesigner.Views;

/// <summary>Theme colour text to swatch colours, and the picker's conversions.</summary>
internal static class Colours
{
    public static bool TryParse(string? text, out TColorRGB rgb, out byte alpha)
    {
        rgb = default;
        alpha = 255;
        if (text is not { Length: 7 or 9 } || text[0] != '#') return false;
        if (!uint.TryParse(text.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint value)) return false;
        if (text.Length == 9)
        {
            alpha = (byte)value;
            value >>= 8;
        }
        rgb = new TColorRGB(value);
        return true;
    }

    /// <summary>The opaque colour to show for a value: translucent ones are composited over <paramref name="backdrop"/>.</summary>
    public static TColorRGB? Shown(string? text, string? backdrop)
    {
        if (!TryParse(text, out TColorRGB colour, out byte alpha)) return null;
        if (alpha == 255) return colour;
        TColorRGB under = TryParse(backdrop, out TColorRGB b, out _) ? b : new TColorRGB(255, 255, 255);
        return new TColorRGB(Mix(colour.R, under.R, alpha), Mix(colour.G, under.G, alpha), Mix(colour.B, under.B, alpha));
    }

    /// <summary>A value composited over one opaque colour; that colour when there is no value.</summary>
    public static TColorRGB Over(string? text, TColorRGB under) =>
        TryParse(text, out TColorRGB top, out byte alpha)
            ? new TColorRGB(Mix(top.R, under.R, alpha), Mix(top.G, under.G, alpha), Mix(top.B, under.B, alpha))
            : under;

    /// <summary>The neutral checker behind a translucent colour, two cells to a square.</summary>
    public static TColorRGB Checker(int x, int y) =>
        ((x / 2 + y) & 1) == 0 ? new TColorRGB(255, 255, 255) : new TColorRGB(176, 176, 176);

    /// <summary>Black or white, whichever can be seen on a colour. For the picker's marks, not a contrast verdict.</summary>
    public static TColorRGB InkOn(TColorRGB colour) =>
        299 * colour.R + 587 * colour.G + 114 * colour.B >= 128_000 ? new TColorRGB(0, 0, 0) : new TColorRGB(255, 255, 255);

    /// <summary>An ink on an opaque surface, or null: a translucent surface is not composited here.</summary>
    public static (TColorRGB Ink, TColorRGB Paper)? Pair(string? ink, string? paper) =>
        TryParse(ink, out _, out _) && TryParse(paper, out TColorRGB surface, out byte alpha) && alpha == 255
            ? (Over(ink, surface), surface)
            : null;

    /// <summary>True for two spellings of one colour.</summary>
    public static bool Same(string? a, string? b) =>
        TryParse(a, out TColorRGB first, out byte firstAlpha) && TryParse(b, out TColorRGB second, out byte secondAlpha)
        && first == second && firstAlpha == secondAlpha;

    /// <summary>The document's spelling: alpha only where the colour is translucent.</summary>
    public static string Format(TColorRGB colour, byte alpha) => alpha == 255
        ? string.Create(CultureInfo.InvariantCulture, $"#{colour.R:X2}{colour.G:X2}{colour.B:X2}")
        : string.Create(CultureInfo.InvariantCulture, $"#{colour.R:X2}{colour.G:X2}{colour.B:X2}{alpha:X2}");

    /// <summary>Hue in degrees, saturation and brightness in percent, unrounded.</summary>
    public static (double Hue, double Saturation, double Brightness) ToHsv(TColorRGB colour)
    {
        double r = colour.R, g = colour.G, b = colour.B;
        double max = Math.Max(r, Math.Max(g, b)), span = max - Math.Min(r, Math.Min(g, b));
        double hue = span == 0 ? 0
            : max == r ? (g - b) / span
            : max == g ? (b - r) / span + 2
            : (r - g) / span + 4;
        return ((hue * 60 + 360) % 360, max == 0 ? 0 : span * 100 / max, max * 100 / 255);
    }

    /// <summary>The colour of a hue in degrees and a saturation and brightness in percent.</summary>
    public static TColorRGB FromHsv(double hue, double saturation, double brightness)
    {
        return new TColorRGB(Channel(5), Channel(3), Channel(1));

        byte Channel(int n)
        {
            double k = (n + hue / 60) % 6;
            double part = Math.Max(0, Math.Min(k, Math.Min(4 - k, 1)));
            return (byte)Math.Round(brightness / 100 * (1 - saturation / 100 * part) * 255, MidpointRounding.AwayFromZero);
        }
    }

    private static byte Mix(byte top, byte bottom, byte alpha) => (byte)((top * alpha + bottom * (255 - alpha) + 127) / 255);
}
