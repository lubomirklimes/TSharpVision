using System.Text;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.FontDesigner.Glyphs;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Tests.Glyphs;

/// <summary>Diacritics, recipes, repertoire completion, similarity and provenance on the synthetic construction font.</summary>
public sealed class ConstructionTests
{
    private static FontSet Fonts() => new(SyntheticConstruction.Base(),
        new Dictionary<string, TvfFont> { ["ref"] = SyntheticConstruction.Reference(), ["big"] = SyntheticConstruction.Oversized() });

    private static RecipeBook Book(string json) => RecipeBook.Parse(Encoding.UTF8.GetBytes(json), "test.json");

    private const string Head = "{\"format\":\"tsharpvision-glyph-recipes\",\"version\":1,\"recipes\":[";

    [Fact]
    public void SmallLettersTakeMarksInFreeRowsAndKeepTheirBase()
    {
        FontSet fonts = Fonts();
        IReadOnlyList<AccentProposal> proposals = AccentComposer.Propose(fonts, "čšžřňáíóúýě".Select(c => (int)c), new AccentOptions());
        Assert.All(proposals, p => Assert.True(p.Glyph != null && p.IsSafe, $"{(char)p.Scalar}: {p.Note}"));
        TvfGlyph c = fonts.Document.GetGlyph('c')!, caron = proposals[0].Glyph!;
        Assert.Equal(Bitmaps.Count(c), Bitmaps.Overlap(c, caron));
        Assert.True(Bitmaps.Ink(caron)!.Value.Y < Bitmaps.Ink(c)!.Value.Y - 1);
        // The acute is the document's own, taken from é.
        AccentProposal a = proposals.Single(p => p.Scalar == 'á');
        Assert.Contains(a.Construction!.Sources, s => s.Scalar == 'é');
    }

    [Fact]
    public void CapitalsWithoutRoomAreRefusedWithAlternativesThenMadeWhenShorteningIsAllowed()
    {
        FontSet fonts = Fonts();
        AccentProposal refused = AccentComposer.Make(fonts, 'Č', null, null, new AccentOptions());
        Assert.Null(refused.Glyph);
        Assert.Contains("room elide", refused.Note);
        AccentProposal elided = AccentComposer.Make(fonts, 'Č', null, null, new AccentOptions(RoomPolicy.Elide));
        Assert.NotNull(elided.Glyph);
        Assert.False(elided.IsSafe);
        Assert.Contains("repeated row", elided.Note);
    }

    [Fact]
    public void CaronBesideDTLAndDotlessIAreRules()
    {
        FontSet fonts = Fonts();
        AccentProposal d = AccentComposer.Make(fonts, 'ď', null, null, new AccentOptions());
        Assert.NotNull(d.Glyph);
        Assert.Contains("beside", d.Note);
        TvfGlyph plain = fonts.Document.GetGlyph('d')!;
        Assert.True(Bitmaps.Ink(d.Glyph!)!.Value.Right > Bitmaps.Ink(plain)!.Value.Right);
        // With the rule off, the caron goes above d, which has no room: refused, not clipped.
        AccentProposal above = AccentComposer.Make(fonts, 'ď', null, null, new AccentOptions(BesideLetters: ""));
        Assert.Null(above.Glyph);
        AccentProposal i = AccentComposer.Make(fonts, 'í', null, null, new AccentOptions());
        Assert.NotNull(i.Glyph);
        Assert.Contains("dot", i.Note);
        Assert.Equal(2, Bitmaps.Components(i.Glyph!));
    }

    [Fact]
    public void AccentsBelowAndMissingBasesAreReported()
    {
        FontSet fonts = Fonts();
        AccentProposal cedilla = AccentComposer.Make(fonts, 'ç', null, null, new AccentOptions());
        Assert.NotNull(cedilla.Glyph);
        Assert.True(Bitmaps.Ink(cedilla.Glyph!)!.Value.Bottom >= SyntheticConstruction.Baseline);
        AccentProposal missing = AccentComposer.Make(fonts, 'ğ', null, null, new AccentOptions());
        Assert.Null(missing.Glyph);
        Assert.Contains("not mapped", missing.Note);
        OperationResult applied = AccentComposer.Apply(fonts.Document, [cedilla, missing]);
        Assert.Single(applied.Added);
        Assert.Equal('ç', applied.Added[0].Scalars[0]);
    }

