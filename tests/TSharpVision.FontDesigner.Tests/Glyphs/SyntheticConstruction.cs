using TSharpVision.FontDesigner.Editing;
using TSharpVision.FontDesigner.Glyphs;
using TSharpVision.FontDesigner.Tests.Cli;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Tests.Glyphs;

/// <summary>
/// The fonts of the synthetic glyph-construction sample in tools/TSharpVision.FontDesigner/Samples/Construction. Every
/// letter below was drawn for this project as plain art; nothing comes from a ROM, a program or another font.
/// <see cref="SampleFilesAreCurrent"/> checks the files in the repository; TSV_REGENERATE_FONT_SAMPLES=1 rewrites them.
/// </summary>
public sealed class SyntheticConstruction
{
    internal static string Folder => Path.Combine(CliHarness.ToolFolder, "Samples", "Construction");

    public const int Width = 8, Height = 10, Baseline = 8;

    // Each letter: the row its art starts at, then the rows. Capitals stand on rows 1-7, small letters on rows 3-7,
    // descenders reach row 9.
    private static readonly (char Letter, int Top, string[] Rows)[] s_letters =
    [
        ('A', 1, ["..###...", ".#...#..", ".#...#..", ".#####..", ".#...#..", ".#...#..", ".#...#.."]),
        ('C', 1, ["..####..", ".#......", ".#......", ".#......", ".#......", ".#......", "..####.."]),
        ('D', 1, [".####...", ".#...#..", ".#...#..", ".#...#..", ".#...#..", ".#...#..", ".####..."]),
        ('E', 1, [".#####..", ".#......", ".#......", ".####...", ".#......", ".#......", ".#####.."]),
        ('I', 1, ["..###...", "...#....", "...#....", "...#....", "...#....", "...#....", "..###..."]),
        ('L', 1, [".#......", ".#......", ".#......", ".#......", ".#......", ".#......", ".#####.."]),
        ('N', 1, [".#...#..", ".##..#..", ".#.#.#..", ".#..##..", ".#...#..", ".#...#..", ".#...#.."]),
        ('O', 1, ["..###...", ".#...#..", ".#...#..", ".#...#..", ".#...#..", ".#...#..", "..###..."]),
        ('R', 1, [".####...", ".#...#..", ".#...#..", ".####...", ".#.#....", ".#..#...", ".#...#.."]),
        ('S', 1, ["..####..", ".#......", ".#......", "..###...", ".....#..", ".....#..", ".####..."]),
        ('T', 1, [".#####..", "...#....", "...#....", "...#....", "...#....", "...#....", "...#...."]),
        ('U', 1, [".#...#..", ".#...#..", ".#...#..", ".#...#..", ".#...#..", ".#...#..", "..###..."]),
        ('Y', 1, [".#...#..", ".#...#..", "..#.#...", "...#....", "...#....", "...#....", "...#...."]),
        ('Z', 1, [".#####..", ".....#..", "....#...", "...#....", "..#.....", ".#......", ".#####.."]),
        ('a', 3, ["..###...", ".....#..", "..####..", ".#...#..", "..####.."]),
        ('c', 3, ["..###...", ".#......", ".#......", ".#......", "..###..."]),
        ('d', 1, [".....#..", ".....#..", "..####..", ".#...#..", ".#...#..", ".#...#..", "..####.."]),
        ('e', 3, ["..###...", ".#...#..", ".#####..", ".#......", "..###..."]),
        ('i', 1, ["...#....", "........", "..##....", "...#....", "...#....", "...#....", "..###..."]),
        ('l', 1, ["..##....", "...#....", "...#....", "...#....", "...#....", "...#....", "..###..."]),
        ('n', 3, [".####...", ".#...#..", ".#...#..", ".#...#..", ".#...#.."]),
        ('o', 3, ["..###...", ".#...#..", ".#...#..", ".#...#..", "..###..."]),
        ('r', 3, [".#.##...", ".##.....", ".#......", ".#......", ".#......"]),
        ('s', 3, ["..####..", ".#......", "..###...", ".....#..", ".####..."]),
        ('t', 1, ["..#.....", "..#.....", ".####...", "..#.....", "..#.....", "..#.....", "...##..."]),
        ('u', 3, [".#...#..", ".#...#..", ".#...#..", ".#...#..", "..####.."]),
        ('y', 3, [".#...#..", ".#...#..", ".#...#..", "..####..", ".....#..", "....#...", "..##...."]),
        ('z', 3, [".#####..", "....#...", "...#....", "..#.....", ".#####.."]),
        ('é', 0, ["....#...", "...#....", "........", "..###...", ".#...#..", ".#####..", ".#......", "..###..."]),
        ('\'', 1, ["...#....", "...#...."]),
        ('.', 6, ["...##...", "...##..."]),
        ('-', 4, [".####..."]),
        ('?', 1, ["..###...", ".#...#..", ".....#..", "....#...", "...#....", "........", "...#...."]),
    ];

    internal static TvfGlyph Letter(int top, string[] rows) => Bitmaps.FromArt(rows, Width, Height, 0, top);

