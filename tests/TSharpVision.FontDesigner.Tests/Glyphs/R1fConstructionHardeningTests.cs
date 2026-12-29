using System.Text;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.FontDesigner.Glyphs;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Tests.Glyphs;

/// <summary>TV20-R1f.2: recipe text round trips, and probes of construction and document behaviour.</summary>
public sealed class R1fConstructionHardeningTests
{
    private static FontSet Fonts() => new(SyntheticConstruction.Base(),
        new Dictionary<string, TvfFont> { ["ref"] = SyntheticConstruction.Reference() });

    private static RecipeBook Book(string json) => RecipeBook.Parse(Encoding.UTF8.GetBytes(json), "test.json");

    /// <summary>Everything a recipe holds, as text: two recipes that describe the same are the same recipe.</summary>
    private static string Describe(GlyphRecipe r)
    {
        static string Rows(IEnumerable<string>? rows) => rows == null ? "-" : string.Join("/", rows);
        string accent = r.Accent is { } a
            ? $"{a.Room},{a.Gap},{a.AllowTouch},{a.BesideLetters},{a.MarkFont},{a.Templates},"
                + (a.Art == null ? "-" : string.Join(";", a.Art.OrderBy(p => p.Key).Select(p => $"{p.Key}={Rows(p.Value)}")))
            : "-";
        string graphic = r.Graphic is { } g
            ? $"{g.Existing},{g.Geometry},{g.GeometryFrom == null},"
                + (g.ShadeTiles == null ? "-" : string.Join(";", g.ShadeTiles.Select(p => $"{p.Key}={p.Value}")))
                + $",{g.ShadePhase},{g.AllowSeam},{g.Symbols}"
            : "-";
        return string.Join(" | ", r.Id, r.Target, r.Op, r.Alternative, r.OnExisting, r.Overflow, r.Expect?.ToString() ?? "-", r.Note,
            r.Source is { } s ? $"{s.Id}/{s.Scalar}/{s.Font}" : "-", string.Join(",", r.Transforms.Select(t => t.Text)),
            string.Join(",", r.Components.Select(RecipeBook.ComponentText)), Rows(r.Art),
            r.Marks == null ? "-" : string.Join(",", r.Marks.Select(m => $"{m.Mark}:{m.Placement}")), accent, graphic);
    }

    private const string EveryKind = """
        {"format":"tsharpvision-glyph-recipes","version":1,"expect":{"cell":"8x10","baseline":8},"recipes":[
        {"id":"c0","target":"U+E001","op":"copy","source":"#3","font":"ref","expect":{"cell":"8x10","baseline":8},"onExisting":"replace","overflow":"clip","note":"n"},
        {"id":"t1","target":"U+0250","op":"transform","source":"a","transforms":["rotate:180","align:center,baseline,0"]},
        {"id":"k1","target":"U+00F8","op":"compose","components":["o","art=#;dx=1;dy=2;mode=xor;t=translate:1,0"]},
        {"id":"a1","target":"U+010D","op":"accent","source":"c","marks":["caron:above"],"room":"elide","gap":2,"allowTouch":true,
         "besideLetters":"dt","markFont":"ref","markArt":{"caron":["#.#",".#."],"acute":[".#","#."]},"templates":false},
        {"id":"a2","target":"U+00E1","op":"accent"},
        {"id":"a3","target":"U+0161","op":"accent","room":"reject","gap":0},
        {"id":"g1","target":"U+2500","op":"generate","row":3,"column":2,"rows":2,"columns":1,"gap":1,"heavy":3},
        {"id":"g2","target":"U+2591","op":"generate","tile":"#./..","phase":["1","0"],"allowSeam":true},
        {"id":"g3","target":"U+2192","op":"generate","margin":1,"stroke":2,"head":3,"axis":4},
        {"id":"g4","target":"U+2502","op":"generate"},
        {"id":"b1","target":"U+E000","op":"bitmap","art":["#.",".#"],"mode":"alternative"},
        {"id":"al","target":"U+00A0","op":"alias","source":"U+0020","onExisting":"fail"}]}
        """;

