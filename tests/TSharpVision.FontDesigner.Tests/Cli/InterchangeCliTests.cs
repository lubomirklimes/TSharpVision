using System.Text;
using System.Text.Json;
using TSharpVision.FontDesigner.Cli;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.FontDesigner.Mapping;
using TSharpVision.FontDesigner.Tests.Formats;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Tests.Cli;

/// <summary>--export, the interchange imports, their batch steps, and the output safety they rely on.</summary>
public sealed class InterchangeCliTests
{
    private static TvfFont Font()
    {
        TvfFont font = TrueTypeTests.ShapesFont(8, 8, 7);
        font = FontEdits.SetMetadata(font, new TvfMetadata("Interchange Test", "Synthetic.", "made by a test", "Public test data"));
        return FontEdits.MapCode(FontEdits.AddMap(font, "raw"), "raw", 0x41, 0);
    }

    private static string FontFile(Workspace work, string name = "font.tvf") => CliHarness.Save(work, name, Font());

    private static string Text(Workspace work, string name, string text) => work.File(name, Encoding.UTF8.GetBytes(text));

    // ── export ───────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("ttf", "font.ttf")]
    [InlineData("raw", "font.bin")]
    [InlineData("atlas", "font.png")]
    [InlineData("specimen", "font.png")]
    [InlineData("psf2", "font.psf")]
    [InlineData("bdf", "font.bdf")]
    public void Every_format_exports_with_a_conversion_report_and_a_clean_stdout(string format, string output)
    {
        using var work = new Workspace();
        FontFile(work);
        string before = CliHarness.Sha256(work.At("font.tvf"));
        CliRun run = CliHarness.Run(work.Root, "--export", "font.tvf", format, output, "--json");
        Assert.True(run.Exit == 0, run.Err);
        JsonElement report = run.Json(); // stdout is the report and nothing else
        Assert.Equal(("export", "ok"), (report.Text("operation"), report.Text("status")));
        JsonElement conversion = report.GetProperty("result").GetProperty("conversion");
        Assert.Equal("export", conversion.Text("direction"));
        Assert.Equal(format, conversion.Text("format"));
        Assert.NotEmpty(conversion.GetProperty("items").EnumerateArray());
        Assert.Equal(output, report.GetProperty("outputs")[0].Text("path"));
        Assert.True(File.Exists(work.At(output)));
        Assert.Equal(before, CliHarness.Sha256(work.At("font.tvf"))); // the font is not changed
        // The legacy map does not survive these formats: it is a warning on stderr, not silence.
        if (format != "specimen") Assert.Contains("warning:", run.Err);
    }

    [Fact]
    public void Exports_are_deterministic()
    {
        using var work = new Workspace();
        FontFile(work);
        foreach (string format in new[] { "ttf", "raw", "atlas", "psf2", "bdf" })
        {
            Assert.Equal(0, CliHarness.Run(work.Root, "--export", "font.tvf", format, $"a.{format}").Exit);
            Assert.Equal(0, CliHarness.Run(work.Root, "--export", "font.tvf", format, $"b.{format}").Exit);
            Assert.Equal(CliHarness.Sha256(work.At($"a.{format}")), CliHarness.Sha256(work.At($"b.{format}")));
        }
    }

    [Fact]
    public void Malformed_exports_are_usage_errors()
    {
        using var work = new Workspace();
        FontFile(work);
        CliRun unknown = CliHarness.Run(work.Root, "--export", "font.tvf", "otf", "font.otf");
        Assert.Equal(2, unknown.Exit);
        Assert.Contains("not an export format", unknown.Err);
        CliRun misplaced = CliHarness.Run(work.Root, "--export", "font.tvf", "ttf", "font.ttf", "--columns", "8");
        Assert.Equal(2, misplaced.Exit);
        Assert.Contains("--columns does not apply to a ttf export", misplaced.Err);
        Assert.Equal(2, CliHarness.Run(work.Root, "--export", "font.tvf", "raw", "out.tvf").Exit);
        Assert.Equal(2, CliHarness.Run(work.Root, "--export", "font.tvf", "atlas", "a.png", "--paper", "white").Exit);
        Assert.Equal(2, CliHarness.Run(work.Root, "--export", "font.tvf", "raw", "a.bin", "--metadata", "a.txt").Exit);
        Assert.Equal(2, CliHarness.Run(work.Root, "--export", "font.tvf", "raw", "a.bin", "--order", "map:raw", "--repertoire", "r.txt").Exit);
        Assert.False(File.Exists(work.At("font.ttf")));
    }

