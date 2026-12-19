using TSharpVision.FontDesigner.Editing;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Tests.Cli;

/// <summary>
/// The binary inputs of the synthetic production sample in tools/TSharpVision.FontDesigner/Samples/Production. They
/// are made here, from numbers, so that nothing in them comes from a ROM, a program or another font.
/// <see cref="SampleFilesAreCurrent"/> checks the files in the repository; TSV_REGENERATE_FONT_SAMPLES=1 rewrites them.
/// </summary>
public sealed class SyntheticProduction
{
    public const int BaseGlyphs = 40;

    internal static string Folder => Path.Combine(CliHarness.ToolFolder, "Samples", "Production");

    /// <summary>An 8x8 bitmap with ink in rows 1-6, different for every <paramref name="seed"/>.</summary>
    internal static TvfGlyph Art(int seed) => TvfGlyph.Create(8, 8, (x, y) =>
    {
        if (y is 0 or 7) return false;
        uint h = unchecked((uint)seed * 2654435761u ^ (uint)y * 40503u);
        h = unchecked((h ^ (h >> 13)) * 0x5BD1E995u);
        h ^= h >> 15;
        return ((h & 0x7E) & (0x80u >> x)) != 0 || (x == 1 && y == 1);
    });

    /// <summary>40 glyphs of 8x8 as raw rows: 26 capitals, a blank space, 10 digits, a dot, a blank and an extra.</summary>
    internal static byte[] BaseRows()
    {
        var bytes = new List<byte>();
        for (int i = 0; i < BaseGlyphs; i++)
        {
            TvfGlyph glyph = i is 0x1A or 0x26 ? TvfGlyph.Blank(8, 8) : Art(i);
            bytes.AddRange(glyph.Rows.ToArray());
        }
        return [.. bytes];
    }

    /// <summary>
    /// The second font: four accented capitals, an A identical to the base's, a B that differs from it, a blank space,
    /// an unmapped glyph, a blank no-break space and a dot with two names. Its legacy map "extra" counts 00-09.
    /// </summary>
    internal static TvfFont Accents()
    {
        TvfGlyph[] glyphs =
        [
            Art(100), Art(101), Art(102), Art(103), // Á É Í Ó
            Art(0),                                 // A, identical to the base's glyph 0
            Art(200),                               // B, other than the base's glyph 1
            TvfGlyph.Blank(8, 8),                   // space
            Art(201),                               // only in the legacy map
            TvfGlyph.Blank(8, 8),                   // no-break space
            Art(0x25),                              // the dot, identical to the base's glyph 0x25
        ];
        TvfFont font = FontEdits.New(8, 8, 7, glyphs.Length, "Synthetic Accents");
        for (int id = 0; id < glyphs.Length; id++) font = FontEdits.SetGlyph(font, id, glyphs[id]);
        (int Scalar, int Id)[] map = [(0xC1, 0), (0xC9, 1), (0xCD, 2), (0xD3, 3), (0x41, 4), (0x42, 5), (0x20, 6), (0xA0, 8), (0xB7, 9), (0x22C5, 9)];
        foreach ((int scalar, int id) in map) font = FontEdits.MapScalar(font, scalar, id);
        font = FontEdits.AddMap(font, "extra");
        for (int code = 0; code < glyphs.Length; code++) font = FontEdits.MapCode(font, "extra", code, code);
        return FontEdits.SetMetadata(font, font.Metadata with
        {
            Description = "Synthetic test font for the Font Designer command line.", Attribution = "TSharpVision project, MIT license.",
        });
    }

    /// <summary>A font of another cell: 8x10, baseline 8. A and B collide with other fonts; the bar (U+2502) is new.</summary>
    internal static TvfFont Tall()
    {
        TvfFont font = FontEdits.New(8, 10, 8, 3, "Synthetic Tall");
        // Ink from the top row to the bottom one: no 8-pixel cell can hold it.
        font = FontEdits.SetGlyph(font, 0, TvfGlyph.Create(8, 10, (x, _) => x is 2 or 5));
        font = FontEdits.SetGlyph(font, 1, TvfGlyph.Create(8, 10, (x, y) => (x + y) % 3 == 0));
        font = FontEdits.SetGlyph(font, 2, TvfGlyph.Create(8, 10, (x, _) => x is 3 or 4));
        return FontEdits.MapScalar(FontEdits.MapScalar(FontEdits.MapScalar(font, 0x41, 0), 0x42, 1), 0x2502, 2);
    }

    internal static IReadOnlyDictionary<string, byte[]> BinaryFiles() => new SortedDictionary<string, byte[]>(StringComparer.Ordinal)
    {
        ["base.bin"] = BaseRows(),
        ["accents.tvf"] = Accents().ToArray(),
        ["tall.tvf"] = Tall().ToArray(),
    };

    [Fact]
    public void SampleFilesAreCurrent()
    {
        bool regenerate = Environment.GetEnvironmentVariable("TSV_REGENERATE_FONT_SAMPLES") == "1";
        foreach ((string name, byte[] bytes) in BinaryFiles())
        {
            string path = Path.Combine(Folder, name);
            if (regenerate) File.WriteAllBytes(path, bytes);
            Assert.True(File.Exists(path), $"{name} is missing; run the tests with TSV_REGENERATE_FONT_SAMPLES=1.");
            Assert.Equal(bytes, File.ReadAllBytes(path));
        }
    }

    [Fact]
    public void TheArtIsDistinctAndInked()
    {
        TvfGlyph[] all = [.. Enumerable.Range(0, 300).Select(Art)];
        Assert.All(all, glyph => Assert.False(glyph.IsBlank));
        Assert.Equal(all.Length, all.Distinct().Count());
    }
}
