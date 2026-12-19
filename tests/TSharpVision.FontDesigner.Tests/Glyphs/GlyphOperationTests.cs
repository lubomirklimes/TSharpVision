using TSharpVision.FontDesigner.Editing;
using TSharpVision.FontDesigner.Glyphs;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Tests.Glyphs;

/// <summary>Primitives, transformations, morphology and composition, on project-authored bitmaps.</summary>
public sealed class GlyphOperationTests
{
    internal static TvfGlyph Art(params string[] rows) => Bitmaps.Piece(rows);

    internal static string[] Rows(TvfGlyph glyph) => Bitmaps.ToArt(glyph);

    private static TvfGlyph Step(TvfGlyph glyph, string step, int baseline = 0) =>
        GlyphTransform.Parse(step).Apply(glyph, baseline == 0 ? glyph.Height : baseline).Glyph;

    // An asymmetric 5x6 test shape: an L with a dot.
    private static readonly TvfGlyph s_shape = Art(
        ".....",
        ".#...",
        ".#.#.",
        ".#...",
        ".###.",
        ".....");

    [Fact]
    public void PrimitivesCountCompareAndFindInk()
    {
        TvfGlyph a = s_shape, b = Step(s_shape, "flip-h");
        Assert.Equal(7, Bitmaps.Count(a));
        Assert.Equal(new InkBox(1, 1, 3, 4), Bitmaps.Ink(a));
        Assert.Null(Bitmaps.Ink(TvfGlyph.Blank(5, 6)));
        Assert.Equal(Bitmaps.Count(Bitmaps.Difference(a, b)), Bitmaps.Distance(a, b));
        Assert.Equal(2, Bitmaps.Components(a));
        Assert.Equal(1, Bitmaps.Holes(Art("###", "#.#", "###")));
        Assert.Equal(0, Bitmaps.Holes(Art("###", "#..", "###")));
        var ex = Assert.Throws<GlyphOperationException>(() => Bitmaps.Distance(a, TvfGlyph.Blank(4, 6)));
        Assert.Equal("incompatible-geometry", ex.Code);
    }

    [Fact]
    public void TransformsInvertThemselvesWherePixelsAllowIt()
    {
        Assert.Equal(Rows(s_shape), Rows(Step(Step(s_shape, "flip-h"), "flip-h")));
        Assert.Equal(Rows(s_shape), Rows(Step(Step(s_shape, "flip-v"), "flip-v")));
        Assert.Equal(Rows(s_shape), Rows(Step(Step(s_shape, "invert"), "invert")));
        Assert.Equal(Rows(s_shape), Rows(Step(Step(s_shape, "rotate:180"), "rotate:180")));
        // Quarter turns of a box whose sides differ in parity round toward the top left, so the shapes agree and the
        // position may differ by a pixel.
        Assert.Equal(Rows(Bitmaps.Crop(Step(s_shape, "rotate:180"))!), Rows(Bitmaps.Crop(Step(Step(s_shape, "rotate:90"), "rotate:90"))!));
        Assert.Equal(Rows(Bitmaps.Crop(s_shape)!), Rows(Bitmaps.Crop(Step(Step(s_shape, "rotate:90"), "rotate:270"))!));
        Assert.Equal(Rows(s_shape), Rows(Step(Step(s_shape, "translate:1,1"), "translate:-1,-1")));
    }

    [Fact]
    public void FlipWithinTheInkBoxKeepsThePosition()
    {
        TvfGlyph flipped = Step(s_shape, "flip-h:ink");
        Assert.Equal(Bitmaps.Ink(s_shape), Bitmaps.Ink(flipped));
        Assert.Equal([".....", "...#.", ".#.#.", "...#.", ".###.", "....."], Rows(flipped));
    }