    [Fact]
    public void Strict_refuses_a_lossy_export_with_exit_3_and_writes_nothing()
    {
        using var work = new Workspace();
        FontFile(work);
        CliRun run = CliHarness.Run(work.Root, "--export", "font.tvf", "ttf", "font.ttf", "--strict", "--json");
        Assert.Equal(3, run.Exit);
        JsonElement report = run.Json();
        Assert.Equal("strict-loss", report.GetProperty("errors")[0].Text("code"));
        Assert.False(report.GetProperty("result").GetProperty("conversion").GetProperty("lossless").GetBoolean());
        Assert.False(File.Exists(work.At("font.ttf")));

        // Without the legacy map and the source text, nothing is lost.
        CliHarness.Save(work, "plain.tvf", TrueTypeTests.ShapesFont(8, 8, 7));
        Assert.Equal(0, CliHarness.Run(work.Root, "--export", "plain.tvf", "ttf", "plain.ttf", "--strict").Exit);
    }

    [Fact]
    public void A_refused_conversion_is_exit_1()
    {
        using var work = new Workspace();
        FontFile(work);
        CliRun run = CliHarness.Run(work.Root, "--export", "font.tvf", "raw", "font.bin", "--order", "map:nothing", "--json");
        Assert.Equal(1, run.Exit);
        Assert.Equal("conversion-refused", run.Json().GetProperty("errors")[0].Text("code"));
    }

    [Fact]
    public void An_existing_output_is_replaced_only_with_overwrite()
    {
        using var work = new Workspace();
        FontFile(work);
        Text(work, "font.ttf", "old");
        CliRun refused = CliHarness.Run(work.Root, "--export", "font.tvf", "ttf", "font.ttf", "--json");
        Assert.Equal(1, refused.Exit);
        Assert.Equal("output-exists", refused.Json().GetProperty("errors")[0].Text("code"));
        Assert.Equal("old", File.ReadAllText(work.At("font.ttf")));
        Assert.Equal(0, CliHarness.Run(work.Root, "--export", "font.tvf", "ttf", "font.ttf", "--overwrite").Exit);
        Assert.NotEqual("old", File.ReadAllText(work.At("font.ttf")));
    }

    [Fact]
    public void An_output_or_sidecar_never_replaces_an_input_by_another_spelling()
    {
        using var work = new Workspace();
        FontFile(work);
        Text(work, "rep.json", "U+0041 U+0042");
        string before = CliHarness.Sha256(work.At("rep.json"));
        CliRun run = CliHarness.Run(work.Root, "--export", "font.tvf", "raw", "out.bin", "--repertoire", "rep.json",
            "--report", "./sub/../rep.json", "--overwrite", "--json");
        Assert.Equal(1, run.Exit);
        Assert.Equal("output-is-input", run.Json().GetProperty("errors")[0].Text("code"));
        Assert.Equal(before, CliHarness.Sha256(work.At("rep.json")));
        Assert.False(File.Exists(work.At("out.bin"))); // the data is not written when its report cannot be

        CliRun twice = CliHarness.Run(work.Root, "--export", "font.tvf", "raw", "same.json", "--metadata", "./same.json");
        Assert.Equal(2, twice.Exit);
        Assert.Contains("written twice", twice.Err);
    }

