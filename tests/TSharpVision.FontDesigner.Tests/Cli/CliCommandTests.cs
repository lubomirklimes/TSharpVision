using System.Text.Json;
using TSharpVision.FontDesigner.Cli;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Tests.Cli;

/// <summary>The commands of the command line, run in this process over synthetic fonts.</summary>
public sealed class CliCommandTests
{
    // ── Compatibility, help and errors ───────────────────────────────────────

    [Fact]
    public void The_original_usage_lines_and_commands_are_kept()
    {
        Assert.StartsWith("""
            Usage: svfd [font.tvf]
                   svfd --import <profile> <input> <output.tvf> [--shape WxHxCOUNT] [--baseline N]
            """, CommandLine.Usage);
        Assert.Contains("--inspect <font.tvf>", CommandLine.Usage);
        Assert.Contains("Profiles: rows, outline", CommandLine.Usage);
        using var work = new Workspace();
        CliRun help = CliHarness.Run(work.Root, "--help");
        Assert.Equal(0, help.Exit);
        Assert.Contains("--batch <manifest.json>", help.Out);
        Assert.Equal("", help.Err);
        Assert.Equal(0, CliHarness.Run(work.Root, "-h").Exit);
    }

    [Theory]
    [InlineData("import")]
    [InlineData("inspect")]
    [InlineData("validate")]
    [InlineData("coverage")]
    [InlineData("profile")]
    [InlineData("map")]
    [InlineData("edit")]
    [InlineData("merge")]
    [InlineData("compare")]
    [InlineData("batch")]
    public void Every_command_has_its_own_help(string command)
    {
        using var work = new Workspace();
        CliRun byName = CliHarness.Run(work.Root, "--help", command), byFlag = CliHarness.Run(work.Root, $"--{command}", "--help");
        Assert.Equal(0, byName.Exit);
        Assert.StartsWith($"--{command} ", byName.Out);
        Assert.Equal(byName.Out, byFlag.Out);
    }

    [Theory]
    [InlineData("--frobnicate")]
    [InlineData("--map")]
    [InlineData("--merge", "out.tvf", "one.tvf")]
    [InlineData("--inspect", "a.tvf", "--colour")]
    [InlineData("--map", "a.tvf", "p.json", "o.tvf", "--conflicts", "maybe")]
    [InlineData("--edit", "a.tvf", "b.tvf")]
    [InlineData("--edit", "a.tvf", "b.tvf", "--baseline", "seven")]
    [InlineData("--help", "frobnicate")]
    [InlineData("--import", "rows", "in.bin")]
    public void Malformed_commands_exit_2_and_say_why(params string[] args)
    {
        using var work = new Workspace();
        CliRun run = CliHarness.Run(work.Root, args);
        Assert.Equal(ExitCode.Usage, run.Exit);
        Assert.Equal("", run.Out);
        Assert.NotEqual("", run.Err);
        Assert.Empty(Directory.EnumerateFileSystemEntries(work.Root));
    }

    [Fact]
    public void A_file_alone_still_opens_the_editor_and_no_command_does()
    {
        using var work = new Workspace();
        Assert.Null(CliHarness.Run(work.Root).Exit);
        Assert.Null(CliHarness.Run(work.Root, "font.tvf").Exit);
        foreach (string command in new[] { "--inspect", "--validate", "--coverage", "--profile", "--map", "--edit", "--merge", "--compare", "--batch" })
            Assert.NotNull(CliHarness.Run(work.Root, command, "missing.tvf").Exit);
    }

    [Fact]
    public void Inspect_prints_what_it_always_printed()
    {
        using var work = new Workspace();
        TvfFont font = FontEdits.AddMap(FontEdits.SetMetadata(Synthetic.Font(count: 3), new TvfMetadata("Probe")), "raw");
        font = FontEdits.ToggleInverse(FontEdits.MapCode(FontEdits.MapScalar(font, 0x41, 0), "raw", 1, 1), "raw");
        string path = CliHarness.Save(work, "a.tvf", font);
        CliRun run = CliHarness.Run(work.Root, "--inspect", path);
        Assert.Equal(0, run.Exit);
        Assert.Equal("Probe: 8x8, baseline 7, 3 glyphs, 1 Unicode mappings\n  map raw: 1 entries, 80-FF inverse\n", run.Out);
    }