    [Fact]
    public void RotationOnANonSquareCellTurnsTheInkBoxAndSaysSo()
    {
        TvfGlyph bar = Art("......", "######", "......", "......");
        StepOutcome turned = GlyphTransform.Parse("rotate:90").Apply(bar, 4);
        Assert.True(turned.Clipped > 0);
        TvfGlyph cell = TvfGlyph.Create(6, 8, (x, y) => y == 4 && x < 6);
        StepOutcome ok = GlyphTransform.Parse("rotate:90").Apply(cell, 7);
        Assert.Equal(0, ok.Clipped);
        Assert.Equal(new InkBox(2, 1, 1, 6), Bitmaps.Ink(ok.Glyph));
        Assert.Contains(ok.Notes, n => n.Contains("nothing was stretched"));
    }

    [Fact]
    public void TranslateOutOfTheCellIsCountedAndRejectedByDefault()
    {
        TvfFont font = FontEdits.New(5, 6, 5, 1, "T");
        font = FontEdits.SetGlyph(font, 0, s_shape);
        var ex = Assert.Throws<GlyphOperationException>(() =>
            GlyphTransforms.Apply(font, [0], [GlyphTransform.Parse("translate:3,0")], OverflowPolicy.Reject));
        Assert.Equal("clipping", ex.Code);
        OperationResult clipped = GlyphTransforms.Apply(font, [0], [GlyphTransform.Parse("translate:3,0")], OverflowPolicy.Clip);
        Assert.Equal(3, clipped.Clipped);
        Assert.Contains(clipped.Findings, f => f.Code == "clipped");
        Assert.Same(s_shape, font.Glyphs[0]);
    }

    [Fact]
    public void ScaleAndResampleAreIntegerNearestNeighbour()
    {
        TvfGlyph dot = TvfGlyph.Create(8, 8, (x, y) => (x, y) is (3, 6) or (4, 6) or (3, 5));
        TvfGlyph big = Step(dot, "scale:2", 7);
        Assert.Equal(12, Bitmaps.Count(big));
        Assert.Equal(6, Bitmaps.Ink(big)!.Value.Bottom);
        StepOutcome down = GlyphTransform.Parse("resample:1,1").Apply(dot, 7);
        Assert.True(down.Removed > 0);
        Assert.Contains(down.Notes, n => n.Contains("not sampled"));
    }

    [Fact]
    public void ShearMovesRowsAboveThePivot()
    {
        TvfGlyph stem = TvfGlyph.Create(8, 8, (x, y) => x == 2 && y < 7);
        TvfGlyph slanted = Step(stem, "shear:2", 7);
        Assert.True(slanted[2, 6] && slanted[3, 4] && slanted[5, 0]);
        Assert.Equal(7, Bitmaps.Count(slanted));
    }

    [Fact]
    public void AlignAndBaselinePlaceTheInkBox()
    {
        TvfGlyph moved = Step(s_shape, "align:right,top,0");
        Assert.Equal(new InkBox(2, 0, 3, 4), Bitmaps.Ink(moved));
        TvfGlyph standing = Step(s_shape, "baseline", 5);
        Assert.Equal(4, Bitmaps.Ink(standing)!.Value.Bottom);
    }

    [Fact]
    public void RowOperationsKeepStrokeWeight()
    {
        TvfGlyph tall = Art("#..#", "#..#", "#..#", "####", "#..#", "#..#");
        Assert.Equal([2, 5], Bitmaps.ElidableRows(tall, 2).Order());
        TvfGlyph shorter = Step(tall, "elide:1");
        Assert.Equal(Bitmaps.Count(tall) - 2, Bitmaps.Count(shorter));
        Assert.True(Bitmaps.RowEmpty(shorter, 0));
        var ex = Assert.Throws<GlyphOperationException>(() => Step(Art("#.", ".#", "#."), "elide:1"));
        Assert.Equal("no-room", ex.Code);
        (TvfGlyph doubled, int lost) = Bitmaps.InsertRow(Art("....", "#..#", "####"), 2);
        Assert.Equal(0, lost);
        Assert.Equal(["#..#", "####", "####"], Rows(doubled));
    }