    // ── import ───────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("raw", "raw", "font.bin")]
    [InlineData("atlas", "atlas", "font.png")]
    public void The_sidecar_makes_RAW_and_atlas_round_trips_lossless(string export, string import, string file)
    {
        using var work = new Workspace();
        FontFile(work);
        Assert.Equal(0, CliHarness.Run(work.Root, "--export", "font.tvf", export, file, "--metadata", file + ".json").Exit);
        CliRun back = CliHarness.Run(work.Root, "--import", import, file, "back.tvf", "--metadata", file + ".json", "--strict", "--json");
        Assert.True(back.Exit == 0, back.Err);
        Assert.True(back.Json().GetProperty("result").GetProperty("conversion").GetProperty("lossless").GetBoolean());
        Assert.Equal(CliHarness.Sha256(work.At("font.tvf")), CliHarness.Sha256(work.At("back.tvf")));
        Assert.Equal(0, CliHarness.Run(work.Root, "--compare", "font.tvf", "back.tvf", "--fail-on-difference").Exit);
    }

    [Fact]
    public void A_damaged_sidecar_or_data_is_refused()
    {
        using var work = new Workspace();
        FontFile(work);
        Assert.Equal(0, CliHarness.Run(work.Root, "--export", "font.tvf", "raw", "font.bin", "--metadata", "font.json").Exit);
        byte[] data = File.ReadAllBytes(work.At("font.bin"));
        data[3] ^= 0x10;
        work.File("font.bin", data);
        CliRun run = CliHarness.Run(work.Root, "--import", "raw", "font.bin", "back.tvf", "--metadata", "font.json");
        Assert.Equal(1, run.Exit);
        Assert.False(File.Exists(work.At("back.tvf")));
    }

    [Theory]
    [InlineData("ttf", "pixel-ttf", "font.ttf")]
    [InlineData("psf2", "psf", "font.psf")]
    [InlineData("bdf", "bdf", "font.bdf")]
    public void Self_describing_formats_keep_the_pixels_and_the_Unicode_map(string export, string import, string file)
    {
        using var work = new Workspace();
        FontFile(work);
        Assert.Equal(0, CliHarness.Run(work.Root, "--export", "font.tvf", export, file).Exit);
        string[] extra = import == "psf" ? ["--baseline", "7"] : [];
        CliRun back = CliHarness.Run(work.Root, ["--import", import, file, "back.tvf", "--json", .. extra]);
        Assert.True(back.Exit == 0, back.Err);
        TvfFont original = Font(), result = TvfFont.Load(work.At("back.tvf"));
        Assert.Equal((original.Width, original.Height, original.Baseline), (result.Width, result.Height, result.Baseline));
        Assert.Equal(original.Unicode.Keys, result.Unicode.Keys);
        foreach ((int scalar, int id) in original.Unicode)
            Assert.Equal(original.Glyphs[id], result.Glyphs[result.Unicode[scalar]]);
    }

    [Fact]
    public void The_original_import_profiles_are_unchanged()
    {
        using var work = new Workspace();
        work.File("glyphs.bin", Synthetic.Rows(8, 8, 4));
        CliRun run = CliHarness.Run(work.Root, "--import", "rows", "glyphs.bin", "a.tvf", "--shape", "8x8x4", "--baseline", "7");
        Assert.Equal(0, run.Exit);
        Assert.Equal("a.tvf: 4 glyphs 8x8, 0 Unicode mappings\n", run.Out);
        CliRun again = CliHarness.Run(work.Root, "--import", "rows", "glyphs.bin", "a.tvf");
        Assert.Equal(1, again.Exit); // an original import never overwrites
    }