    [Fact]
    public void Json_output_is_one_report_and_nothing_else()
    {
        using var work = new Workspace();
        string path = CliHarness.Save(work, "a.tvf", FontEdits.MapScalar(FontEdits.MapScalar(Synthetic.Font(), 0x41, 0), 0x391, 0));
        CliRun run = CliHarness.Run(work.Root, "--inspect", "a.tvf", "--json", "--mappings");
        JsonElement report = run.Json();
        Assert.Equal("tsharpvision-fontdesigner-report", report.Text("format"));
        Assert.Equal(1, report.Int("version"));
        Assert.Equal("inspect", report.Text("operation"));
        Assert.Equal("ok", report.Text("status"));
        Assert.Equal("a.tvf", report.GetProperty("inputs")[0].Text("path"));
        Assert.Equal(CliHarness.Sha256(path), report.GetProperty("inputs")[0].Text("sha256"));
        JsonElement stats = report.GetProperty("result").GetProperty("statistics");
        Assert.Equal(1, stats.Int("aliases"));
        Assert.Equal(3, stats.Int("unmappedGlyphs"));
        JsonElement aliases = report.GetProperty("result").GetProperty("mappings").GetProperty("aliases");
        Assert.Equal("U+0391", aliases[0].GetProperty("scalars")[1].GetString());
        Assert.DoesNotContain("\r", run.Out);
    }

    [Fact]
    public void Missing_and_damaged_files_fail_with_their_kind()
    {
        using var work = new Workspace();
        byte[] good = Synthetic.Font().ToArray();
        byte[] damaged = (byte[])good.Clone();
        damaged[^1] ^= 1;
        byte[] newer = (byte[])good.Clone();
        newer[4] = 2;
        work.File("damaged.tvf", damaged);
        work.File("newer.tvf", newer);
        work.File("text.tvf", "hello"u8.ToArray());
        foreach ((string file, string kind) in new[] { ("none.tvf", "missing"), ("damaged.tvf", "invalid"), ("newer.tvf", "unsupported-version"), ("text.tvf", "not-tvf") })
        {
            CliRun run = CliHarness.Run(work.Root, "--validate", file, "--json");
            Assert.Equal(ExitCode.Failed, run.Exit);
            JsonElement report = run.Json();
            Assert.Equal("failed", report.Text("status"));
            Assert.Equal(kind, report.GetProperty("errors")[0].Text("code"));
            Assert.NotEqual("", run.Err);
        }
    }

    // ── Validation and coverage ──────────────────────────────────────────────

    [Fact]
    public void Validation_reports_warnings_and_strict_turns_them_into_exit_3()
    {
        using var work = new Workspace();
        TvfFont font = FontEdits.MapScalar(FontEdits.Clear(Synthetic.Font(), 1), 0x41, 1); // a letter on a blank glyph
        CliHarness.Save(work, "a.tvf", font);
        CliRun run = CliHarness.Run(work.Root, "--validate", "a.tvf", "--json");
        Assert.Equal(0, run.Exit);
        string[] codes = [.. run.Json().GetProperty("warnings").EnumerateArray().Select(w => w.Text("code"))];
        Assert.Equal(["unreachable-glyphs", "blank-mapped"], codes);
        Assert.Contains("warning:", run.Err);
        Assert.Equal(ExitCode.CheckFailed, CliHarness.Run(work.Root, "--validate", "a.tvf", "--strict").Exit);
    }