    [Fact]
    public void RecipesRunInDependencyOrderAndRecordTheirConstruction()
    {
        RecipeBook book = Book(Head + """
            {"id":"o-acute-slash","target":"U+01FF","op":"accent","source":"U+00F8","marks":["acute"]},
            {"id":"o-slash","target":"U+00F8","op":"compose","components":["o","art=......#/.....#./....#../...#.../..#..../.#...../#......;dy=2"]},
            {"id":"turned-a","target":"U+0250","op":"transform","source":"a","transforms":["rotate:180"]},
            {"id":"degree","target":"U+00B0","op":"bitmap","art":["..##....",".#..#...","..##....","........","........","........","........","........","........","........"]},
            {"id":"nbsp","target":"U+00A0","op":"alias","source":" "},
            {"id":"ru","target":"U+2500","op":"generate"},
            {"id":"z-bar","target":"Z","op":"compose","mode":"alternative","components":["Z","art=..###...;dy=4"]},
            {"id":"digit","target":"7","op":"copy","source":"7","font":"ref"}
            ]}
            """);
        IReadOnlyList<GlyphRecipe> order = RecipeRunner.Order(book.Recipes);
        Assert.True(order.ToList().FindIndex(r => r.Id == "o-slash") < order.ToList().FindIndex(r => r.Id == "o-acute-slash"));
        FontSet fonts = Fonts();
        TvfFont before = fonts.Document;
        RecipeRun run = RecipeRunner.Run(fonts, book);
        Assert.Same(before, fonts.Document);
        Assert.False(run.Failed);
        TvfFont after = run.Result.Font;
        foreach (int s in new[] { 0x01FF, 0xF8, 0x250, 0xB0, 0x2500, '7' }) Assert.NotNull(after.GetGlyph(s));
        Assert.Equal(after.Unicode[' '], after.Unicode[0xA0]);
        Assert.Equal(before.Unicode['Z'], after.Unicode['Z']);
        Assert.Equal(before.Glyphs.Count + 7, after.Glyphs.Count);
        Assert.Contains(run.Result.Constructions.Values, c => c.Recipe == "z-bar");
        Assert.Equal("ref", run.Result.Constructions[after.Unicode['7']].Sources[0].Font);
        Assert.Equal(after.ToArray(), TvfFont.Load(after.ToArray()).ToArray());
    }

    [Fact]
    public void RecipeFilesAreReadStrictlyAndCyclesAreRefused()
    {
        Assert.Equal("cyclic-recipe", Assert.Throws<GlyphOperationException>(() => RecipeRunner.Order(Book(Head + """
            {"id":"a","target":"U+E000","op":"transform","source":"U+E001","transforms":["invert"]},
            {"id":"b","target":"U+E001","op":"transform","source":"U+E002","transforms":["invert"]},
            {"id":"c","target":"U+E002","op":"transform","source":"U+E000","transforms":["invert"]}]}
            """).Recipes)).Code);
        Assert.Equal("mapping-conflict", Assert.Throws<GlyphOperationException>(() => Book(Head + """
            {"id":"a","target":"x","op":"alias","source":"a"},{"id":"b","target":"x","op":"alias","source":"e"}]}
            """)).Code);
        string[] bad =
        [
            Head + """{"id":"a","target":"x","op":"script","source":"a"}]}""",
            Head + """{"id":"a","target":"x","op":"alias","source":"a","exec":"rm"}]}""",
            Head + """{"id":"a","target":"x","op":"transform","source":"a","transforms":["spin"]}]}""",
            Head.Replace("\"version\":1", "\"version\":2") + """{"id":"a","target":"x","op":"alias","source":"a"}]}""",
            Head + "]}",
            "not json",
        ];
        foreach (string text in bad)
            Assert.Equal("invalid-recipe", Assert.Throws<GlyphOperationException>(() => Book(text)).Code);
    }

