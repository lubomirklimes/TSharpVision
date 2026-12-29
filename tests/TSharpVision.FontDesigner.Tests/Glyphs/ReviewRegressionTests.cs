using TSharpVision.FontDesigner.Cli;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.FontDesigner.Glyphs;
using TSharpVision.FontDesigner.Tests.Cli;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Tests.Glyphs;

/// <summary>Inputs found by the independent review that once crashed or misbehaved; each must now be refused or reported.</summary>
public sealed class ReviewRegressionTests
{
    private static TvfFont Blank(int width, int height, int baseline) => GraphicGlyphTests.Blank(width, height, baseline);

    [Fact]
    public void ZeroLineThicknessIsRefusedNotACrash()
    {
        var ex = Assert.Throws<GlyphOperationException>(() => BoxGeometry.Default(8, 8, new BoxGeometry.Settings(Rows: 0)));
        Assert.Equal("invalid-operation", ex.Code);
        ex = Assert.Throws<GlyphOperationException>(() => GraphicGenerator.Apply(Blank(8, 8, 6), GraphicKind.Box, null,
            new GraphicOptions(Geometry: new BoxGeometry.Settings(Columns: 0))));
        Assert.Equal("invalid-operation", ex.Code);
    }

    [Fact]
    public void ZeroThicknessInARecipeIsMalformed()
    {
        const string json = """
            { "format": "tsharpvision-glyph-recipes", "version": 1,
              "recipes": [ { "id": "h", "target": "U+2500", "op": "generate", "rows": 0 } ] }
            """;
        var ex = Assert.Throws<GlyphOperationException>(() => RecipeBook.Parse(System.Text.Encoding.UTF8.GetBytes(json), "test.json"));
        Assert.Equal("invalid-recipe", ex.Code);
    }

    [Fact]
    public void SymbolsInAWideShortCellAreReportedNotACrash()
    {
        OperationResult result = GraphicGenerator.Apply(Blank(16, 6, 5), GraphicKind.Symbols, null, new GraphicOptions());
        Assert.Null(result.Font.GetGlyph(0x25B2));
        Assert.Contains(result.Findings, f => f.Code == "not-generated" && f.Subject == "U+25B2");
    }

    [Fact]
    public void AMarkWiderThanTheCellIsNotPlacedBelow()
    {
        TvfFont font = Blank(8, 10, 8);
        var work = new FontWork(font);
        work.Put('c', Bitmaps.FromArt([".####.", "#.....", "#.....", ".####."], 8, 10, 1, 4), Construction.Of("test", "test", sources: []), ExistingPolicy.Fail);
        var art = new Dictionary<Mark, IReadOnlyList<string>> { [Mark.Cedilla] = ["##########"] };
        AccentProposal proposal = AccentComposer.Make(new FontSet(work.Font), 'ç', null, null, new AccentOptions(Art: art));
        Assert.Null(proposal.Glyph);
    }

    [Fact]
    public void ReplacingASharedGlyphGivesTheTargetItsOwnGlyph()
    {
        TvfFont font = Blank(8, 8, 6);
        (font, int id) = FontEdits.Add(font, TvfGlyph.Blank(8, 8));
        font = FontEdits.MapScalar(FontEdits.MapScalar(font, '─', id), '━', id);
        OperationResult result = GraphicGenerator.Apply(font, GraphicKind.Box, ['─', '━'], new GraphicOptions(ExistingPolicy.Replace));
        TvfGlyph light = result.Font.GetGlyph('─')!, heavy = result.Font.GetGlyph('━')!;
        Assert.NotEqual(light, heavy);
        Assert.Equal(BoxDrawing.Generate('─', BoxGeometry.Default(8, 8)).Glyph, light);
        Assert.Contains(result.Findings, f => f.Code == "unshared");
    }

    [Fact]
    public void AllowingASeamLetsADefaultShadeFillAnyCell()
    {
        Assert.Throws<GlyphOperationException>(() => GraphicGenerator.Apply(Blank(7, 9, 7), GraphicKind.Shades, [0x2592], new GraphicOptions()));
        OperationResult result = GraphicGenerator.Apply(Blank(7, 9, 7), GraphicKind.Shades, [0x2592], new GraphicOptions(AllowSeam: true));
        Assert.NotNull(result.Font.GetGlyph(0x2592));
        Assert.Contains(result.Findings, f => f.Code == "approximate");
    }

    [Theory]
    [InlineData("--generate", "--kind", "box", "--thickness", "0,1")]
    [InlineData("--generate", "--kind", "symbols", "--stroke", "1000000000")]
    [InlineData("--generate", "--kind", "shades", "--chars", "U+2592", "--tile", "##/#")]
    [InlineData("--transform", "--glyphs", "#x", "--op", "invert")]
    [InlineData("--compose", "--target", "U+00F8", "--component", "art=##/#")]
    public void MalformedOptionsAreUsageErrorsBeforeAnyFileIsRead(params string[] args)
    {
        using var work = new Workspace();
        string[] all = [args[0], "missing.tvf", "--dry-run", .. args[1..]];
        CliRun run = CliHarness.Run(work.At("."), all);
        Assert.Equal(ExitCode.Usage, run.Exit);
    }

    [Fact]
    public void DuplicateReferencesInAManifestAreRefused()
    {
        using var work = new Workspace();
        string folder = work.At("dup");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "dup.batch.json"), """
            { "format": "tsharpvision-font-batch", "version": 1, "steps": [
              { "op": "open", "name": "base", "input": "base.tvf" },
              { "op": "open", "name": "ref", "input": "ref.tvf" },
              { "op": "compose", "font": "base", "target": "U+00F8", "components": ["o;font=ref"], "references": ["ref", "ref"] } ] }
            """);
        CliRun run = CliHarness.Run(folder, "--batch", "dup.batch.json");
        Assert.Equal(ExitCode.Usage, run.Exit);
    }
}