    [Fact]
    public void Coverage_separates_structure_from_ink()
    {
        using var work = new Workspace();
        TvfFont font = Synthetic.Font(count: 5);
        font = FontEdits.Clear(FontEdits.Clear(font, 2), 3);
        foreach ((int scalar, int id) in new[] { (0x41, 0), (0x42, 2), (0x20, 3), (0xA0, 1), (0xFFFD, 4), (0x43, 4) })
            font = FontEdits.MapScalar(font, scalar, id);
        CliHarness.Save(work, "a.tvf", font);
        work.File("need.txt", "U+0041-U+0044 # A-D\nblank: U+0020\nU+00A0\nchars: AÁ\n"u8.ToArray());
        CliRun run = CliHarness.Run(work.Root, "--coverage", "a.tvf", "need.txt", "--json");
        Assert.Equal(ExitCode.CheckFailed, run.Exit);
        JsonElement coverage = run.Json().GetProperty("result").GetProperty("coverage");
        Assert.Equal(7, coverage.Int("required"));
        Assert.Equal(1, coverage.Int("duplicatesInRepertoire"));
        Assert.Equal(2, coverage.Int("covered")); // A, space
        Assert.Equal(2, coverage.Int("missing")); // D, Á
        Assert.Equal(1, coverage.Int("blankGlyph")); // B
        Assert.Equal(1, coverage.Int("unexpectedInk")); // no-break space with ink
        Assert.Equal(1, coverage.Int("replacement")); // C shows the glyph of U+FFFD
        string[] problems = [.. coverage.GetProperty("problems").EnumerateArray().Select(p => p.Text("scalar"))];
        Assert.Equal(["U+0042", "U+0043", "U+0044", "U+00A0", "U+00C1"], problems);

        work.File("all.txt", "U+0041\nblank: U+0020\n"u8.ToArray());
        Assert.Equal(0, CliHarness.Run(work.Root, "--coverage", "a.tvf", "all.txt").Exit);
        Assert.Equal(CliHarness.Run(work.Root, "--coverage", "a.tvf", "need.txt", "--json").Out, run.Out);
    }

    [Theory]
    [InlineData("0041")]
    [InlineData("U+D800")]
    [InlineData("U+110000")]
    [InlineData("U+0050-U+0041")]
    [InlineData("chars: \u0007")]
    [InlineData("name: x")]
    public void A_bad_repertoire_line_is_named(string line)
    {
        using var work = new Workspace();
        CliHarness.Save(work, "a.tvf", Synthetic.Font());
        work.File("bad.txt", System.Text.Encoding.UTF8.GetBytes($"U+0041\n{line}\n"));
        CliRun run = CliHarness.Run(work.Root, "--coverage", "a.tvf", "bad.txt");
        Assert.Equal(ExitCode.Failed, run.Exit);
        Assert.Contains("bad.txt, line 2", run.Err);
    }

    [Fact]
    public void A_repertoire_range_skips_surrogates()
    {
        Repertoire repertoire = Repertoire.Parse("U+D7FF-U+E000", "r");
        Assert.Equal([0xD7FF, 0xE000], repertoire.Scalars);
    }

    // ── Mapping profiles ─────────────────────────────────────────────────────

    private static TvfFont RawFont(int count = 6)
    {
        TvfFont font = FontEdits.AddMap(Synthetic.Font(count: count), "raw");
        for (int code = 0; code < count; code++) font = FontEdits.MapCode(font, "raw", code, code);
        return FontEdits.Clear(font, 3);
    }

    private const string Profile = """
        {
          "schemaVersion": 1, "id": "probe", "name": "Probe", "description": "A test layout.",
          "source": { "space": "legacyCode", "maps": ["raw"] },
          "expected": { "width": 8, "height": 8 },
          "entries": [
            { "codes": "00-02", "unicode": "U+0041" },
            { "codes": "03", "unicode": "U+0020", "blank": true },
            { "codes": "04", "unicode": "U+00B7", "aliases": [{ "unicode": "U+2219", "intent": "same dot" }] },
            { "codes": "05", "status": "unresolved", "reason": "Unknown." },
            { "codes": "07", "unicode": "U+0058" }
          ]
        }
        """;

    [Fact]
    public void A_profile_changes_only_the_Unicode_map()
    {
        using var work = new Workspace();
        TvfFont font = RawFont();
        CliHarness.Save(work, "raw.tvf", font);
        work.File("probe.tvmap.json", System.Text.Encoding.UTF8.GetBytes(Profile));
        CliRun run = CliHarness.Run(work.Root, "--map", "raw.tvf", "probe.tvmap.json", "out.tvf", "--json");
        Assert.Equal(0, run.Exit);
        TvfFont mapped = TvfFont.Load(work.At("out.tvf"));
        Assert.Equal(font.Glyphs, mapped.Glyphs);
        Assert.Equal(font.LegacyMaps.Keys, mapped.LegacyMaps.Keys);
        Assert.Equal(font.LegacyMaps["raw"].Entries, mapped.LegacyMaps["raw"].Entries);
        Assert.Equal(font.Metadata, mapped.Metadata);
        Assert.Equal([0x20, 0x41, 0x42, 0x43, 0xB7], mapped.Unicode.Keys);
        Assert.Equal(4, mapped.Unicode[0xB7]);
        JsonElement result = run.Json().GetProperty("result");
        Assert.Equal(1, result.GetProperty("counts").Int("missing")); // code 07 is not in the font
        Assert.Equal(1, result.GetProperty("counts").Int("unresolved"));
        Assert.Equal(1, result.GetProperty("counts").Int("optional"));
        Assert.Equal("output-exists", CliHarness.Run(work.Root, "--map", "raw.tvf", "probe.tvmap.json", "out.tvf", "--json").Json()
            .GetProperty("errors")[0].Text("code"));

        Assert.Equal(0, CliHarness.Run(work.Root, "--map", "raw.tvf", "probe.tvmap.json", "aliased.tvf", "--aliases").Exit);
        Assert.Equal(4, TvfFont.Load(work.At("aliased.tvf")).Unicode[0x2219]);
    }