    [Fact]
    public void MorphologyGrowsShrinksAndReportsTopology()
    {
        TvfGlyph ring = Art(".....", ".###.", ".#.#.", ".###.", ".....");
        StepOutcome grown = GlyphTransform.Parse("dilate:cross").Apply(ring, 5);
        Assert.Contains(grown.Notes, n => n.Contains("hole"));
        Assert.Equal(0, Bitmaps.Holes(grown.Glyph));
        TvfGlyph eroded = Morphology.Erode(Art("###", "###", "###"), StructuringElement.Cross);
        Assert.Equal(1, Bitmaps.Count(eroded));
        TvfGlyph extended = Morphology.Erode(Art("###", "###", "###"), StructuringElement.Cross, 1, extendEdges: true);
        Assert.Equal(9, Bitmaps.Count(extended));
        TvfGlyph thick = Step(TvfGlyph.Create(6, 6, (x, y) => x == 2), "thicken-h:1");
        Assert.True(thick[3, 0] && !thick[1, 0]);
        Assert.Equal(Bitmaps.Count(Art("###", "#.#", "###")), Bitmaps.Count(Morphology.InnerOutline(Art("###", "###", "###"), StructuringElement.Cross)));
        (TvfGlyph clippedGrow, int clipped) = Morphology.Dilate(Art("#..", "...", "..."), StructuringElement.Square);
        Assert.Equal(5, clipped);
        Assert.Equal(4, Bitmaps.Count(clippedGrow));
    }

    [Fact]
    public void ParsingRejectsUnknownStepsAndBadArgumentsWithTheSyntax()
    {
        Assert.Equal("invalid-operation", Assert.Throws<GlyphOperationException>(() => GlyphTransform.Parse("spin:2")).Code);
        Assert.Contains("rotate:90|180|270", Assert.Throws<GlyphOperationException>(() => GlyphTransform.Parse("rotate")).Message);
        Assert.Throws<GlyphOperationException>(() => GlyphTransform.Parse("rotate:45"));
        Assert.Throws<GlyphOperationException>(() => GlyphTransform.Parse("scale:9"));
        Assert.Throws<GlyphOperationException>(() => GlyphTransform.ParseAll(Enumerable.Repeat("invert", GlyphTransform.MaxSteps + 1)));
        foreach ((string name, string syntax, _) in GlyphTransform.Catalog)
            Assert.StartsWith(name, syntax);
        foreach (string text in new[] { "erode:square,2,extend", "align:center,baseline,1", "dilate:h,3", "outline:inner,square", "scale:2,top",
                     "translate:-1,2", "flip-h:ink", "shear:-2,5", "crop:0,1,3,4", "thicken-v:1,both", "baseline:1", "invert" })
            Assert.Equal(text, GlyphTransform.Parse(text).Text);
    }

    [Fact]
    public void CellPaddingIsTheOnlyWayToChangeTheCell()
    {
        TvfFont font = FontEdits.SetGlyph(FontEdits.New(5, 6, 5, 1, "T"), 0, s_shape);
        OperationResult padded = GlyphTransforms.PadCell(font, 1, 2, 0, 0, OverflowPolicy.Reject);
        Assert.Equal((6, 8, 7), (padded.Font.Width, padded.Font.Height, padded.Font.Baseline));
        Assert.Equal(Bitmaps.Count(s_shape), Bitmaps.Count(padded.Font.Glyphs[0]));
        Assert.Equal("clipping", Assert.Throws<GlyphOperationException>(() => GlyphTransforms.PadCell(font, -2, 0, 0, 0, OverflowPolicy.Reject)).Code);
        Assert.Equal("incompatible-geometry", Assert.Throws<GlyphOperationException>(() => GlyphTransforms.PadCell(font, 0, 0, 60, 0, OverflowPolicy.Reject)).Code);
    }

