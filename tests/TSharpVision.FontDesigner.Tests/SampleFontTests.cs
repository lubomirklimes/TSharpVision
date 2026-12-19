using TSharpVision.FontDesigner.Editing;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Tests;

/// <summary>
/// The shipped sample is original art: its text source and the Designer's Czech command give exactly its bytes. Set
/// <c>TSV_REGENERATE_SAMPLE_FONT=1</c> to write it after editing the source.
/// </summary>
public sealed class SampleFontTests
{
    private const int Width = 8, Height = 12, Baseline = 10, Left = 1, Top = 3;

    private static TvfFont Build()
    {
        string source = Synthetic.RepositoryFile("tools/TSharpVision.FontDesigner/Samples/tsharpvision-sample.txt");
        var font = new TvfFont
        {
            Width = Width, Height = Height, Baseline = Baseline,
            Metadata = new TvfMetadata("TSharpVision Sample",
                "An original 8x12 bitmap font for trying TVF: ASCII and Czech.",
                "tsharpvision-sample.txt",
                "TSharpVision project, MIT license."),
        };
        int id = 0;
        foreach (string line in File.ReadAllLines(source).Where(l => l.Length > 0 && !IsComment(l)))
        {
            string[] parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            int scalar = parts[0] == "SP" ? ' ' : parts[0][0];
            string[] rows = parts[1..];
            Assert.All(rows, row => Assert.Equal(5, row.Length));
            TvfGlyph glyph = TvfGlyph.Create(Width, Height,
                (x, y) => y - Top >= 0 && y - Top < rows.Length && x - Left is >= 0 and < 5 && rows[y - Top][x - Left] == '#');
            font = font with { Glyphs = font.Glyphs.Add(id, glyph), Unicode = font.Unicode.Add(scalar, id) };
            id++;
        }
        Assert.Equal(Enumerable.Range(0x20, 95), font.Unicode.Keys);
        return CzechDiacritics.Accept(font, CzechDiacritics.Propose(font));

        // The glyph of '#' starts like a comment, and then has two blanks.
        static bool IsComment(string line) =>
            line == "#" || (line.StartsWith("# ", StringComparison.Ordinal) && !line.StartsWith("#  ", StringComparison.Ordinal));
    }

    [Fact]
    public void The_sample_is_what_its_source_says()
    {
        byte[] built = TvfWriter.Write(Build());
        if (Environment.GetEnvironmentVariable("TSV_REGENERATE_SAMPLE_FONT") == "1") File.WriteAllBytes(Synthetic.Sample, built);
        Assert.Equal(built, File.ReadAllBytes(Synthetic.Sample));
    }

    [Fact]
    public void The_sample_covers_ASCII_and_Czech_with_distinct_shapes()
    {
        TvfFont font = TvfReader.ReadFile(Synthetic.Sample);
        Assert.Equal(125, font.Glyphs.Count);
        Assert.Empty(font.Maps);
        Assert.True(font.GlyphForScalar(' ')!.IsBlank);

        string all = string.Concat(Enumerable.Range(0x21, 94).Select(c => (char)c)) + CzechDiacritics.Letters;
        foreach (char c in all) Assert.False(font.GlyphForScalar(c)!.IsBlank, $"U+{(int)c:X4}");
        string[] same = [.. all.GroupBy(c => Convert.ToHexString(font.GlyphForScalar(c)!.Rows))
            .Where(group => group.Count() > 1).Select(group => string.Concat(group))];
        Assert.Empty(same);
    }
}