    [Fact]
    public void Conflicts_stop_by_default_and_follow_an_explicit_policy()
    {
        using var work = new Workspace();
        CliHarness.Save(work, "raw.tvf", FontEdits.MapScalar(RawFont(), 0x41, 5)); // A shows glyph 5 already
        work.File("probe.tvmap.json", System.Text.Encoding.UTF8.GetBytes(Profile));

        CliRun fail = CliHarness.Run(work.Root, "--map", "raw.tvf", "probe.tvmap.json", "out.tvf", "--json");
        Assert.Equal(ExitCode.CheckFailed, fail.Exit);
        Assert.False(File.Exists(work.At("out.tvf")));
        JsonElement report = fail.Json();
        Assert.Equal("mapping-conflict", report.GetProperty("errors")[0].Text("code"));
        JsonElement blocking = report.GetProperty("result").GetProperty("blocking")[0];
        Assert.Equal("U+0041", blocking.Text("scalar"));
        Assert.Equal(5, blocking.Int("current"));
        Assert.Contains("probe entries[0]", blocking.Text("rule"));

        Assert.Equal(0, CliHarness.Run(work.Root, "--map", "raw.tvf", "probe.tvmap.json", "keep.tvf", "--conflicts", "keep").Exit);
        Assert.Equal(5, TvfFont.Load(work.At("keep.tvf")).Unicode[0x41]);
        Assert.Equal(0, CliHarness.Run(work.Root, "--map", "raw.tvf", "probe.tvmap.json", "replace.tvf", "--conflicts", "replace").Exit);
        Assert.Equal(0, TvfFont.Load(work.At("replace.tvf")).Unicode[0x41]);
    }

    [Fact]
    public void Two_glyphs_claiming_one_key_are_never_decided_for_the_user()
    {
        using var work = new Workspace();
        CliHarness.Save(work, "raw.tvf", RawFont());
        work.File("twice.tvmap.json", """
            { "schemaVersion": 1, "id": "twice", "name": "Twice", "description": "Two codes, one scalar.",
              "source": { "space": "legacyCode", "maps": ["raw"] },
              "entries": [ { "codes": "00", "unicode": "U+0041" }, { "codes": "01", "unicode": "U+0041" } ] }
            """u8.ToArray());
        Assert.Equal(ExitCode.CheckFailed, CliHarness.Run(work.Root, "--map", "raw.tvf", "twice.tvmap.json", "o.tvf", "--conflicts", "replace").Exit);
        Assert.Equal(0, CliHarness.Run(work.Root, "--map", "raw.tvf", "twice.tvmap.json", "o.tvf", "--conflicts", "keep").Exit);
        Assert.Empty(TvfFont.Load(work.At("o.tvf")).Unicode);

        // Also when one of the two glyphs already holds the key: replace would only pick the other one.
        CliHarness.Save(work, "held.tvf", FontEdits.MapScalar(RawFont(), 0x41, 0));
        Assert.Equal(ExitCode.CheckFailed, CliHarness.Run(work.Root, "--map", "held.tvf", "twice.tvmap.json", "p.tvf", "--conflicts", "replace").Exit);
        Assert.False(File.Exists(work.At("p.tvf")));
    }

