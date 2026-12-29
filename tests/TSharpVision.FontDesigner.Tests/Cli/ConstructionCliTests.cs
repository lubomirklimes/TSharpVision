using System.Text.Json;
using TSharpVision.FontDesigner.Cli;
using TSharpVision.FontDesigner.Tests.Glyphs;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Tests.Cli;

/// <summary>
/// The glyph construction commands and batch steps: their policies, exit codes, reports and provenance, the synthetic
/// construction sample and its failure demonstrations.
/// </summary>
public sealed class ConstructionCliTests
{
    private static string SampleFolder => Path.Combine(CliHarness.ToolFolder, "Samples", "Construction");

    /// <summary>The construction sample, with its failures folder, copied into a workspace.</summary>
    private static string CopySample(Workspace work, string folder = "construction")
    {
        string target = work.At(folder);
        foreach (string file in Directory.EnumerateFiles(SampleFolder, "*", SearchOption.AllDirectories))
        {
            string to = Path.Combine(target, Path.GetRelativePath(SampleFolder, file));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(file, to);
        }
        return target;
    }

    private static CliRun Run(string folder, params string[] args) => CliHarness.Run(folder, args);

    private static string[] Files(string folder) =>
        Directory.Exists(folder) ? [.. Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(folder, f)).Order()] : [];

    // ── Help and usage ───────────────────────────────────────────────────────

    [Theory]
    [InlineData("transform")]
    [InlineData("compose")]
    [InlineData("generate")]
    [InlineData("recipes")]
    [InlineData("complete")]
    [InlineData("similar")]
    public void Every_construction_command_has_a_help_page_and_is_in_the_usage(string command)
    {
        using var work = new Workspace();
        CliRun run = Run(work.Root, "--help", command);
        Assert.Equal(0, run.Exit);
        Assert.StartsWith($"--{command} <font.tvf>", run.Out);
        Assert.Contains($"--{command} <font.tvf>", HelpText.General);
    }

    [Fact]
    public void The_transform_help_lists_every_step()
    {
        string help = HelpText.For("transform")!;
        Assert.All(FontDesigner.Glyphs.GlyphTransform.Catalog, c => Assert.Contains(c.Syntax, help));
    }

    [Theory]
    [InlineData("--transform", "font.tvf", "out.tvf", "--glyphs", "all")]                   // no step
    [InlineData("--transform", "font.tvf", "out.tvf", "--op", "spin:3", "--glyphs", "all")] // no such step
    [InlineData("--transform", "font.tvf", "out.tvf", "--op", "flip-h")]                     // no selection
    [InlineData("--compose", "font.tvf", "out.tvf", "--component", "o")]                     // no target
    [InlineData("--generate", "font.tvf", "out.tvf", "--kind", "stars")]
    [InlineData("--generate", "font.tvf", "out.tvf", "--kind", "accents")]                   // accents need --chars
    [InlineData("--generate", "font.tvf", "out.tvf", "--kind", "box", "--chars", "A")]       // not a box character
    [InlineData("--complete", "font.tvf", "rep.txt", "--plan", "--alias", "U+00A0")]
    [InlineData("--similar", "font.tvf", "o", "--shift", "9")]
    public void A_malformed_construction_command_is_a_usage_error_before_anything_is_read(params string[] args)
    {
        using var work = new Workspace();
        CliRun run = Run(work.Root, args);
        Assert.Equal(ExitCode.Usage, run.Exit);
        Assert.Empty(Files(work.Root));
    }

    // ── Transform ────────────────────────────────────────────────────────────

    [Fact]
    public void A_transform_that_would_clip_writes_nothing_unless_clipping_is_allowed()
    {
        using var work = new Workspace();
        string folder = CopySample(work);
        CliRun refused = Run(folder, "--transform", "construction-base.tvf", "t.tvf", "--glyphs", "chars:T", "--op", "translate:0,-3", "--json");
        Assert.Equal(ExitCode.CheckFailed, refused.Exit);
        Assert.Equal("clipping", refused.Json().GetProperty("errors")[0].Text("code"));
        Assert.False(File.Exists(Path.Combine(folder, "t.tvf")));

        CliRun clipped = Run(folder, "--transform", "construction-base.tvf", "t.tvf", "--glyphs", "chars:T", "--op", "translate:0,-3",
            "--overflow", "clip", "--json");
        Assert.Equal(0, clipped.Exit);
        JsonElement changed = clipped.Json().GetProperty("result").GetProperty("changed")[0];
        Assert.Equal(6, changed.Int("clipped"));
        Assert.Contains(clipped.Json().GetProperty("warnings").EnumerateArray(), w => w.Text("code") == "clipped");
        TvfFont before = TvfFont.Load(Path.Combine(folder, "construction-base.tvf")), after = TvfFont.Load(Path.Combine(folder, "t.tvf"));
        Assert.Equal(before.Unicode, after.Unicode);
        Assert.Equal(before.Glyphs.Count, after.Glyphs.Count);
    }

    [Fact]
    public void A_dry_run_reports_the_changes_and_writes_nothing()
    {
        using var work = new Workspace();
        string folder = CopySample(work);
        string[] before = Files(folder);
        CliRun run = Run(folder, "--transform", "construction-base.tvf", "--dry-run", "--glyphs", "chars:-", "--op", "thicken-v:1", "--json");
        Assert.Equal(0, run.Exit);
        JsonElement result = run.Json().GetProperty("result");
        Assert.True(result.GetProperty("dryRun").GetBoolean());
        Assert.Equal(1, result.GetProperty("changed").GetArrayLength());
        Assert.Equal(before, Files(folder));
    }

    [Fact]
    public void Cell_padding_changes_the_cell_without_moving_ink_and_an_impossible_cell_is_refused()
    {
        using var work = new Workspace();
        string folder = CopySample(work);
        Assert.Equal(0, Run(folder, "--transform", "construction-base.tvf", "padded.tvf", "--cell-pad", "1,2,1,0").Exit);
        TvfFont before = TvfFont.Load(Path.Combine(folder, "construction-base.tvf")), after = TvfFont.Load(Path.Combine(folder, "padded.tvf"));
        Assert.Equal((10, 12, 10), (after.Width, after.Height, after.Baseline));
        Assert.All(before.Glyphs, g => Assert.Equal(FontDesigner.Glyphs.Bitmaps.Count(g.Value), FontDesigner.Glyphs.Bitmaps.Count(after.Glyphs[g.Key])));

        CliRun impossible = Run(folder, "--transform", "construction-base.tvf", "huge.tvf", "--cell-pad", "0,60,0,0", "--json");
        Assert.Equal(ExitCode.CheckFailed, impossible.Exit);
        Assert.False(File.Exists(Path.Combine(folder, "huge.tvf")));
    }

    // ── Compose ──────────────────────────────────────────────────────────────

    [Fact]
    public void Compose_maps_a_new_character_refuses_a_mapped_one_and_can_add_an_alternative()
    {
        using var work = new Workspace();
        string folder = CopySample(work);
        CliRun made = Run(folder, "--compose", "construction-base.tvf", "o-slash.tvf", "--target", "U+00F8",
            "--component", "o", "--component", "art=..#/.#./#..;dx=2;dy=4", "--provenance", "o-slash.json", "--json");
        Assert.Equal(0, made.Exit);
        TvfFont font = TvfFont.Load(Path.Combine(folder, "o-slash.tvf"));
        Assert.True(font.Unicode.ContainsKey(0xF8));
        using (JsonDocument provenance = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(folder, "o-slash.json"))))
        {
            JsonElement glyph = provenance.RootElement.GetProperty("glyphs").EnumerateArray().Single(g => g.Int("id") == font.Unicode[0xF8]);
            Assert.Equal("constructed", glyph.Text("origin"));
            JsonElement construction = glyph.GetProperty("construction");
            Assert.Equal(("composed", "compose"), (construction.Text("kind"), construction.Text("algorithm")));
            Assert.Equal("U+006F", construction.GetProperty("sources")[0].Text("scalar"));
        }

        CliRun conflict = Run(folder, "--compose", "construction-base.tvf", "a.tvf", "--target", "A", "--component", "o", "--json");
        Assert.Equal(ExitCode.CheckFailed, conflict.Exit);
        Assert.Equal("mapping-conflict", conflict.Json().GetProperty("errors")[0].Text("code"));

        CliRun alternative = Run(folder, "--compose", "construction-base.tvf", "alt.tvf", "--target", "A", "--component", "o", "--alternative");
        Assert.Equal(0, alternative.Exit);
        TvfFont alt = TvfFont.Load(Path.Combine(folder, "alt.tvf"));
        TvfFont original = TvfFont.Load(Path.Combine(folder, "construction-base.tvf"));
        Assert.Equal(original.Unicode, alt.Unicode);
        Assert.Equal(original.Glyphs.Count + 1, alt.Glyphs.Count);
    }

    [Fact]
    public void A_component_from_a_missing_source_or_reference_fails()
    {
        using var work = new Workspace();
        string folder = CopySample(work);
        CliRun missing = Run(folder, "--compose", "construction-base.tvf", "x.tvf", "--target", "U+00E6", "--component", "x", "--json");
        Assert.Equal(ExitCode.Failed, missing.Exit);
        Assert.Equal("missing-source", missing.Json().GetProperty("errors")[0].Text("code"));

        CliRun fromReference = Run(folder, "--compose", "construction-base.tvf", "one.tvf", "--target", "1",
            "--component", "1;font=ref", "--reference", "ref=construction-reference.tvf", "--json");
        Assert.Equal(0, fromReference.Exit);
        Assert.Contains(fromReference.Json().GetProperty("inputs").EnumerateArray(), i => i.Text("role") == "reference");
    }

    // ── Generate ─────────────────────────────────────────────────────────────

    [Fact]
    public void Generating_keeps_existing_characters_and_reports_what_the_cell_cannot_draw()
    {
        using var work = new Workspace();
        string folder = CopySample(work);
        CliRun box = Run(folder, "--generate", "construction-base.tvf", "box.tvf", "--kind", "box", "--json");
        Assert.Equal(0, box.Exit);
        TvfFont font = TvfFont.Load(Path.Combine(folder, "box.tvf"));
        Assert.True(font.Unicode.ContainsKey(0x253C) && font.Unicode.ContainsKey(0x256C));
        Assert.Equal(0, box.Json().GetProperty("result").GetProperty("changed").GetArrayLength());

        // Run again on its own output: everything exists, so nothing changes unless replace is asked.
        CliRun again = Run(folder, "--generate", "box.tvf", "box2.tvf", "--kind", "box", "--json");
        Assert.Equal(0, again.Exit);
        Assert.Equal(0, again.Json().GetProperty("result").GetProperty("added").GetArrayLength());
        Assert.Equal(CliHarness.Sha256(Path.Combine(folder, "box.tvf")), CliHarness.Sha256(Path.Combine(folder, "box2.tvf")));
    }

    [Fact]
    public void Accented_letters_that_do_not_fit_stop_the_command_with_alternatives()
    {
        using var work = new Workspace();
        string folder = CopySample(work);
        CliRun refused = Run(folder, "--generate", "construction-base.tvf", "acc.tvf", "--kind", "accents", "--chars", "chars:ŽČá", "--json");
        Assert.Equal(ExitCode.CheckFailed, refused.Exit);
        Assert.False(File.Exists(Path.Combine(folder, "acc.tvf")));
        JsonElement proposals = refused.Json().GetProperty("result").GetProperty("proposals");
        Assert.Equal("refused", proposals.EnumerateArray().Single(p => p.Text("scalar") == "U+017D").Text("status"));
        Assert.Contains("room elide", proposals.EnumerateArray().Single(p => p.Text("scalar") == "U+010C").Text("note"));

        CliRun skipped = Run(folder, "--generate", "construction-base.tvf", "acc.tvf", "--kind", "accents", "--chars", "chars:ŽČá",
            "--skip-refused", "--json");
        Assert.Equal(0, skipped.Exit);
        TvfFont font = TvfFont.Load(Path.Combine(folder, "acc.tvf"));
        Assert.True(font.Unicode.ContainsKey(0xE1));
        Assert.False(font.Unicode.ContainsKey(0x17D));
    }

    [Fact]
    public void A_shade_tile_that_does_not_divide_the_cell_is_refused_unless_seams_are_allowed()
    {
        using var work = new Workspace();
        string folder = CopySample(work);
        CliRun refused = Run(folder, "--generate", "construction-base.tvf", "s.tvf", "--kind", "shades", "--chars", "U+2592",
            "--tile", "#../.#./..#", "--json");
        Assert.Equal(ExitCode.CheckFailed, refused.Exit);
        Assert.Equal("incompatible-geometry", refused.Json().GetProperty("errors")[0].Text("code"));
        Assert.Equal(0, Run(folder, "--generate", "construction-base.tvf", "s.tvf", "--kind", "shades", "--chars", "U+2592",
            "--tile", "#../.#./..#", "--allow-seam").Exit);
    }

    // ── Recipes ──────────────────────────────────────────────────────────────

    [Fact]
    public void The_sample_recipes_run_in_dependency_order_and_a_cycle_is_refused()
    {
        using var work = new Workspace();
        string folder = CopySample(work);
        CliRun run = Run(folder, "--recipes", "construction-base.tvf", "construction.recipes.json", "r.tvf",
            "--reference", "ref=construction-reference.tvf", "--json");
        Assert.Equal(0, run.Exit);
        JsonElement report = run.Json();
        string[] order = [.. report.GetProperty("result").GetProperty("recipes").EnumerateArray().Select(r => r.Text("id"))];
        Assert.True(Array.IndexOf(order, "o-slash") < Array.IndexOf(order, "o-slash-acute"));
        Assert.All(report.GetProperty("result").GetProperty("recipes").EnumerateArray(), r => Assert.Equal("made", r.Text("status")));
        Assert.Contains(report.GetProperty("inputs").EnumerateArray(), i => i.Text("role") == "recipes");

        CliRun cycle = Run(folder, "--recipes", "construction-base.tvf", Path.Combine("failures", "cyclic.recipes.json"), "c.tvf", "--json");
        Assert.Equal(ExitCode.Failed, cycle.Exit);
        Assert.Equal("cyclic-recipe", cycle.Json().GetProperty("errors")[0].Text("code"));
        Assert.False(File.Exists(Path.Combine(folder, "c.tvf")));
    }

    // ── Completion and comparison ────────────────────────────────────────────

    [Fact]
    public void A_completion_plan_changes_nothing_and_applying_it_preserves_existing_glyphs()
    {
        using var work = new Workspace();
        string folder = CopySample(work);
        string[] before = Files(folder);
        CliRun plan = Run(folder, "--complete", "construction-base.tvf", "construction-required.txt", "--plan",
            "--reference", "ref=construction-reference.tvf", "--json");
        Assert.Equal(0, plan.Exit);
        Assert.Equal(before, Files(folder));
        JsonElement summary = plan.Json().GetProperty("result").GetProperty("plan");
        Assert.Equal(137, summary.Int("required"));
        Assert.Equal(34, summary.Int("present"));
        Assert.Equal(11, summary.Int("reference")); // the digits and the !, without the recipes

        CliRun applied = Run(folder, "--complete", "construction-base.tvf", "construction-required.txt", "done.tvf",
            "--reference", "ref=construction-reference.tvf", "--recipes", "construction.recipes.json", "--alias", "U+00A0=U+0020", "--json");
        Assert.Equal(0, applied.Exit);
        TvfFont original = TvfFont.Load(Path.Combine(folder, "construction-base.tvf"));
        TvfFont done = TvfFont.Load(Path.Combine(folder, "done.tvf"));
        Assert.All(original.Unicode, e => Assert.Equal(original.Glyphs[e.Value], done.Glyphs[done.Unicode[e.Key]]));
        Assert.All(original.Glyphs, g => Assert.Equal(g.Value, done.Glyphs[g.Key]));

        CliRun require = Run(folder, "--complete", "construction-base.tvf", "construction-required.txt", "partial.tvf", "--no-accents",
            "--require-complete", "--json");
        Assert.Equal(ExitCode.CheckFailed, require.Exit);
        Assert.False(File.Exists(Path.Combine(folder, "partial.tvf")));
    }

    [Fact]
    public void Similarity_only_suggests_and_is_deterministic()
    {
        using var work = new Workspace();
        string folder = CopySample(work);
        CliRun first = Run(folder, "--similar", "construction-base.tvf", "o", "--top", "3", "--json");
        CliRun second = Run(folder, "--similar", "construction-base.tvf", "o", "--top", "3", "--json");
        Assert.Equal(0, first.Exit);
        Assert.Equal(first.Out, second.Out);
        JsonElement result = first.Json().GetProperty("result");
        Assert.Equal(3, result.GetProperty("matches").GetArrayLength());
        Assert.Contains("no mapping", result.Text("note"));
        Assert.Empty(first.Json().GetProperty("outputs").EnumerateArray());
    }

    // ── Batch ────────────────────────────────────────────────────────────────

    [Fact]
    public void The_construction_sample_reaches_its_whole_repertoire()
    {
        using var work = new Workspace();
        string folder = CopySample(work);
        CliRun run = Run(folder, "--batch", "construction.batch.json", "--json");
        Assert.Equal(0, run.Exit);
        JsonElement report = run.Json();
        Assert.Equal(["out/constructed.tvf", "out/constructed.provenance.json", "out/constructed.ttf", "out/constructed.png",
                "out/constructed.png.json", "out/constructed-specimen.png", "out/constructed-specimen-x4.png"],
            report.GetProperty("outputs").EnumerateArray().Select(o => o.Text("path")));
        Assert.Equal(0, Run(folder, "--validate", Path.Combine("out", "constructed.tvf"), "--require", "construction-required.txt").Exit);
        string[] roles = [.. report.GetProperty("inputs").EnumerateArray().Select(i => i.Text("role")).Distinct()];
        Assert.Contains("recipes", roles);
        Assert.Contains("repertoire", roles);

        using JsonDocument provenance = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(folder, "out", "constructed.provenance.json")));
        string[] origins = [.. provenance.RootElement.GetProperty("glyphs").EnumerateArray().Select(g => g.Text("origin")).Distinct().Order()];
        Assert.Equal(["constructed", "generated", "imported", "modified", "original"], origins);
    }

    [Theory]
    [InlineData("missing-source", ExitCode.Failed, "missing-source")]
    [InlineData("mapping-conflict", ExitCode.CheckFailed, "mapping-conflict")]
    [InlineData("incompatible-geometry", ExitCode.CheckFailed, "incompatible-geometry")]
    [InlineData("seamed-tile", ExitCode.CheckFailed, "incompatible-geometry")]
    [InlineData("clipping", ExitCode.CheckFailed, "clipping")]
    [InlineData("cyclic-recipe", ExitCode.Failed, "cyclic-recipe")]
    [InlineData("impossible-dimensions", ExitCode.CheckFailed, "incompatible-geometry")]
    public void Each_failure_demonstration_stops_with_its_code_and_writes_nothing(string name, int exit, string code)
    {
        using var work = new Workspace();
        string folder = Path.Combine(CopySample(work), "failures");
        CliRun run = Run(folder, "--batch", $"{name}.batch.json", "--json");
        Assert.Equal(exit, run.Exit);
        Assert.Equal(code, run.Json().GetProperty("errors")[0].Text("code"));
        Assert.False(Directory.Exists(Path.Combine(folder, "out")));
    }

    [Theory]
    [InlineData("""{ "op": "transform", "font": "font", "glyphs": "all", "steps": ["spin"] }""")]
    [InlineData("""{ "op": "transform", "font": "font", "steps": ["flip-h"] }""")]
    [InlineData("""{ "op": "generate", "font": "font", "kind": "box", "colour": "red" }""")]
    [InlineData("""{ "op": "generate", "font": "font", "kind": "accents" }""")]
    [InlineData("""{ "op": "compose", "font": "font", "target": "#3", "components": ["o"] }""")]
    [InlineData("""{ "op": "compose", "font": "font", "target": "x", "components": ["o;font=font"], "references": ["font"] }""")]
    [InlineData("""{ "op": "recipes", "font": "nobody", "recipes": "r.json" }""")]
    [InlineData("""{ "op": "similar", "font": "font", "glyph": "o", "shift": 7 }""")]
    public void A_malformed_construction_step_is_refused_before_any_step_runs(string step)
    {
        using var work = new Workspace();
        string folder = CopySample(work);
        File.WriteAllText(Path.Combine(folder, "bad.batch.json"), $$"""
            { "format": "tsharpvision-font-batch", "version": 1, "steps": [
              { "op": "open", "name": "font", "input": "construction-base.tvf" },
              {{step}},
              { "op": "save", "font": "font", "output": "out/x.tvf" } ] }
            """);
        CliRun run = Run(folder, "--batch", "bad.batch.json", "--json");
        Assert.Equal(ExitCode.Usage, run.Exit);
        Assert.Equal("invalid-manifest", run.Json().GetProperty("errors")[0].Text("code"));
        Assert.False(Directory.Exists(Path.Combine(folder, "out")));
    }
}