    [Fact]
    public void BlendModesHaveExactSemantics()
    {
        TvfFont font = FontEdits.New(4, 4, 4, 1, "T");
        var fonts = new FontSet(font);
        GlyphComponent A(string art, BlendMode mode) => new(null, art.Split('/'), [], 0, 0, mode);
        TvfGlyph Run(BlendMode mode) => GlyphCompose.Compose(fonts, 4, 4, 4,
            [A("##../##../..../....", BlendMode.Or), A(".##./.##./..../....", mode)], OverflowPolicy.Reject).Glyph;
        Assert.Equal("###./###./..../....", string.Join("/", Rows(Run(BlendMode.Or))));
        Assert.Equal(".#../.#../..../....", string.Join("/", Rows(Run(BlendMode.And))));
        Assert.Equal("#.#./#.#./..../....", string.Join("/", Rows(Run(BlendMode.Xor))));
        Assert.Equal("#.../#.../..../....", string.Join("/", Rows(Run(BlendMode.Subtract))));
        Assert.Equal(".##./.##./..../....", string.Join("/", Rows(Run(BlendMode.Replace))));
    }

    [Fact]
    public void CompositionReadsSourcesWithoutChangingThemAndRefusesClipping()
    {
        TvfFont font = FontEdits.New(6, 8, 7, 1, "T");
        (font, int l) = FontEdits.Add(font, TvfGlyph.Create(6, 8, (x, y) => (x == 1 && y is >= 1 and <= 6) || (y == 6 && x is >= 1 and <= 4)));
        font = FontEdits.MapScalar(font, 'L', l);
        var fonts = new FontSet(font);
        // Ragged art is malformed: refused when the component is read, before any composition.
        Assert.Throws<GlyphOperationException>(() => GlyphCompose.ParseComponent("art=##/;dx=0;dy=3"));
        Assert.Throws<GlyphOperationException>(() => GlyphCompose.ParseComponent("art=##/#"));
        GlyphComponent stroke = GlyphCompose.ParseComponent("art=##;dx=0;dy=3");
        Composed composed = GlyphCompose.Compose(fonts, 6, 8, 7, [GlyphCompose.ParseComponent("L"), stroke], OverflowPolicy.Reject);
        Assert.True(composed.Glyph[0, 3] && composed.Glyph[1, 3]);
        Assert.Single(composed.Sources);
        Assert.Same(font, fonts.Document);
        Assert.Contains(composed.Notes, n => n.Contains("overlaps"));
        var ex = Assert.Throws<GlyphOperationException>(() => GlyphCompose.Compose(fonts, 6, 8, 7,
            [GlyphCompose.ParseComponent("L;dx=4")], OverflowPolicy.Reject));
        Assert.Equal("clipping", ex.Code);
        Assert.Equal("missing-source", Assert.Throws<GlyphOperationException>(() => GlyphCompose.Compose(fonts, 6, 8, 7,
            [GlyphCompose.ParseComponent("Q")], OverflowPolicy.Reject)).Code);
        Assert.Equal("missing-source", Assert.Throws<GlyphOperationException>(() => GlyphCompose.Compose(fonts, 6, 8, 7,
            [GlyphCompose.ParseComponent("L;font=nowhere")], OverflowPolicy.Reject)).Code);
    }

    [Fact]
    public void ComponentsFromAReferenceOfAnotherCellArePlacedOnTheBaseline()
    {
        TvfFont small = FontEdits.New(4, 6, 5, 1, "S");
        (small, int dot) = FontEdits.Add(small, TvfGlyph.Create(4, 6, (x, y) => x == 1 && y == 4));
        small = FontEdits.MapScalar(small, '.', dot);
        var fonts = new FontSet(FontEdits.New(8, 10, 8, 1, "T"), new Dictionary<string, TvfFont> { ["small"] = small });
        Composed c = GlyphCompose.Compose(fonts, 8, 10, 8, [GlyphCompose.ParseComponent(".;font=small")], OverflowPolicy.Reject);
        Assert.Equal(new InkBox(3, 7, 1, 1), Bitmaps.Ink(c.Glyph));
        Assert.Contains(c.Notes, n => n.Contains("placed centered"));
        Assert.Equal("small", c.Sources[0].Font);
    }
}