    [Fact]
    public void Interchange_import_options_are_checked_per_format()
    {
        using var work = new Workspace();
        work.File("glyphs.bin", Synthetic.Rows(8, 8, 4));
        Assert.Equal(2, CliHarness.Run(work.Root, "--import", "bdf", "glyphs.bin", "a.tvf", "--cell", "8x8").Exit);
        Assert.Equal(2, CliHarness.Run(work.Root, "--import", "raw", "glyphs.bin", "a.txt").Exit);
        CliRun noCell = CliHarness.Run(work.Root, "--import", "raw", "glyphs.bin", "a.tvf");
        Assert.Equal(1, noCell.Exit);
        Assert.Contains("--cell", noCell.Err);
        CliRun scanline = CliHarness.Run(work.Root, "--import", "raw", "glyphs.bin", "a.tvf", "--cell", "8x8", "--baseline", "7", "--layout", "scanline");
        Assert.Equal(1, scanline.Exit);
        Assert.Contains("--count", scanline.Err);
        CliRun ok = CliHarness.Run(work.Root, "--import", "raw", "glyphs.bin", "a.tvf", "--cell", "8x8", "--baseline", "7", "--json");
        Assert.Equal(0, ok.Exit);
        Assert.Equal(4, TvfFont.Load(work.At("a.tvf")).Glyphs.Count);
        // Without a sidecar there is no Unicode: unresolved, which strict refuses.
        Assert.Equal(3, CliHarness.Run(work.Root, "--import", "raw", "glyphs.bin", "b.tvf", "--cell", "8x8", "--baseline", "7", "--strict").Exit);
    }

    [Fact]
    public void Garbage_is_refused_by_every_importer()
    {
        using var work = new Workspace();
        work.File("junk", Synthetic.Noise(3000));
        foreach (string format in new[] { "pixel-ttf", "atlas", "psf", "bdf" })
        {
            CliRun run = CliHarness.Run(work.Root, "--import", format, "junk", $"{format}.tvf");
            Assert.True(run.Exit == 1, $"{format}: {run.Exit} {run.Err}");
            Assert.False(File.Exists(work.At($"{format}.tvf")));
        }
    }

    // ── help ─────────────────────────────────────────────────────────────────

    [Fact]
    public void Help_describes_export_and_the_interchange_imports()
    {
        using var work = new Workspace();
        CliRun general = CliHarness.Run(work.Root, "--help");
        Assert.StartsWith("Usage: svfd [font.tvf]", general.Out);
        Assert.Contains("--export <font.tvf> <format> <output>", general.Out);
        CliRun export = CliHarness.Run(work.Root, "--help", "export");
        Assert.Equal(0, export.Exit);
        foreach (string format in new[] { "ttf", "raw", "atlas", "specimen", "psf1", "psf2", "bdf" }) Assert.Contains(format, export.Out);
        Assert.Equal(export.Out, CliHarness.Run(work.Root, "--export", "--help").Out);
        Assert.Contains("pixel-ttf", CliHarness.Run(work.Root, "--help", "import").Out);
        Assert.Equal(2, CliHarness.Run(work.Root, "--export").Exit);
    }

    // ── batch ────────────────────────────────────────────────────────────────

    private const string Head = """{ "format": "tsharpvision-font-batch", "version": 1, "steps": [""";