    [Fact]
    public void RecipeRefusalsChangeNothingUnlessAskedToKeepGoing()
    {
        RecipeBook book = Book(Head + """
            {"id":"ok","target":"U+00B7","op":"transform","source":".","transforms":["translate:0,-2"]},
            {"id":"lost","target":"U+E000","op":"transform","source":"q","transforms":["invert"]},
            {"id":"after","target":"U+E001","op":"transform","source":"U+E000","transforms":["invert"]},
            {"id":"clip","target":"U+E002","op":"transform","source":"T","transforms":["translate:0,-3"]},
            {"id":"wide","target":"|","op":"copy","source":"|","font":"big"}]}
            """);
        FontSet fonts = Fonts();
        var ex = Assert.Throws<GlyphOperationException>(() => RecipeRunner.Run(fonts, book));
        Assert.Equal("missing-source", ex.Code);
        Assert.Contains("Nothing was changed", ex.Message);
        RecipeRun run = RecipeRunner.Run(fonts, book, keepGoing: true);
        Assert.True(run.Failed);
        Dictionary<string, string> status = run.Outcomes.ToDictionary(o => o.Recipe.Id, o => o.Status);
        Assert.Equal("made", status["ok"]);
        Assert.Equal("refused", status["lost"]);
        Assert.Equal("blocked", status["after"]);
        Assert.Equal("refused", status["clip"]);
        Assert.Equal("refused", status["wide"]);
        Assert.Contains(run.Outcomes, o => o.Recipe.Id == "wide" && o.Message.Contains("does not fit"));
        Assert.NotNull(run.Result.Font.GetGlyph(0xB7));
        Assert.Null(run.Result.Font.GetGlyph(0xE001));
    }

    [Fact]
    public void RecipesRoundTripThroughTheirText()
    {
        RecipeBook book = Book(Head + """
            {"id":"c1","target":"U+00F8","op":"compose","components":["o","art=#;dx=1;dy=2;mode=xor;t=translate:1,0"],"overflow":"clip","onExisting":"replace"},
            {"id":"c2","target":"U+0250","op":"transform","source":"a","transforms":["rotate:180","align:center,baseline,0"],"note":"turned"}]}
            """);
        string text = RecipeBook.Write(null, book.Recipes);
        RecipeBook again = Book(text);
        Assert.Equal(text, RecipeBook.Write(null, again.Recipes));
    }

    [Fact]
    public void CompletionClassifiesWithoutChangingAndAppliesOnlyWhatIsSelected()
    {
        Repertoire repertoire = Repertoire.Parse("chars: ACZaz 019!čČďŤ\nU+2500-2503\nU+2588\nU+2591\nU+2192\nU+00A0\nU+0001\nU+0416\n", "test");
        FontSet fonts = Fonts();
        TvfFont before = fonts.Document;
        var options = new CompletionOptions(References: ["ref"], Aliases: new Dictionary<int, int> { [0xA0] = ' ' });
        CompletionPlan plan = RepertoireCompletion.Plan(fonts, repertoire, options);
        Assert.Same(before, fonts.Document);
        CompletionSource Of(int s) => plan.Items.Single(i => i.Scalar == s).Source;
        Assert.Equal(CompletionSource.Present, Of('A'));
        Assert.Equal(CompletionSource.Reference, Of('0'));
        Assert.Equal(CompletionSource.Accent, Of('č'));
        Assert.Equal(CompletionSource.Generator, Of(0x2500));
        Assert.Equal(CompletionSource.Alias, Of(0xA0));
        Assert.Equal(CompletionSource.Unsupported, Of(0x0001));
        Assert.Equal(CompletionSource.Manual, Of(0x0416));
        Assert.Equal(CompletionSource.Manual, Of('Č'));
        Assert.DoesNotContain('Č', plan.DefaultSelection);

        (_, OperationResult all) = RepertoireCompletion.Apply(fonts, repertoire, options, null);
        CoverageResult coverage = CoverageResult.Analyze(all.Font, repertoire);
        Assert.Equal(CompletionSource.Manual, Of(0x0164));
        Assert.Equal(4, coverage.Count(CoverageState.Missing));
        Assert.Contains(all.Findings, f => f.Code == "visual-review");
        Assert.Contains(all.Findings, f => f.Code == "incomplete");
        foreach ((int scalar, int id) in before.Unicode) Assert.Equal(id, all.Font.Unicode[scalar]);

        (_, OperationResult some) = RepertoireCompletion.Apply(fonts, repertoire, options, ['0', 0x2588]);
        Assert.Equal(2, some.Added.Count);
        Assert.Equal("invalid-operation", Assert.Throws<GlyphOperationException>(() =>
            RepertoireCompletion.Apply(fonts, repertoire, options, ['A'])).Code);
    }

