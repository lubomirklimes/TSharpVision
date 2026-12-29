using System.Text.Json;
using TSharpVision.FontDesigner.Cli;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Tests.Cli;

/// <summary>The batch manifest: its format, its order, its safety rules and the synthetic production sample.</summary>
public sealed class BatchTests
{
    private static string Manifest(Workspace work, string json, string name = "job.batch.json") => Text(work, name, json);

    private static string Text(Workspace work, string name, string text) => work.File(name, System.Text.Encoding.UTF8.GetBytes(text));

    private static CliRun Batch(Workspace work, params string[] extra) =>
        CliHarness.Run(work.Root, ["--batch", "job.batch.json", .. extra]);

    // ── The sample ───────────────────────────────────────────────────────────

    [Fact]
    public void The_production_sample_runs_and_reports_every_step()
    {
        using var work = new Workspace();
        string folder = CliHarness.CopyProduction(work);
        CliRun run = CliHarness.Run(folder, "--batch", "production.batch.json", "--json");
        Assert.Equal(0, run.Exit);
        JsonElement report = run.Json();
        Assert.Equal(("batch", "ok"), (report.Text("operation"), report.Text("status")));
        JsonElement result = report.GetProperty("result");
        Assert.Equal((10, 10), (result.Int("stepsTotal"), result.Int("stepsRun")));
        Assert.Equal(["import", "map", "edit", "save", "open", "merge", "validate", "coverage", "compare", "save"],
            result.GetProperty("steps").EnumerateArray().Select(s => s.Text("op")));
        Assert.Equal("reported", result.GetProperty("steps")[8].Text("status")); // base and merged differ, which is only reported

        TvfFont merged = TvfFont.Load(Path.Combine(folder, "out", "merged.tvf"));
        Assert.Equal("Synthetic Production", merged.Metadata.Family);
        Assert.Equal(SyntheticProduction.BaseGlyphs + 7, merged.Glyphs.Count);
        Assert.Equal(merged.Unicode[0x00B7], merged.Unicode[0x2219]); // alias from the profile
        Assert.Equal(merged.Unicode[0x00B7], merged.Unicode[0x22C5]); // alias from the second font
        Assert.True(merged.LegacyMaps.ContainsKey("raw") && merged.LegacyMaps.ContainsKey("extra"));

        // The report on stdout is the one the manifest asked for, and lists each file read once.
        Assert.Equal(run.Out, File.ReadAllText(Path.Combine(folder, "out", "report.json")));
        string[] inputs = [.. report.GetProperty("inputs").EnumerateArray().Select(i => $"{i.Text("role")} {i.Text("path")}")];
        Assert.Equal(inputs.Distinct(), inputs);
        Assert.Equal(["out/base.tvf", "out/merged.tvf", "out/merged.provenance.json"],
            report.GetProperty("outputs").EnumerateArray().Select(o => o.Text("path")));
    }

