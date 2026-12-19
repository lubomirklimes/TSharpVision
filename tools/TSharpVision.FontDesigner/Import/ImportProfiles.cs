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
        new("atari8", "Atari 8-bit .fnt, 128 x 8x8", ImportLayout.Rows, new(8, 8, 128, 7), false,
            "atari-screen", TvfInversePolicy.HighBitInverse,
            "1024 bytes in ANTIC screen-code order. Codes 80-FF are inverse video. Screen codes are not ATASCII. "
            + "The standard and international sets are two separate fonts."),
        new("capek21", "Capek 2.1 .fnt, 128 x 8x8", ImportLayout.Rows, new(8, 8, 128, 7), false,
            "raw", TvfInversePolicy.None,
            "1024 bytes of glyph positions. The program's character encoding is not known, so none is assumed."),
        new("tos6x6", "TOS glyph rows, 256 x 6x6", ImportLayout.Rows, new(6, 6, 256, 5), false,
            "atari-st", TvfInversePolicy.None,
            "1536 bytes of extracted glyph_rows: 6 bytes a glyph, 6 pixels used in each byte."),
        new("tos8x8", "TOS glyph rows, 256 x 8x8", ImportLayout.Rows, new(8, 8, 256, 7), false,
            "atari-st", TvfInversePolicy.None, "2048 bytes of extracted glyph_rows: 8 bytes a glyph."),
        new("tos8x16", "TOS glyph rows, 256 x 8x16", ImportLayout.Rows, new(8, 16, 256, 14), false,
            "atari-st", TvfInversePolicy.None, "4096 bytes of extracted glyph_rows: 16 bytes a glyph."),
        new("rows", "Glyph rows, custom measures", ImportLayout.Rows, new(8, 8, 256, 7), true,
            "raw", TvfInversePolicy.None, "One glyph after the other, rows padded to bytes, bit 7 at the left.",
            Compatibility: false),
        new("gemform", "GEM original_form, fixed pitch", ImportLayout.GemForm, new(8, 16, 256, 14), true,
            "atari-st", TvfInversePolicy.None,
            "Scanline-interleaved form data. Enter width, height and count from the extractor's metadata. "
            + "A proportional GEM font cannot be imported with this profile."),
        new("outline", "TrueType or OpenType, as bitmaps", ImportLayout.Outline, new(8, 16, 0, 13), true,
            "", TvfInversePolicy.None,
            "A conversion to 1-bit pixels. Only the Unicode ranges you enter are read, through the font's own cmap.",
            Compatibility: false),
    ];

    public static ImportProfile? Find(string id) => All.FirstOrDefault(p => p.Id == id);
}
