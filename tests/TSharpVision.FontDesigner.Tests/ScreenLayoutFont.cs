using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Tests;

/// <summary>
/// TV20e-8d-4d: a synthetic 128 x 8x8 bitmap in screen-code order, made from the original MIT sample. The printable
/// characters are the sample's, cut to rows 3-10; every other position is an invented mark that shows its number.
/// Nothing of it comes from a ROM. Also compiled into TSharpVision.Drivers.SDL.Tests.
/// </summary>
internal static class ScreenLayoutFont
{
    private const int FirstRow = 3;

    /// <summary>The position of an ATASCII code 00-7F, written out here so that the tests do not trust the data file.</summary>
    public static int Position(int code) => code < 0x20 ? code + 0x40 : code < 0x60 ? code - 0x20 : code;

    public static TvfGlyph Expected(TvfFont sample, int code)
    {
        if (code is (>= 0x20 and <= 0x5F) or (>= 0x61 and <= 0x7A) or 0x7C)
        {
            TvfGlyph art = sample.Glyphs[sample.Unicode[code]];
            return TvfGlyph.Create(8, 8, (x, y) => art[x, y + FirstRow]);
        }
        int position = Position(code);
        return TvfGlyph.Create(8, 8, (x, y) => y is 0 or 7 || (y is 3 or 4 && (position & (0x80 >> x)) != 0));
    }

    /// <summary>The 1024 bytes as a raw import would be given them.</summary>
    public static byte[] Bytes(TvfFont sample)
    {
        var bytes = new byte[128 * 8];
        for (int code = 0; code < 128; code++) Expected(sample, code).Rows.ToArray().CopyTo(bytes, Position(code) * 8);
        return bytes;
    }
}
