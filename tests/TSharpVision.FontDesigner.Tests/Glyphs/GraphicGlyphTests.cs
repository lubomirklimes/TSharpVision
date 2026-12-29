using TSharpVision.FontDesigner.Editing;
using TSharpVision.FontDesigner.Glyphs;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Tests.Glyphs;

public sealed class GraphicGlyphTests
{
    internal static TvfFont Blank(int width, int height, int baseline) => FontEdits.New(width, height, baseline, 1, "Graphic Test");

    public static TheoryData<int, int> Cells() => new() { { 8, 8 }, { 8, 16 }, { 6, 6 }, { 8, 10 }, { 9, 14 }, { 7, 12 }, { 16, 32 } };

    [Theory]
    [MemberData(nameof(Cells))]
    public void EveryBoxGlyphValidatesAndEveryFrameJoins(int width, int height)
    {
        TvfFont font = Blank(width, height, height * 3 / 4);
        OperationResult result = GraphicGenerator.Apply(font, GraphicKind.Box, null, new GraphicOptions());
        Assert.Equal(Array.Empty<string>(), result.Findings.Where(f => f.Code == "structure").Select(f => f.Message));
        BoxGeometry geometry = BoxGeometry.Default(width, height);
        foreach (int scalar in BoxDrawing.Supported)
        {
            if (result.Font.GetGlyph(scalar) is not { } glyph)
            {
                Assert.Contains(result.Findings, f => f.Code == "not-generated" && f.Subject == $"U+{scalar:X4}");
                continue;
            }
            Assert.Empty(BoxDrawing.Validate(BoxDrawing.ArmsOf(scalar), geometry, glyph));
        }
        Assert.NotNull(result.Font.GetGlyph('┼'));
    }

    [Fact]
    public void LightCrossIsTwoStraightLines()
    {
        BoxGeometry g = BoxGeometry.Default(8, 16);
        (TvfGlyph cross, _) = BoxDrawing.Generate('┼', g);
        string[] expected = [.. Enumerable.Range(0, 16).Select(y => y == 7 ? "########" : "...#....")];
        Assert.Equal(expected, Bitmaps.ToArt(cross));
        Assert.True(cross[3, 0] && cross[3, 15] && cross[0, 7] && cross[7, 7]);
        Assert.Equal(8 + 15, Bitmaps.Count(cross));
    }

    [Fact]
    public void DoubleCornerJoinsOuterToOuterAndInnerToInner()
    {
        BoxGeometry g = BoxGeometry.Default(8, 8);
        (TvfGlyph corner, IReadOnlyList<string> problems) = BoxDrawing.Generate('╔', g);
        Assert.Empty(problems);
        // Two L-shaped lines, nested, not touching.
        Assert.Equal(2, Bitmaps.Components(corner));
        (TvfGlyph cross, _) = BoxDrawing.Generate('╬', g);
        Assert.Equal(4, Bitmaps.Components(cross));
    }

    [Fact]
    public void TooSmallCellsAreReportedNotDrawn()
    {
        TvfFont font = Blank(2, 2, 2);
        OperationResult result = GraphicGenerator.Apply(font, GraphicKind.Box, null, new GraphicOptions());
        Assert.Null(result.Font.GetGlyph('╬'));
        Assert.Contains(result.Findings, f => f.Code == "not-generated" && f.Subject == "U+256C");
        var ex = Assert.Throws<GlyphOperationException>(() => GraphicGenerator.Apply(font, GraphicKind.Box, ['╬'], new GraphicOptions()));
        Assert.Equal("unsupported", ex.Code);
    }

    [Fact]
    public void ExistingCharactersAreKeptUnlessReplacing()
    {
        TvfFont font = Blank(8, 8, 6);
        (font, int id) = FontEdits.Add(font, TvfGlyph.Blank(8, 8).WithPixel(0, 0, true));
        font = FontEdits.MapScalar(font, '─', id);
        OperationResult kept = GraphicGenerator.Apply(font, GraphicKind.Box, ['─', '│'], new GraphicOptions());
        Assert.Same(font.Glyphs[id], kept.Font.Glyphs[id]);
        Assert.Contains(kept.Findings, f => f.Code == "kept-existing");
        OperationResult replaced = GraphicGenerator.Apply(font, GraphicKind.Box, ['─'], new GraphicOptions(ExistingPolicy.Replace));
        Assert.Equal(id, replaced.Font.Unicode['─']);
        Assert.Equal(8, Bitmaps.Count(replaced.Font.Glyphs[id]));
    }

    [Fact]
    public void GeometryIsMeasuredFromTheFontsOwnLines()
    {
        TvfFont font = Blank(8, 12, 9);
        (font, int h) = FontEdits.Add(font, TvfGlyph.Create(8, 12, (x, y) => y is 4 or 5));
        font = FontEdits.MapScalar(font, '─', h);
        (font, int v) = FontEdits.Add(font, TvfGlyph.Create(8, 12, (x, y) => x == 2));
        font = FontEdits.MapScalar(font, '│', v);
        OperationResult result = GraphicGenerator.Apply(font, GraphicKind.Box, ['┌', '┘'], new GraphicOptions());
        TvfGlyph corner = result.Font.GetGlyph('┌')!;
        Assert.True(corner[7, 4] && corner[7, 5] && corner[2, 11]);
        Assert.Empty(GraphicGenerator.CheckFrames(result.Font));
    }