    [Fact]
    public void Replace_repoints_an_alias_only_when_aliases_are_chosen()
    {
        using var work = new Workspace();
        CliHarness.Save(work, "raw.tvf", FontEdits.MapScalar(RawFont(), 0x2219, 5)); // the alias's key shows glyph 5
        work.File("probe.tvmap.json", System.Text.Encoding.UTF8.GetBytes(Profile));

        CliRun plain = CliHarness.Run(work.Root, "--map", "raw.tvf", "probe.tvmap.json", "plain.tvf", "--conflicts", "replace", "--json");
        Assert.Equal(0, plain.Exit);
        Assert.Equal(5, TvfFont.Load(work.At("plain.tvf")).Unicode[0x2219]);
        Assert.Equal("U+2219", plain.Json().GetProperty("result").GetProperty("kept")[0].Text("scalar"));

        Assert.Equal(0, CliHarness.Run(work.Root, "--map", "raw.tvf", "probe.tvmap.json", "aliased.tvf", "--conflicts", "replace", "--aliases").Exit);
        Assert.Equal(4, TvfFont.Load(work.At("aliased.tvf")).Unicode[0x2219]);
    }

    [Fact]
    public void A_report_that_cannot_be_written_stops_the_font_too()
    {
        using var work = new Workspace();
        CliHarness.Save(work, "a.tvf", RawFont());
        work.File("r.json", [1]);
        CliRun run = CliHarness.Run(work.Root, "--edit", "a.tvf", "b.tvf", "--family", "X", "--report", "r.json");
        Assert.Equal(ExitCode.Failed, run.Exit);
        Assert.False(File.Exists(work.At("b.tvf")));
        Assert.Equal([1], File.ReadAllBytes(work.At("r.json")));
        Assert.Equal(0, CliHarness.Run(work.Root, "--edit", "a.tvf", "b.tvf", "--family", "X", "--report", "r.json", "--overwrite").Exit);
        Assert.True(File.Exists(work.At("b.tvf")));
    }

    [Fact]
    public void A_dry_run_writes_nothing_and_a_mismatch_needs_confirmation()
    {
        using var work = new Workspace();
        CliHarness.Save(work, "raw.tvf", RawFont());
        CliHarness.Save(work, "tall.tvf", FontEdits.Resize(RawFont(), 8, 10, 7));
        work.File("probe.tvmap.json", System.Text.Encoding.UTF8.GetBytes(Profile));
        CliRun dry = CliHarness.Run(work.Root, "--map", "raw.tvf", "probe.tvmap.json", "--dry-run", "--json", "--details");
        Assert.Equal(0, dry.Exit);
        Assert.True(dry.Json().GetProperty("result").GetProperty("dryRun").GetBoolean());
        Assert.Equal(["probe.tvmap.json", "raw.tvf"], Directory.EnumerateFiles(work.Root).Select(Path.GetFileName).Order().Take(2));
        Assert.Equal(3, Directory.EnumerateFiles(work.Root).Count());

        CliRun mismatch = CliHarness.Run(work.Root, "--map", "tall.tvf", "probe.tvmap.json", "--dry-run", "--json");
        Assert.Equal(ExitCode.CheckFailed, mismatch.Exit);
        Assert.Equal("profile-mismatch", mismatch.Json().GetProperty("errors")[0].Text("code"));
        Assert.Equal(0, CliHarness.Run(work.Root, "--map", "tall.tvf", "probe.tvmap.json", "--dry-run", "--allow-mismatch").Exit);
        Assert.Equal(ExitCode.Failed, CliHarness.Run(work.Root, "--map", "raw.tvf", "probe.tvmap.json", "--dry-run", "--source", "map:other").Exit);
    }

    [Fact]
    public void Profiles_are_validated_by_file_or_built_in_ID()
    {
        using var work = new Workspace();
        CliRun builtIn = CliHarness.Run(work.Root, "--profile", "printable-ascii", "--json");
        Assert.Equal(0, builtIn.Exit);
        Assert.Equal(95, builtIn.Json().GetProperty("result").GetProperty("profile").Int("mapped"));
        work.File("broken.tvmap.json", """{ "schemaVersion": 1, "id": "broken", "colour": 1 }"""u8.ToArray());
        CliRun broken = CliHarness.Run(work.Root, "--profile", "broken.tvmap.json", "--json");
        Assert.Equal(ExitCode.Failed, broken.Exit);
        Assert.Equal("invalid-profile", broken.Json().GetProperty("errors")[0].Text("code"));
        Assert.Equal("unknown-profile", CliHarness.Run(work.Root, "--profile", "no-such-profile", "--json").Json()
            .GetProperty("errors")[0].Text("code"));
    }