    [Fact]
    public void Written_recipes_read_back_with_every_option_of_every_operation()
    {
        RecipeBook book = Book(EveryKind);
        string text = RecipeBook.Write(book.Expect, book.Recipes);
        RecipeBook again = Book(text);
        Assert.Equal(book.Expect, again.Expect);
        Assert.Equal(book.Recipes.Select(Describe), again.Recipes.Select(Describe));
        Assert.Equal(text, RecipeBook.Write(again.Expect, again.Recipes));

        // The options really are not the defaults, so the comparison above would see them lost.
        string a1 = Describe(book.Recipes.Single(r => r.Id == "a1"));
        Assert.Contains("Elide,2,True,dt,ref,False,", a1);
        Assert.Contains("Caron=#.#/.#.", a1);
        Assert.Contains("Settings { Row = 3, Column = 2, Rows = 2, Columns = 1, Gap = 1, Heavy = 3 }", Describe(book.Recipes.Single(r => r.Id == "g1")));
        Assert.Contains("(1, 0),True", Describe(book.Recipes.Single(r => r.Id == "g2")));
        Assert.Contains("Margin = 1, Stroke = 2, Head = 3, Axis = 4", Describe(book.Recipes.Single(r => r.Id == "g3")));
    }

    [Fact]
    public void Writing_a_recipe_with_options_a_file_cannot_hold_is_refused_not_silently_lossy()
    {
        GlyphRecipe box = Book(EveryKind).Recipes.Single(r => r.Id == "g4");
        GlyphRecipe fromFont = box with { Graphic = box.Graphic! with { GeometryFrom = SyntheticConstruction.Base() } };
        Assert.Equal("invalid-recipe", Assert.Throws<GlyphOperationException>(() => RecipeBook.Write(null, [fromFont])).Code);
        GlyphRecipe twoTiles = box with { Graphic = box.Graphic! with { ShadeTiles = new Dictionary<int, string> { [0x2591] = "#.", [0x2592] = "#." } } };
        Assert.Equal("invalid-recipe", Assert.Throws<GlyphOperationException>(() => RecipeBook.Write(null, [twoTiles])).Code);
        GlyphRecipe misplaced = Book(EveryKind).Recipes.Single(r => r.Id == "t1") with { Accent = new AccentOptions() };
        Assert.Equal("invalid-recipe", Assert.Throws<GlyphOperationException>(() => RecipeBook.Write(null, [misplaced])).Code);

        // Values outside the reader's ranges are refused too (the reader is the one authority on the bounds).
        GlyphRecipe accent = Book(EveryKind).Recipes.Single(r => r.Id == "a1");
        GlyphRecipe longBeside = accent with { Accent = accent.Accent! with { BesideLetters = new string('d', 40) } };
        Assert.Equal("invalid-recipe", Assert.Throws<GlyphOperationException>(() => RecipeBook.Write(null, [longBeside])).Code);
        GlyphRecipe line = Book(EveryKind).Recipes.Single(r => r.Id == "g1");
        GlyphRecipe heavy = line with { Graphic = line.Graphic! with { Geometry = line.Graphic.Geometry! with { Heavy = 9 } } };
        Assert.Equal("invalid-recipe", Assert.Throws<GlyphOperationException>(() => RecipeBook.Write(null, [heavy])).Code);
    }

    // Probes: each pins behaviour that was checked and found correct in R1f.2.

    [Fact]
    public void Probe_recipes_run_after_what_they_read_whatever_the_file_order()
    {
        RecipeBook book = Book("""
            {"format":"tsharpvision-glyph-recipes","version":1,"recipes":[
            {"id":"late","target":"U+00A0","op":"alias","source":"U+E010"},
            {"id":"mid","target":"U+E010","op":"transform","source":"U+E011","transforms":["flip-h"]},
            {"id":"first","target":"U+E011","op":"copy","source":"o"},
            {"id":"alt","target":"U+E011","op":"copy","source":"c","mode":"alternative"}]}
            """);
        Assert.Equal(["first", "mid", "late", "alt"], RecipeRunner.Order(book.Recipes).Select(r => r.Id));
        RecipeRun run = RecipeRunner.Run(Fonts(), book);
        Assert.False(run.Failed);
        TvfFont font = run.Result.Font;
        Assert.Equal(font.Unicode[0xE010], font.Unicode[0xA0]);
    }