    [Fact]
    public void A_batch_exports_reimports_and_compares()
    {
        using var work = new Workspace();
        FontFile(work);
        // A batch writes only after its last step, so a step cannot read what an earlier one exports.
        Text(work, "early.json", Head + """
              { "op": "open", "name": "font", "input": "font.tvf" },
              { "op": "export", "font": "font", "format": "atlas", "output": "out/font.png", "metadata": "out/font.png.json" },
              { "op": "import", "name": "back", "input": "out/font.png", "format": "atlas", "metadata": "out/font.png.json" }
            ] }
            """);
        CliRun early = CliHarness.Run(work.Root, "--batch", "early.json", "--json");
        Assert.Equal(1, early.Exit);
        Assert.Equal("missing", early.Json().GetProperty("errors")[0].Text("code"));
        Assert.False(Directory.Exists(work.At("out")));

        Text(work, "export.json", Head + """
              { "op": "open", "name": "font", "input": "font.tvf" },
              { "op": "export", "font": "font", "format": "ttf", "output": "out/font.ttf", "family": "Batch Pixels" },
              { "op": "export", "font": "font", "format": "atlas", "output": "out/font.png", "metadata": "out/font.png.json", "scale": 2 },
              { "op": "export", "font": "font", "format": "bdf", "output": "out/font.bdf", "bbox": "cell" }
            ] }
            """);
        CliRun exported = CliHarness.Run(work.Root, "--batch", "export.json", "--json");
        Assert.True(exported.Exit == 0, exported.Err);
        JsonElement steps = exported.Json().GetProperty("result").GetProperty("steps");
        Assert.Equal("ttf", steps[1].GetProperty("conversion").Text("format"));
        Assert.Equal(["out/font.ttf", "out/font.png", "out/font.png.json", "out/font.bdf"],
            exported.Json().GetProperty("outputs").EnumerateArray().Select(o => o.Text("path")));

        Text(work, "job.json", Head + """
              { "op": "open", "name": "font", "input": "font.tvf" },
              { "op": "import", "name": "back", "input": "out/font.png", "format": "atlas", "metadata": "out/font.png.json" },
              { "op": "import", "name": "bdf", "input": "out/font.bdf", "format": "bdf" },
              { "op": "compare", "first": "font", "second": "back", "onDifference": "fail" }
            ] }
            """);
        CliRun round = CliHarness.Run(work.Root, "--batch", "job.json", "--json");
        Assert.True(round.Exit == 0, round.Err);
        Assert.Equal("ok", round.Json().GetProperty("result").GetProperty("steps")[3].Text("status"));
        Assert.True(round.Json().GetProperty("result").GetProperty("steps")[1].GetProperty("conversion").GetProperty("lossless").GetBoolean());

        // Writing over a file that the same batch reads is refused, however it is spelled.
        Text(work, "loop.json", Head + """
              { "op": "import", "name": "back", "input": "out/font.png", "format": "atlas", "metadata": "out/font.png.json" },
              { "op": "export", "font": "back", "format": "atlas", "output": "out/./font.png" }
            ] }
            """);
        CliRun loop = CliHarness.Run(work.Root, "--batch", "loop.json", "--overwrite", "--json");
        Assert.Equal(1, loop.Exit);
        Assert.Equal("output-is-input", loop.Json().GetProperty("errors")[0].Text("code"));
    }

