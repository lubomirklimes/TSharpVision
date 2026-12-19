using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Import;

/// <summary>
/// A named import with known measures, as the command line takes it. The specialized ones are compatibility profiles:
/// the wizard offers them only when asked, so that its ordinary path speaks of layouts and not of machines.
/// </summary>
/// <param name="Id">The name on the command line.</param>
/// <param name="Title">The name in lists.</param>
/// <param name="Layout">How the bytes are laid out.</param>
/// <param name="Shape">The measures; the user may change them only where <paramref name="Editable"/> says so.</param>
/// <param name="Editable">True: the measures are only a suggestion.</param>
/// <param name="MapName">The legacy map of the imported positions.</param>
/// <param name="Policy">That map's inverse policy.</param>
/// <param name="Note">What the profile assumes.</param>
/// <param name="Compatibility">True: a specialized profile, kept for files made for it.</param>
internal sealed record ImportProfile(string Id, string Title, ImportLayout Layout, ImportShape Shape, bool Editable,
    string MapName, TvfInversePolicy Policy, string Note, bool Compatibility = true)
{
    public static IReadOnlyList<ImportProfile> All { get; } =
    [
        new("atari8", "Glyph rows, 128 x 8x8, high-bit inverse", ImportLayout.Rows, new(8, 8, 128, 7), false,
            "atari-screen", TvfInversePolicy.HighBitInverse,
            "1024 bytes of glyph positions. Codes 80-FF of the map show the first 128 glyphs inverted."),
        new("capek21", "Glyph rows, 128 x 8x8", ImportLayout.Rows, new(8, 8, 128, 7), false,
            "raw", TvfInversePolicy.None,
            "1024 bytes of glyph positions. No character encoding is assumed."),
        new("tos6x6", "Glyph rows, 256 x 6x6", ImportLayout.Rows, new(6, 6, 256, 5), false,
            "atari-st", TvfInversePolicy.None,
            "1536 bytes of glyph rows: 6 bytes a glyph, 6 pixels used in each byte."),
        new("tos8x8", "Glyph rows, 256 x 8x8", ImportLayout.Rows, new(8, 8, 256, 7), false,
            "atari-st", TvfInversePolicy.None, "2048 bytes of glyph rows: 8 bytes a glyph."),
        new("tos8x16", "Glyph rows, 256 x 8x16", ImportLayout.Rows, new(8, 16, 256, 14), false,
            "atari-st", TvfInversePolicy.None, "4096 bytes of glyph rows: 16 bytes a glyph."),
        new("rows", "Glyph rows, custom measures", ImportLayout.Rows, new(8, 8, 256, 7), true,
            "raw", TvfInversePolicy.None, "One glyph after the other, rows padded to bytes, bit 7 at the left.",
            Compatibility: false),
        new("gemform", "Scanline form, fixed pitch", ImportLayout.GemForm, new(8, 16, 256, 14), true,
            "atari-st", TvfInversePolicy.None,
            "The first row of every glyph, then the second row, and so on. Enter width, height and count. "
            + "A proportional font cannot be imported with this profile."),
        new("outline", "TrueType or OpenType, as bitmaps", ImportLayout.Outline, new(8, 16, 0, 13), true,
            "", TvfInversePolicy.None,
            "A conversion to 1-bit pixels. Only the Unicode ranges you enter are read, through the font's own cmap.",
            Compatibility: false),
    ];

    public static ImportProfile? Find(string id) => All.FirstOrDefault(p => p.Id == id);
}