    // ── Metadata and structure ───────────────────────────────────────────────

    [Fact]
    public void Edit_changes_metadata_and_keeps_everything_else()
    {
        using var work = new Workspace();
        TvfFont font = RawFont();
        CliHarness.Save(work, "a.tvf", font);
        CliRun run = CliHarness.Run(work.Root, "--edit", "a.tvf", "b.tvf", "--family", "Renamed", "--attribution", "Me",
            "--add-map", "second:inverse", "--inverse", "raw:on", "--json");
        Assert.Equal(0, run.Exit);
        TvfFont edited = TvfFont.Load(work.At("b.tvf"));
        Assert.Equal(new TvfMetadata("Renamed", font.Metadata.Description, font.Metadata.Source, "Me"), edited.Metadata);
        Assert.Equal(font.Glyphs, edited.Glyphs);
        Assert.Equal(TvfInversePolicy.HighBitInverse, edited.LegacyMaps["second"].InversePolicy);
        Assert.Equal(TvfInversePolicy.HighBitInverse, edited.LegacyMaps["raw"].InversePolicy);
        Assert.False(run.Json().GetProperty("result").GetProperty("pixelsChanged").GetBoolean());

        // The same edit twice gives the same bytes.
        Assert.Equal(0, CliHarness.Run(work.Root, "--edit", "a.tvf", "c.tvf", "--family", "Renamed", "--attribution", "Me",
            "--add-map", "second:inverse", "--inverse", "raw:on").Exit);
        Assert.Equal(File.ReadAllBytes(work.At("b.tvf")), File.ReadAllBytes(work.At("c.tvf")));
    }

    [Theory]
    [InlineData("--baseline", "0")]
    [InlineData("--baseline", "9")]
    [InlineData("--cell", "4x8")] // ink would be cropped
    [InlineData("--family", "")]
    [InlineData("--remove-map", "absent")]
    [InlineData("--add-map", "Bad Name")]
    public void Structurally_invalid_edits_are_refused(string option, string value)
    {
        using var work = new Workspace();
        CliHarness.Save(work, "a.tvf", RawFont());
        CliRun run = CliHarness.Run(work.Root, "--edit", "a.tvf", "b.tvf", option, value);
        Assert.Equal(ExitCode.Failed, run.Exit);
        Assert.False(File.Exists(work.At("b.tvf")));
    }

    [Fact]
    public void A_baseline_alone_moves_no_pixel_and_a_cell_pads_without_loss()
    {
        using var work = new Workspace();
        TvfFont font = RawFont();
        CliHarness.Save(work, "a.tvf", font);
        Assert.Equal(0, CliHarness.Run(work.Root, "--edit", "a.tvf", "b.tvf", "--baseline", "6").Exit);
        TvfFont moved = TvfFont.Load(work.At("b.tvf"));
        Assert.Equal(6, moved.Baseline);
        Assert.Equal(font.Glyphs, moved.Glyphs);
        Assert.Equal(0, CliHarness.Run(work.Root, "--edit", "a.tvf", "c.tvf", "--cell", "10x10", "--baseline", "8").Exit);
        TvfFont padded = TvfFont.Load(work.At("c.tvf"));
        Assert.Equal((10, 10, 8), (padded.Width, padded.Height, padded.Baseline));
        Assert.All(font.Glyphs, g => Assert.Equal(g.Value.Rows.ToArray().Sum(b => System.Numerics.BitOperations.PopCount(b)),
            padded.Glyphs[g.Key].Rows.ToArray().Sum(b => System.Numerics.BitOperations.PopCount(b))));
    }

    // ── Merge ────────────────────────────────────────────────────────────────