    [Fact]
    public void Probe_a_refused_run_changes_nothing_and_keep_going_reports_the_blocked()
    {
        FontSet fonts = Fonts();
        TvfFont start = fonts.Document;
        RecipeBook book = Book("""
            {"format":"tsharpvision-glyph-recipes","version":1,"recipes":[
            {"id":"ok","target":"U+E020","op":"copy","source":"o"},
            {"id":"bad","target":"U+E021","op":"transform","source":"o","transforms":["translate:0,9"]},
            {"id":"after","target":"U+E022","op":"copy","source":"U+E021"}]}
            """);
        Assert.Equal("clipping", Assert.Throws<GlyphOperationException>(() => RecipeRunner.Run(fonts, book)).Code);
        Assert.Same(start, fonts.Document);
        RecipeRun run = RecipeRunner.Run(fonts, book, keepGoing: true);
        Assert.Same(start, fonts.Document);
        Assert.Equal(["made", "refused", "blocked"], run.Outcomes.Select(o => o.Status));
        Assert.True(run.Result.Font.Unicode.ContainsKey(0xE020));
        Assert.False(run.Result.Font.Unicode.ContainsKey(0xE021));
        Assert.Same(start, run.Result.Before);
    }

    [Fact]
    public void Probe_replacing_a_shared_glyph_gives_the_character_its_own_and_records_provenance()
    {
        TvfFont font = SyntheticConstruction.Base();
        int o = font.Unicode['o'];
        font = FontEdits.MapScalar(font, 0xE030, o); // U+E030 shares the glyph of 'o'
        RecipeBook book = Book("""
            {"format":"tsharpvision-glyph-recipes","version":1,"recipes":[
            {"id":"r","target":"U+E030","op":"copy","source":"c","onExisting":"replace"}]}
            """);
        RecipeRun run = RecipeRunner.Run(new FontSet(font), book);
        TvfFont after = run.Result.Font;
        Assert.Equal(font.Glyphs[o], after.Glyphs[o]);
        Assert.Equal(o, after.Unicode['o']);
        Assert.NotEqual(o, after.Unicode[0xE030]);
        Assert.Contains(run.Result.Findings, f => f.Code == "unshared");
        Assert.Equal("r", run.Result.Constructions[after.Unicode[0xE030]].Recipe);
    }

    [Fact]
    public void Probe_overflow_reject_changes_nothing_and_clip_reports_what_was_lost()
    {
        TvfFont font = SyntheticConstruction.Base();
        int t = font.Unicode['T'];
        IReadOnlyList<GlyphTransform> steps = GlyphTransform.ParseAll(["translate:0,-2"]);
        Assert.Equal("clipping", Assert.Throws<GlyphOperationException>(() => GlyphTransforms.Apply(font, [t], steps, OverflowPolicy.Reject)).Code);
        OperationResult clipped = GlyphTransforms.Apply(font, [t], steps, OverflowPolicy.Clip);
        Assert.True(clipped.Clipped > 0);
        Assert.Contains(clipped.Findings, f => f.Code == "clipped");
        Assert.Equal(font.Glyphs[t], clipped.Before.Glyphs[t]);
    }

    [Fact]
    public void Probe_undo_redo_and_dirty_state_follow_the_saved_font()
    {
        string folder = Directory.CreateTempSubdirectory("tsv-r1f-session-").FullName;
        try
        {
            TvfFont font = SyntheticConstruction.Base();
            var session = new FontSession(font, unsaved: true);
            Assert.True(session.IsDirty);
            session.SaveAs(Path.Combine(folder, "a.tvf"));
            Assert.False(session.IsDirty);
            int o = font.Unicode['o'];
            session.BeginStroke();
            session.Apply(FontEdits.SetGlyph(session.Current, o, font.Glyphs[font.Unicode['c']]));
            session.Apply(FontEdits.SetGlyph(session.Current, o, font.Glyphs[font.Unicode['e']]));
            session.EndStroke();
            Assert.True(session.IsDirty);
            Assert.True(session.Undo()); // the stroke is one step
            Assert.False(session.IsDirty);
            Assert.False(session.CanUndo);
            Assert.True(session.Redo());
            Assert.True(session.IsDirty);
            Assert.True(session.Undo());
            session.Apply(FontEdits.SetGlyph(session.Current, o, font.Glyphs[font.Unicode['a']]));
            Assert.False(session.CanRedo); // a new edit ends the redo history
            session.Apply(session.Current); // no change: no step
            Assert.True(session.Undo());
            Assert.False(session.CanUndo);
            Assert.False(session.IsDirty);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }
}