    [Theory]
    [InlineData("""{ "op": "export", "font": "font", "format": "ttf", "output": "a.ttf", "columns": 4 }""", "'columns' does not apply")]
    [InlineData("""{ "op": "export", "font": "font", "format": "ttf", "output": "a.tvf" }""", "not .tvf")]
    [InlineData("""{ "op": "export", "font": "font", "format": "otf", "output": "a.otf" }""", "'format' takes")]
    [InlineData("""{ "op": "export", "font": "font", "format": "raw", "output": "a.bin", "metadata": "font.tvf.json", "colour": 1 }""", "unknown property 'colour'")]
    [InlineData("""{ "op": "export", "font": "font", "format": "raw", "output": "a.bin", "dropUnmapped": true }""", "'dropUnmapped' does not apply")]
    [InlineData("""{ "op": "export", "font": "font", "format": "ttf", "output": "a.ttf", "strict": "yes" }""", "'strict' must be true or false")]
    [InlineData("""{ "op": "import", "name": "x", "input": "a.bdf", "format": "bdf", "profile": "rows" }""", "unknown property 'profile'")]
    [InlineData("""{ "op": "export", "font": "font", "format": "ttf", "output": "a.ttf" }, { "op": "save", "font": "font", "output": "a.tvf" }, { "op": "export", "font": "font", "format": "bdf", "output": "./a.ttf" }""", "written twice")]
    [InlineData("""{ "op": "export", "font": "font", "format": "raw", "output": "a.bin", "metadata": "a.json" }, { "op": "save", "font": "font", "output": "b.tvf", "provenance": "a.json" }""", "written twice")]
    public void Malformed_export_steps_stop_before_anything_runs(string steps, string message)
    {
        using var work = new Workspace();
        FontFile(work);
        Text(work, "job.json", Head + """{ "op": "open", "name": "font", "input": "font.tvf" }, """ + steps + "] }");
        CliRun run = CliHarness.Run(work.Root, "--batch", "job.json");
        Assert.Equal(2, run.Exit);
        Assert.Contains(message, run.Err);
        Assert.Equal(["font.tvf", "job.json"], Directory.GetFiles(work.Root).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void A_strict_export_step_stops_the_batch_with_exit_3()
    {
        using var work = new Workspace();
        FontFile(work);
        Text(work, "job.json", Head + """
              { "op": "open", "name": "font", "input": "font.tvf" },
              { "op": "save", "font": "font", "output": "copy.tvf" },
              { "op": "export", "font": "font", "format": "psf2", "output": "font.psf", "strict": true }
            ] }
            """);
        CliRun run = CliHarness.Run(work.Root, "--batch", "job.json", "--json");
        Assert.Equal(3, run.Exit);
        Assert.Equal("strict-loss", run.Json().GetProperty("errors")[0].Text("code"));
        Assert.False(File.Exists(work.At("copy.tvf")));
    }

    // ── output safety ────────────────────────────────────────────────────────

    [Fact]
    public void A_profile_that_is_only_extended_is_an_input_too()
    {
        using var work = new Workspace();
        File.Copy(Path.Combine(CliHarness.BuiltInProfiles, "screen-variant.tvmap.json"), work.At("screen-variant.tvmap.json"));
        Text(work, "mine.tvmap.json", """
            { "schemaVersion": 1, "id": "mine", "name": "Mine", "description": "Derived.", "extends": "screen-variant",
              "entries": [] }
            """);
        string parent = CliHarness.Sha256(work.At("screen-variant.tvmap.json"));
        CliRun run = CliHarness.Run(work.Root, "--profile", "mine.tvmap.json", "--report", "screen-variant.tvmap.json", "--overwrite");
        Assert.Equal(1, run.Exit);
        Assert.Contains("also an input", run.Err);
        Assert.Equal(parent, CliHarness.Sha256(work.At("screen-variant.tvmap.json")));

        CliRun listed = CliHarness.Run(work.Root, "--profile", "mine.tvmap.json", "--json");
        Assert.Equal(0, listed.Exit);
        Assert.Equal(["profile mine.tvmap.json", "profile-base screen-variant.tvmap.json"],
            listed.Json().GetProperty("inputs").EnumerateArray().Select(i => $"{i.Text("role")} {i.Text("path")}"));
    }

    [Fact]
    public void Built_in_profile_files_are_protected_without_being_listed()
    {
        using var work = new Workspace();
        string library = Directory.CreateDirectory(work.At("library")).FullName;
        foreach (string file in Directory.GetFiles(CliHarness.BuiltInProfiles)) File.Copy(file, Path.Combine(library, Path.GetFileName(file)));
        string target = Path.Combine(library, "screen-standard.tvmap.json");
        string before = CliHarness.Sha256(target);
        var output = new StringWriter();
        var error = new StringWriter();
        int? exit = CommandLine.TryRun(["--profile", "screen-variant", "--report", target, "--overwrite"], output, error, work.Root,
            new MappingCatalog { Folder = library });
        Assert.Equal(1, exit);
        Assert.Equal(before, CliHarness.Sha256(target));

        exit = CommandLine.TryRun(["--profile", "screen-variant", "--json"], output = new StringWriter(), error, work.Root,
            new MappingCatalog { Folder = library });
        Assert.Equal(0, exit);
        Assert.Empty(JsonDocument.Parse(output.ToString()).RootElement.GetProperty("inputs").EnumerateArray());
    }

    [Fact]
    public void A_failed_write_after_earlier_files_restores_what_was_replaced()
    {
        using var work = new Workspace();
        FontFile(work);
        Text(work, "font.ttf", "old ttf");
        Text(work, "font.bdf", "old bdf");
        Text(work, "job.json", Head + """
              { "op": "open", "name": "font", "input": "font.tvf" },
              { "op": "export", "font": "font", "format": "ttf", "output": "font.ttf" },
              { "op": "export", "font": "font", "format": "psf2", "output": "new.psf" },
              { "op": "export", "font": "font", "format": "bdf", "output": "font.bdf" }
            ] }
            """);
        OutputFiles.BeforePlace = path =>
        {
            if (path.EndsWith("font.bdf", StringComparison.Ordinal)) throw new IOException("injected failure");
        };
        CliRun run;
        try { run = CliHarness.Run(work.Root, "--batch", "job.json", "--overwrite", "--json"); }
        finally { OutputFiles.BeforePlace = null; }
        Assert.Equal(1, run.Exit);
        Assert.Equal("write-failed", run.Json().GetProperty("errors")[0].Text("code"));
        Assert.Contains("restored", run.Err);
        Assert.Equal("old ttf", File.ReadAllText(work.At("font.ttf")));
        Assert.Equal("old bdf", File.ReadAllText(work.At("font.bdf")));
        Assert.False(File.Exists(work.At("new.psf")));
        Assert.Equal(["font.bdf", "font.ttf", "font.tvf", "job.json"], Directory.GetFiles(work.Root).Select(Path.GetFileName).Order(StringComparer.Ordinal));

        // The same batch without the failure replaces all of them.
        Assert.Equal(0, CliHarness.Run(work.Root, "--batch", "job.json", "--overwrite").Exit);
        Assert.NotEqual("old ttf", File.ReadAllText(work.At("font.ttf")));
        Assert.True(File.Exists(work.At("new.psf")));
        Assert.Equal(["font.bdf", "font.ttf", "font.tvf", "job.json", "new.psf"], Directory.GetFiles(work.Root).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void A_symbolic_link_cannot_make_an_output_replace_an_input()
    {
        using var work = new Workspace();
        FontFile(work);
        Text(work, "rep.txt", "U+0041");
        try { File.CreateSymbolicLink(work.At("link.json"), work.At("rep.txt")); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            return; // creating links needs a privilege this machine does not grant; the canonical check is still exercised below
        }
        string before = CliHarness.Sha256(work.At("rep.txt"));
        CliRun run = CliHarness.Run(work.Root, "--export", "font.tvf", "raw", "out.bin", "--repertoire", "rep.txt",
            "--metadata", "link.json", "--overwrite");
        Assert.Equal(1, run.Exit);
        Assert.Equal(before, CliHarness.Sha256(work.At("rep.txt")));
    }

    [Fact]
    public void Canonical_paths_resolve_dot_segments()
    {
        using var work = new Workspace();
        string canonical = OutputFiles.Canonical(Path.Combine(work.Root, "x", "..", "a.json"));
        Assert.DoesNotContain("..", canonical);
        Assert.Equal("a.json", Path.GetFileName(canonical));
        // Not equal to work.At in text: links are resolved too, and the temporary folder of macOS is behind one (/var).
        // It has to name the same file.
        File.WriteAllText(canonical, "here");
        Assert.Equal("here", File.ReadAllText(work.At("a.json")));
    }

    [Fact]
    public void A_manifest_string_with_a_lone_surrogate_is_a_usage_error_not_a_crash()
    {
        using var work = new Workspace();
        work.File("bad.batch.json", Encoding.UTF8.GetBytes(
            "{\"format\":\"tsharpvision-font-batch\",\"version\":1,\"steps\":[{\"op\":\"open\",\"name\":\"a\",\"input\":\"\\ud800.tvf\"}]}"));
        CliRun run = CliHarness.Run(work.Root, "--batch", "bad.batch.json", "--json");
        Assert.Equal(2, run.Exit);
        Assert.Equal("usage-error", run.Json().Text("status"));
    }
}