    [Fact]
    public void The_sample_fonts_merge_with_reuse_aliases_and_a_kept_conflict()
    {
        using var work = new Workspace();
        TvfFont target = MappedBase();
        CliHarness.Save(work, "base.tvf", target);
        CliHarness.Save(work, "accents.tvf", SyntheticProduction.Accents());

        CliRun fail = CliHarness.Run(work.Root, "--merge", "m.tvf", "base.tvf", "accents.tvf", "--json");
        Assert.Equal(ExitCode.CheckFailed, fail.Exit);
        Assert.False(File.Exists(work.At("m.tvf")));
        JsonElement conflict = fail.Json().GetProperty("result").GetProperty("conflicts")[0];
        Assert.Equal(("unicode-collision", "U+0042 B"), (conflict.Text("kind"), conflict.Text("key")));

        CliRun keep = CliHarness.Run(work.Root, "--merge", "m.tvf", "base.tvf", "accents.tvf", "--conflicts", "keep", "--json");
        Assert.Equal(0, keep.Exit);
        TvfFont merged = TvfFont.Load(work.At("m.tvf"));
        Assert.All(target.Glyphs, g => Assert.Equal(g.Value, merged.Glyphs[g.Key])); // the target never changes
        Assert.All(target.Unicode, e => Assert.Equal(e.Value, merged.Unicode[e.Key]));
        Assert.Equal(target.LegacyMaps["raw"].Entries, merged.LegacyMaps["raw"].Entries);
        TvfFont accents = SyntheticProduction.Accents();
        Assert.Equal(accents.Glyphs[0], merged.GetGlyph(0xC1)); // Á was copied
        Assert.Equal(merged.Unicode[0xB7], merged.Unicode[0x22C5]); // the dot's second name became an alias
        Assert.Equal(accents.Glyphs[5], merged.GetLegacyGlyph("extra", 5)); // the map shows the source's B
        Assert.Equal(target.Glyphs[1], merged.GetGlyph(0x42)); // but text keeps the target's B
        Assert.Equal(accents.LegacyMaps["extra"].Entries.Count, merged.LegacyMaps["extra"].Entries.Count);
        for (int code = 0; code < 10; code++)
            Assert.Equal(accents.GetLegacyGlyph("extra", code), merged.GetLegacyGlyph("extra", code));

        JsonElement source = keep.Json().GetProperty("result").GetProperty("sources")[0];
        Assert.Equal(7, source.Int("addedGlyphs")); // Á É Í Ó, no-break space, the map-only glyph, the other B
        Assert.Equal(3, source.Int("reusedGlyphs")); // A, space, dot
        Assert.Equal(1, source.Int("aliasLinks"));
        Assert.Equal(1, source.Int("unicodeKept"));
        int first = target.Glyphs.Keys.Last() + 1;
        Assert.Equal(Enumerable.Range(first, 7), source.GetProperty("placements").EnumerateArray()
            .Where(p => p.Text("kind") == "copied").Select(p => p.Int("target")).Order());
    }

    [Fact]
    public void Another_cell_or_baseline_is_refused_unless_padding_is_chosen()
    {
        using var work = new Workspace();
        CliHarness.Save(work, "accents.tvf", SyntheticProduction.Accents());
        CliHarness.Save(work, "tall.tvf", SyntheticProduction.Tall());
        CliHarness.Save(work, "low.tvf", FontEdits.Resize(SyntheticProduction.Accents(), 8, 8, 6));
        foreach (string other in new[] { "tall.tvf", "low.tvf" })
        {
            CliRun run = CliHarness.Run(work.Root, "--merge", "m.tvf", "accents.tvf", other, "--json");
            Assert.Equal(ExitCode.CheckFailed, run.Exit);
            Assert.Equal("incompatible-cell", run.Json().GetProperty("errors")[0].Text("code"));
            Assert.False(File.Exists(work.At("m.tvf")));
        }
        // Into the taller cell nothing is lost; into the shorter one ink would be.
        Assert.Equal(0, CliHarness.Run(work.Root, "--merge", "m.tvf", "tall.tvf", "accents.tvf", "--allow-padding", "--conflicts", "keep").Exit);
        Assert.Equal(ExitCode.CheckFailed, CliHarness.Run(work.Root, "--merge", "n.tvf", "accents.tvf", "tall.tvf", "--allow-padding", "--conflicts", "keep").Exit);
    }

    [Fact]
    public void A_legacy_map_with_another_inverse_rule_is_a_conflict()
    {
        using var work = new Workspace();
        TvfFont a = FontEdits.MapCode(FontEdits.AddMap(Synthetic.Font(), "screen"), "screen", 0, 0);
        TvfFont b = FontEdits.ToggleInverse(a, "screen");
        CliHarness.Save(work, "a.tvf", a);
        CliHarness.Save(work, "b.tvf", b);
        CliRun run = CliHarness.Run(work.Root, "--merge", "m.tvf", "a.tvf", "b.tvf", "--json");
        Assert.Equal(ExitCode.CheckFailed, run.Exit);
        Assert.Equal("legacy-map-policy", run.Json().GetProperty("result").GetProperty("conflicts")[0].Text("kind"));
    }