    /// <summary>The document of the sample: an incomplete 8x10 font of plain letters, a space and some punctuation.</summary>
    internal static TvfFont Base()
    {
        TvfFont font = FontEdits.New(Width, Height, Baseline, 1, "Synthetic Construction");
        font = FontEdits.MapScalar(font, ' ', 0);
        foreach ((char letter, int top, string[] rows) in s_letters)
        {
            (font, int id) = FontEdits.Add(font, Letter(top, rows));
            font = FontEdits.MapScalar(font, letter, id);
        }
        return FontEdits.SetMetadata(font, font.Metadata with
        {
            Description = "Synthetic incomplete font for the glyph construction sample.", Attribution = "TSharpVision project, MIT license.",
        });
    }

    /// <summary>
    /// A reference font of another cell, 6x8 baseline 7, with digits drawn as plain seven-row strokes, an exclamation
    /// mark, and a glyph too wide for any 8-pixel cell is not in it: its cell is narrower. The digits are deliberately
    /// simple; they show placement on the baseline, not a design.
    /// </summary>
    internal static TvfFont Reference()
    {
        string[][] digits =
        [
            [".###..", "#...#.", "#..##.", "#.#.#.", "##..#.", "#...#.", ".###.."],
            ["..#...", ".##...", "..#...", "..#...", "..#...", "..#...", ".###.."],
            [".###..", "#...#.", "....#.", "...#..", "..#...", ".#....", "#####."],
            [".###..", "#...#.", "....#.", "..##..", "....#.", "#...#.", ".###.."],
            ["...#..", "..##..", ".#.#..", "#..#..", "#####.", "...#..", "...#.."],
            ["#####.", "#.....", "####..", "....#.", "....#.", "#...#.", ".###.."],
            [".###..", "#.....", "#.....", "####..", "#...#.", "#...#.", ".###.."],
            ["#####.", "....#.", "...#..", "..#...", "..#...", "..#...", "..#..."],
            [".###..", "#...#.", "#...#.", ".###..", "#...#.", "#...#.", ".###.."],
            [".###..", "#...#.", "#...#.", ".####.", "....#.", "....#.", ".###.."],
        ];
        TvfFont font = FontEdits.New(6, 8, 7, 1, "Synthetic Reference");
        for (int d = 0; d < 10; d++)
        {
            (font, int id) = FontEdits.Add(font, Bitmaps.FromArt(digits[d], 6, 8));
            font = FontEdits.MapScalar(font, '0' + d, id);
        }
        (font, int bang) = FontEdits.Add(font, Bitmaps.FromArt(["..#...", "..#...", "..#...", "..#...", "..#...", "......", "..#..."], 6, 8));
        font = FontEdits.MapScalar(font, '!', bang);
        return FontEdits.SetMetadata(font, font.Metadata with { Description = "Synthetic reference font.", Attribution = "TSharpVision project, MIT license." });
    }

    /// <summary>A reference whose cell is taller than the document's: its full-height bar cannot be placed in 8x10.</summary>
    internal static TvfFont Oversized()
    {
        TvfFont font = FontEdits.New(8, 14, 12, 1, "Synthetic Oversized");
        (font, int id) = FontEdits.Add(font, TvfGlyph.Create(8, 14, (x, _) => x is 3 or 4));
        return FontEdits.MapScalar(font, '|', id);
    }

    internal static IReadOnlyDictionary<string, byte[]> BinaryFiles() => new SortedDictionary<string, byte[]>(StringComparer.Ordinal)
    {
        ["construction-base.tvf"] = Base().ToArray(),
        ["construction-reference.tvf"] = Reference().ToArray(),
        ["construction-oversized.tvf"] = Oversized().ToArray(),
    };

    [Fact]
    public void SampleFilesAreCurrent()
    {
        bool regenerate = Environment.GetEnvironmentVariable("TSV_REGENERATE_FONT_SAMPLES") == "1";
        foreach ((string name, byte[] bytes) in BinaryFiles())
        {
            string path = Path.Combine(Folder, name);
            if (regenerate)
            {
                Directory.CreateDirectory(Folder);
                File.WriteAllBytes(path, bytes);
            }
            Assert.True(File.Exists(path), $"{name} is missing; run the tests with TSV_REGENERATE_FONT_SAMPLES=1.");
            Assert.Equal(bytes, File.ReadAllBytes(path));
        }
    }

    [Fact]
    public void TheLettersAreDistinctAndStandOnTheBaseline()
    {
        TvfFont font = Base();
        Assert.Equal(font.ToArray(), TvfFont.Load(font.ToArray()).ToArray());
        foreach ((char letter, _, _) in s_letters.Where(l => char.IsLetter(l.Letter) && l.Letter is not ('y' or 'é')))
            Assert.Equal(Baseline - 1, Bitmaps.Ink(font.GetGlyph(letter)!)!.Value.Bottom);
        Assert.Equal(font.Glyphs.Count - 1, font.Glyphs.Values.Where(g => !g.IsBlank).Distinct().Count());
    }
}