    public static TheoryData<int> Sides() => new() { 1, 2, 3, 5, 7, 8, 9, 10, 12, 14, 15, 16, 17, 31, 64 };

    [Theory]
    [MemberData(nameof(Sides))]
    public void BlockBoundariesAreMonotonicAndComplementary(int n)
    {
        for (int k = 0; k < 8; k++) Assert.True(BlockElements.Boundary(n, k) <= BlockElements.Boundary(n, k + 1));
        Assert.Equal(0, BlockElements.Boundary(n, 0));
        Assert.Equal(n, BlockElements.Boundary(n, 8));
    }

    [Theory]
    [InlineData(8, 8)]
    [InlineData(8, 16)]
    [InlineData(9, 14)]
    [InlineData(7, 11)]
    public void BlockElementsAreExactMasks(int width, int height)
    {
        OperationResult result = GraphicGenerator.Apply(Blank(width, height, height - 2), GraphicKind.Blocks, null, new GraphicOptions());
        Assert.DoesNotContain(result.Findings, f => f.Code == "structure" && f.Message.Contains("complementary"));
        TvfGlyph full = result.Font.GetGlyph('█')!;
        Assert.Equal(width * height, Bitmaps.Count(full));
        TvfGlyph upper = result.Font.GetGlyph('▀')!, lower = result.Font.GetGlyph('▄')!;
        Assert.Equal(width * height, Bitmaps.Count(upper) + Bitmaps.Count(lower));
        Assert.Equal(BlockElements.Boundary(height, 4) * width, Bitmaps.Count(upper));
        bool exact = height % 2 == 0;
        Assert.Equal(!exact, result.Findings.Any(f => f.Code == "approximate" && f.Subject == "U+2580"));
    }

    [Fact]
    public void ShadesTileWithoutSeamsAndDarkComplementsLight()
    {
        OperationResult result = GraphicGenerator.Apply(Blank(8, 16, 12), GraphicKind.Shades, null, new GraphicOptions());
        Assert.Equal(Array.Empty<string>(), result.Findings.Where(f => f.Code == "structure").Select(f => f.Message));
        TvfGlyph light = result.Font.GetGlyph('░')!, medium = result.Font.GetGlyph('▒')!, dark = result.Font.GetGlyph('▓')!;
        Assert.Equal(0.25, Shades.Density(light));
        Assert.Equal(0.5, Shades.Density(medium));
        Assert.Equal(0.75, Shades.Density(dark));
        Assert.Equal(0, Bitmaps.Overlap(light, dark));
        Assert.Equal((true, true), Shades.Tiles(medium, Bitmaps.Piece(["#.", ".#"])));
        Assert.Equal((true, true), Shades.Tiles(light, Bitmaps.Piece(["#...", "..#."])));
    }

    [Fact]
    public void ShadeTileThatDoesNotDivideIsRefusedUnlessSeamsAllowed()
    {
        var options = new GraphicOptions(ShadeTiles: new Dictionary<int, string> { [0x2591] = "#../.../..." });
        var ex = Assert.Throws<GlyphOperationException>(() => GraphicGenerator.Apply(Blank(8, 8, 6), GraphicKind.Shades, [0x2591], options));
        Assert.Equal("incompatible-geometry", ex.Code);
        OperationResult seamed = GraphicGenerator.Apply(Blank(8, 8, 6), GraphicKind.Shades, [0x2591], options with { AllowSeam = true });
        Assert.Contains(seamed.Findings, f => f.Code == "approximate" && f.Message.Contains("seam"));
        (bool h, bool v) = Shades.Tiles(seamed.Font.GetGlyph(0x2591)!, Bitmaps.Piece(["#..", "...", "..."]));
        Assert.False(h && v);
    }

    [Theory]
    [InlineData(8, 8)]
    [InlineData(8, 16)]
    [InlineData(6, 6)]
    public void SymbolsAreSymmetricAndSitOnTheLineAxis(int width, int height)
    {
        OperationResult result = GraphicGenerator.Apply(Blank(width, height, height - 2), GraphicKind.Symbols, null, new GraphicOptions());
        TvfGlyph left = result.Font.GetGlyph('←')!, right = result.Font.GetGlyph('→')!;
        Assert.Equal(Bitmaps.ToArt(right), Bitmaps.ToArt(GlyphTransform.Parse("flip-h").Apply(left, height - 2).Glyph));
        TvfGlyph up = result.Font.GetGlyph('▲')!, down = result.Font.GetGlyph('▼')!;
        Assert.Equal(Bitmaps.Count(up), Bitmaps.Count(down));
        BoxGeometry g = BoxGeometry.Default(width, height);
        Assert.True(left[width / 2, g.LightRows[0]]);
    }
}