    [Fact]
    public void Merging_is_deterministic_and_never_writes_an_input()
    {
        using var work = new Workspace();
        CliHarness.Save(work, "base.tvf", MappedBase());
        CliHarness.Save(work, "accents.tvf", SyntheticProduction.Accents());
        Assert.Equal(0, CliHarness.Run(work.Root, "--merge", "m1.tvf", "base.tvf", "accents.tvf", "--conflicts", "keep").Exit);
        Assert.Equal(0, CliHarness.Run(work.Root, "--merge", "m2.tvf", "base.tvf", "accents.tvf", "--conflicts", "keep").Exit);
        Assert.Equal(CliHarness.Sha256(work.At("m1.tvf")), CliHarness.Sha256(work.At("m2.tvf")));
        string before = CliHarness.Sha256(work.At("base.tvf"));
        CliRun self = CliHarness.Run(work.Root, "--merge", "base.tvf", "base.tvf", "accents.tvf", "--conflicts", "keep", "--overwrite", "--json");
        Assert.Equal(ExitCode.Failed, self.Exit);
        Assert.Equal("output-is-input", self.Json().GetProperty("errors")[0].Text("code"));
        Assert.Equal(before, CliHarness.Sha256(work.At("base.tvf")));
    }

    // ── Comparison ───────────────────────────────────────────────────────────

    [Fact]
    public void Comparison_follows_mappings_not_glyph_numbers()
    {
        TvfFont a = FontEdits.MapScalar(FontEdits.MapScalar(Synthetic.Font(count: 4), 0x41, 0), 0x42, 1);
        // The same A under another ID, a changed B, a new C and a different numbering of everything.
        TvfFont b = FontEdits.New(8, 8, 7, 3, "Synthetic");
        b = FontEdits.SetGlyph(b, 2, a.Glyphs[0]);
        b = FontEdits.SetGlyph(b, 0, a.Glyphs[3]);
        b = FontEdits.MapScalar(FontEdits.MapScalar(FontEdits.MapScalar(b, 0x41, 2), 0x42, 0), 0x43, 1);
        FontDiff diff = FontDiff.Compare(a, b);
        Assert.Equal([DiffState.SameBitmapOtherId, DiffState.Changed, DiffState.Added], diff.Unicode.Select(e => e.State));
        Assert.False(diff.Identical);
        Assert.True(FontDiff.Compare(a, a).Identical);

        using var work = new Workspace();
        CliHarness.Save(work, "a.tvf", a);
        CliHarness.Save(work, "b.tvf", b);
        CliRun run = CliHarness.Run(work.Root, "--compare", "a.tvf", "b.tvf", "--json");
        Assert.Equal(0, run.Exit);
        JsonElement unicode = run.Json().GetProperty("result").GetProperty("unicode");
        Assert.Equal((1, 1, 1), (unicode.Int("sameBitmapOtherId"), unicode.Int("changed"), unicode.Int("added")));
        Assert.Equal(run.Out, CliHarness.Run(work.Root, "--compare", "a.tvf", "b.tvf", "--json").Out);
        Assert.Equal(ExitCode.CheckFailed, CliHarness.Run(work.Root, "--compare", "a.tvf", "b.tvf", "--fail-on-difference").Exit);
        Assert.Equal(0, CliHarness.Run(work.Root, "--compare", "a.tvf", "a.tvf", "--fail-on-difference").Exit);
    }

    /// <summary>The sample's base font after its mapping profile, as the batch makes it.</summary>
    internal static TvfFont MappedBase()
    {
        TvfFont font = Import.BitmapImport.Import(Import.ImportProfile.Find("rows")!, SyntheticProduction.BaseRows(),
            new Import.ImportShape(8, 8, 40, 7), "base.bin");
        Mapping.MappingProfile profile = Mapping.MappingProfileReader.ReadFile(Path.Combine(SyntheticProduction.Folder, "base-layout.tvmap.json"));
        return Mapping.MappingApplication.Apply(font, profile, new Mapping.MappingOptions(Aliases: true)).Font;
    }
}