    [Fact]
    public void CompletionUsesRecipesFirstAndAccentsCanUseWhatEarlierStagesMade()
    {
        Repertoire repertoire = Repertoire.Parse("chars: ŘřǾǿø\n", "test");
        RecipeBook book = Book(Head + """
            {"id":"o-slash","target":"U+00F8","op":"compose","components":["o","art=......#/.....#./....#../...#.../..#..../.#...../#......;dy=2"]}]}
            """);
        CompletionPlan plan = RepertoireCompletion.Plan(Fonts(), repertoire, new CompletionOptions(Recipes: book));
        Assert.Equal(CompletionSource.Recipe, plan.Items.Single(i => i.Scalar == 0xF8).Source);
        Assert.Equal(CompletionSource.Accent, plan.Items.Single(i => i.Scalar == 0x1FF).Source);
        Assert.NotNull(plan.Items.Single(i => i.Scalar == 0x1FF).Glyph);
    }

    [Fact]
    public void SimilarityIsBoundedDeterministicAndNeverMaps()
    {
        TvfFont font = SyntheticConstruction.Base();
        TvfGlyph o = font.GetGlyph('o')!;
        TvfGlyph shifted = GlyphTransform.Parse("translate:1,0").Apply(o, font.Baseline).Glyph;
        (IReadOnlyList<GlyphMatch> matches, int radius) = GlyphSimilarity.Rank(shifted, font.Baseline, font, 2, 3);
        Assert.Equal(2, radius);
        Assert.Equal(font.Unicode['o'], matches[0].Id);
        Assert.Equal((1, 0), matches[0].Shift);
        Assert.Equal(0, matches[0].ShiftedHamming);
        Assert.False(matches[0].Equal);
        Assert.Equal(1.0, GlyphSimilarity.IoU(TvfGlyph.Blank(4, 4), TvfGlyph.Blank(4, 4)));
        Assert.Equal(0.0, GlyphSimilarity.IoU(TvfGlyph.Blank(4, 4), TvfGlyph.Create(4, 4, (x, y) => x == y)));
        (IReadOnlyList<GlyphMatch> again, _) = GlyphSimilarity.Rank(shifted, font.Baseline, font, 2, 3);
        Assert.Equal(matches, again);
        TvfFont huge = FontEdits.New(64, 64, 60, 4000, "Huge");
        (_, int bounded) = GlyphSimilarity.Rank(TvfGlyph.Blank(64, 64), 60, huge, 4, 1);
        Assert.True(bounded < 4);
    }

    [Fact]
    public void ProvenanceRecordsHowEachGlyphWasMade()
    {
        FontSet fonts = Fonts();
        RecipeRun run = RecipeRunner.Run(fonts, Book(Head + """
            {"id":"digit","target":"7","op":"copy","source":"7","font":"ref"},
            {"id":"ru","target":"U+2500","op":"generate"},
            {"id":"turn","target":"a","op":"transform","source":"a","transforms":["flip-h"],"onExisting":"replace"}]}
            """));
        FontProvenance start = FontProvenance.Opened(fonts.Document, "construction-base.tvf", "open");
        FontProvenance after = ConstructionProvenance.Follow(start, run.Result, "doc", "recipes");
        TvfFont font = run.Result.Font;
        Assert.Equal(GlyphOrigin.Imported, after.Glyphs[font.Unicode['7']].Origin);
        Assert.Equal("ref", after.Glyphs[font.Unicode['7']].Input);
        Assert.Equal(GlyphOrigin.Generated, after.Glyphs[font.Unicode[0x2500]].Origin);
        Assert.Equal(GlyphOrigin.Modified, after.Glyphs[font.Unicode['a']].Origin);
        Assert.Equal("turn", after.Glyphs[font.Unicode['a']].Construction!.Recipe);
        Assert.Equal(GlyphOrigin.Original, after.Glyphs[font.Unicode['e']].Origin);
        Assert.Equal(MappingOrigin.Constructed, after.Unicode['7'].Origin);
        Assert.Equal(MappingOrigin.Original, after.Unicode['a'].Origin);
    }
}