    [Fact]
    public void The_provenance_sidecar_tells_imported_copied_and_aliased_entries_apart()
    {
        using var work = new Workspace();
        string folder = CliHarness.CopyProduction(work);
        Assert.Equal(0, CliHarness.Run(folder, "--batch", "production.batch.json").Exit);
        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(folder, "out", "merged.provenance.json")));
        JsonElement root = document.RootElement;
        Assert.Equal(("tsharpvision-font-provenance", 1), (root.Text("format"), root.Int("version")));
        Assert.Equal(CliHarness.Sha256(Path.Combine(folder, "out", "merged.tvf")), root.GetProperty("font").Text("sha256"));

        JsonElement[] glyphs = [.. root.GetProperty("glyphs").EnumerateArray()];
        Assert.Equal(SyntheticProduction.BaseGlyphs + 7, glyphs.Length);
        Assert.All(glyphs.Take(SyntheticProduction.BaseGlyphs), g => Assert.Equal("base.bin", g.Text("input")));
        Assert.All(glyphs.Skip(SyntheticProduction.BaseGlyphs), g => Assert.Equal(("imported", "accents"), (g.Text("origin"), g.Text("input"))));

        JsonElement[] unicode = [.. root.GetProperty("unicode").EnumerateArray()];
        JsonElement Entry(string scalar) => unicode.Single(e => e.Text("scalar") == scalar);
        Assert.Equal(("profile", "declared"), (Entry("U+0041").Text("origin"), Entry("U+0041").Text("confidence")));
        Assert.Equal("alias", Entry("U+2219").Text("origin"));
        Assert.Equal("merged", Entry("U+00C1").Text("origin"));
        Assert.Equal("alias", Entry("U+22C5").Text("origin"));
    }

    [Fact]
    public void An_incompatible_font_stops_the_batch_and_nothing_is_written()
    {
        using var work = new Workspace();
        string folder = CliHarness.CopyProduction(work);
        CliRun run = CliHarness.Run(folder, "--batch", "incompatible.batch.json", "--json");
        Assert.Equal(ExitCode.CheckFailed, run.Exit);
        JsonElement report = run.Json();
        Assert.Equal("check-failed", report.Text("status"));
        Assert.Equal("incompatible-cell", report.GetProperty("errors")[0].Text("code"));
        Assert.Equal(3, report.GetProperty("result").Int("stepsRun"));
        Assert.Empty(report.GetProperty("outputs").EnumerateArray());
        Assert.False(Directory.Exists(Path.Combine(folder, "out")));
        Assert.Contains("incompatible-cell", run.Err); // the conflicts are listed on stderr

        CliRun text = CliHarness.Run(folder, "--batch", "incompatible.batch.json");
        Assert.Equal(ExitCode.CheckFailed, text.Exit);
        Assert.Contains("nothing was written", text.Out);
    }

    // ── The manifest ─────────────────────────────────────────────────────────

    [Theory]
    [InlineData("""{ "format": "tsharpvision-font-batch", "version": 2, "steps": [] }""", "version 2 is not supported")]
    [InlineData("""{ "format": "other", "version": 1, "steps": [] }""", "format")]
    [InlineData("""{ "format": "tsharpvision-font-batch", "version": 1, "steps": [] }""", "steps")]
    [InlineData("""{ "format": "tsharpvision-font-batch", "version": 1, "steps": [ { "op": "run", "command": "x" } ] }""", "run")]
    [InlineData("""{ "format": "tsharpvision-font-batch", "version": 1, "extra": 1, "steps": [ { "op": "open", "name": "a", "input": "a.tvf" } ] }""", "extra")]
    [InlineData("""{ "format": "tsharpvision-font-batch", "version": 1, "steps": [ { "op": "open", "name": "a", "input": "a.tvf", "mode": "x" } ] }""", "mode")]
    [InlineData("""{ "format": "tsharpvision-font-batch", "version": 1, "steps": [ { "op": "save", "font": "a", "output": "b.tvf" } ] }""", "a")]
    [InlineData("""{ "format": "tsharpvision-font-batch", "version": 1, "steps": [ { "op": "open", "name": "A B", "input": "a.tvf" } ] }""", "A B")]
    [InlineData("""{ "format": "tsharpvision-font-batch", "version": 1, "steps": [ { "op": "open", "name": "a", "input": "a.tvf" }, { "op": "open", "name": "a", "input": "a.tvf" } ] }""", "a")]
    [InlineData("""{ "format": "tsharpvision-font-batch", "version": 1, "steps": [ { "op": "open", "name": "a", "input": "a.tvf" }, { "op": "save", "font": "a", "output": "o.tvf" }, { "op": "save", "font": "a", "output": "o.tvf" } ] }""", "o.tvf")]
    [InlineData("""{ "format": "tsharpvision-font-batch", "version": 1, "steps": [ { "op": "open", "name": "a", "input": "a.tvf" }, { "op": "save", "font": "a", "output": "o.txt" } ] }""", ".tvf")]
    [InlineData("""{ "format": "tsharpvision-font-batch", "version": 1, "steps": [ """, "")]
    public void A_malformed_manifest_is_a_usage_error_before_any_step(string json, string mentioned)
    {
        using var work = new Workspace();
        CliHarness.Save(work, "a.tvf", Synthetic.Font());
        Manifest(work, json);
        CliRun run = Batch(work);
        Assert.Equal(ExitCode.Usage, run.Exit);
        Assert.Contains(mentioned, run.Err);
        Assert.Equal("", run.Out);
        Assert.False(File.Exists(work.At("o.tvf")) || File.Exists(work.At("b.tvf")));
    }

    [Fact]
    public void A_missing_manifest_is_a_usage_error()
    {
        using var work = new Workspace();
        CliRun run = CliHarness.Run(work.Root, "--batch", "none.batch.json", "--json");
        Assert.Equal(ExitCode.Usage, run.Exit);
        JsonElement report = run.Json();
        Assert.Equal(("usage-error", 2), (report.Text("status"), report.Int("exitCode")));
        Assert.Equal("invalid-manifest", report.GetProperty("errors")[0].Text("code"));
    }

    [Fact]
    public void Paths_are_relative_to_the_manifest_and_not_to_the_working_directory()
    {
        using var work = new Workspace();
        Directory.CreateDirectory(work.At("job"));
        CliHarness.Save(work, "job/a.tvf", Synthetic.Font());
        Text(work, "job/job.batch.json", """
            { "format": "tsharpvision-font-batch", "version": 1, "steps": [
              { "op": "open", "name": "a", "input": "a.tvf" },
              { "op": "save", "font": "a", "output": "copy/a.tvf" } ] }
            """);
        Assert.Equal(0, CliHarness.Run(work.Root, "--batch", "job/job.batch.json").Exit);
        Assert.True(File.Exists(work.At("job/copy/a.tvf")));
        Assert.False(Directory.Exists(work.At("copy")));
    }

    // ── Safety ───────────────────────────────────────────────────────────────

    private const string OpenEditSave = """
        { "format": "tsharpvision-font-batch", "version": 1, "steps": [
          { "op": "open", "name": "a", "input": "a.tvf" },
          { "op": "edit", "font": "a", "family": "Edited" },
          { "op": "save", "font": "a", "output": "out.tvf" } ] }
        """;

    [Fact]
    public void An_existing_output_is_kept_unless_overwriting_is_allowed()
    {
        using var work = new Workspace();
        CliHarness.Save(work, "a.tvf", Synthetic.Font());
        Manifest(work, OpenEditSave);
        work.File("out.tvf", [1, 2, 3]);
        CliRun refused = Batch(work, "--json");
        Assert.Equal(ExitCode.Failed, refused.Exit);
        Assert.Equal("output-exists", refused.Json().GetProperty("errors")[0].Text("code"));
        Assert.Equal([1, 2, 3], File.ReadAllBytes(work.At("out.tvf")));

        Assert.Equal(0, Batch(work, "--overwrite").Exit);
        Assert.Equal("Edited", TvfFont.Load(work.At("out.tvf")).Metadata.Family);
    }

    [Fact]
    public void The_manifest_may_allow_overwriting_itself()
    {
        using var work = new Workspace();
        CliHarness.Save(work, "a.tvf", Synthetic.Font());
        Manifest(work, OpenEditSave.Replace("\"version\": 1,", "\"version\": 1, \"overwrite\": true,"));
        work.File("out.tvf", [1, 2, 3]);
        Assert.Equal(0, Batch(work).Exit);
        Assert.Equal("Edited", TvfFont.Load(work.At("out.tvf")).Metadata.Family);
    }

    [Fact]
    public void A_batch_never_writes_over_its_own_input()
    {
        using var work = new Workspace();
        CliHarness.Save(work, "a.tvf", Synthetic.Font());
        string before = CliHarness.Sha256(work.At("a.tvf"));
        Manifest(work, OpenEditSave.Replace("\"out.tvf\"", "\"a.tvf\""));
        CliRun run = Batch(work, "--overwrite", "--json");
        Assert.Equal(ExitCode.Failed, run.Exit);
        Assert.Equal("output-is-input", run.Json().GetProperty("errors")[0].Text("code"));
        Assert.Equal(before, CliHarness.Sha256(work.At("a.tvf")));
    }

    [Fact]
    public void A_batch_never_writes_over_its_manifest()
    {
        using var work = new Workspace();
        CliHarness.Save(work, "a.tvf", Synthetic.Font());
        string manifest = Manifest(work, OpenEditSave);
        string before = CliHarness.Sha256(manifest);
        CliRun run = Batch(work, "--report", "job.batch.json", "--overwrite");
        Assert.Equal(ExitCode.Failed, run.Exit);
        Assert.Equal(before, CliHarness.Sha256(manifest));
        Assert.False(File.Exists(work.At("out.tvf"))); // checked before any font was written
    }

    [Fact]
    public void One_file_named_two_ways_is_one_output()
    {
        using var work = new Workspace();
        CliHarness.Save(work, "a.tvf", Synthetic.Font());
        Manifest(work, """
            { "format": "tsharpvision-font-batch", "version": 1, "steps": [
              { "op": "open", "name": "a", "input": "a.tvf" },
              { "op": "save", "font": "a", "output": "o.tvf" },
              { "op": "save", "font": "a", "output": "./o.tvf" } ] }
            """);
        CliRun run = Batch(work);
        Assert.Equal(ExitCode.Usage, run.Exit);
        Assert.Contains("written twice", run.Err);
        Assert.DoesNotContain("1 open", run.Out); // refused before any step
    }

    [Fact]
    public void A_failing_step_leaves_no_output_of_earlier_steps()
    {
        using var work = new Workspace();
        CliHarness.Save(work, "a.tvf", Synthetic.Font());
        Manifest(work, """
            { "format": "tsharpvision-font-batch", "version": 1, "steps": [
              { "op": "open", "name": "a", "input": "a.tvf" },
              { "op": "save", "font": "a", "output": "first.tvf" },
              { "op": "open", "name": "b", "input": "missing.tvf" },
              { "op": "save", "font": "b", "output": "second.tvf" } ] }
            """);
        CliRun run = Batch(work, "--json");
        Assert.Equal(ExitCode.Failed, run.Exit);
        JsonElement report = run.Json();
        Assert.Equal("missing", report.GetProperty("errors")[0].Text("code"));
        Assert.Equal(3, report.GetProperty("result").Int("stepsRun"));
        Assert.Equal("failed", report.GetProperty("result").GetProperty("steps")[2].Text("status"));
        Assert.False(File.Exists(work.At("first.tvf")));
        Assert.Empty(Directory.EnumerateFiles(work.Root, "*.tmp", SearchOption.AllDirectories));
    }

    [Fact]
    public void A_check_stops_the_batch_only_when_the_manifest_says_so()
    {
        using var work = new Workspace();
        CliHarness.Save(work, "a.tvf", Synthetic.Font());
        Text(work, "need.txt", "U+0041 U+2603\n");
        string json = """
            { "format": "tsharpvision-font-batch", "version": 1, "steps": [
              { "op": "open", "name": "a", "input": "a.tvf" },
              { "op": "coverage", "font": "a", "repertoire": "need.txt", "onFailure": "POLICY" },
              { "op": "save", "font": "a", "output": "out.tvf" } ] }
            """;
        Manifest(work, json.Replace("POLICY", "report"));
        CliRun reported = Batch(work, "--json");
        Assert.Equal(0, reported.Exit);
        Assert.Equal("check-failed", reported.Json().GetProperty("warnings")[0].Text("code"));
        Assert.True(File.Exists(work.At("out.tvf")));

        File.Delete(work.At("out.tvf"));
        Manifest(work, json.Replace("POLICY", "fail"));
        CliRun failed = Batch(work, "--json");
        Assert.Equal(ExitCode.CheckFailed, failed.Exit);
        Assert.False(File.Exists(work.At("out.tvf")));
    }

    [Fact]
    public void A_report_file_is_written_even_when_the_batch_fails()
    {
        using var work = new Workspace();
        Manifest(work, """
            { "format": "tsharpvision-font-batch", "version": 1, "report": "logs/report.json", "steps": [
              { "op": "open", "name": "a", "input": "missing.tvf" } ] }
            """);
        Assert.Equal(ExitCode.Failed, Batch(work).Exit);
        using JsonDocument report = JsonDocument.Parse(File.ReadAllBytes(work.At("logs/report.json")));
        Assert.Equal("failed", report.RootElement.Text("status"));
    }

    [Fact]
    public void Timings_go_to_stderr_and_never_into_the_report()
    {
        using var work = new Workspace();
        CliHarness.Save(work, "a.tvf", Synthetic.Font());
        Manifest(work, OpenEditSave);
        CliRun run = Batch(work, "--json", "--timings");
        Assert.Equal(0, run.Exit);
        Assert.Contains("timing: step 1 open", run.Err);
        Assert.DoesNotContain("timing", run.Out);
        Assert.DoesNotContain(" ms", run.Out);
    }
}
