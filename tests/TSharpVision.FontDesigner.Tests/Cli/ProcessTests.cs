using System.Text.Json;
using TSharpVision.FontDesigner.Cli;
using TSharpVision.FontDesigner.Editing;

namespace TSharpVision.FontDesigner.Tests.Cli;

/// <summary>
/// The program as its own process: the exit code the shell sees, the two streams, and output that is the same byte for
/// byte when the same batch runs again in another process and another folder.
/// </summary>
public sealed class ProcessTests
{
    private static readonly string[] s_outputs = ["out/base.tvf", "out/merged.tvf", "out/merged.provenance.json", "out/report.json"];

    [Fact]
    public void The_production_batch_is_byte_identical_across_processes_and_folders()
    {
        using var work = new Workspace();
        string first = CliHarness.CopyProduction(work, "first");
        string second = CliHarness.CopyProduction(work, Path.Combine("elsewhere", "second"));

        CliRun one = CliHarness.RunProcess(first, "--batch", "production.batch.json", "--json");
        CliRun two = CliHarness.RunProcess(second, "--batch", "production.batch.json", "--json");
        Assert.True(one.Exit == 0, one.Err);
        Assert.True(two.Exit == 0, two.Err);
        Assert.Equal(one.Out, two.Out);
        foreach (string output in s_outputs)
            Assert.Equal(File.ReadAllBytes(Path.Combine(first, output)), File.ReadAllBytes(Path.Combine(second, output)));

        // Nothing machine- or time-dependent leaks into what is written.
        string report = File.ReadAllText(Path.Combine(first, "out", "report.json"));
        Assert.DoesNotContain(work.Root.Replace('\\', '/'), report.Replace("\\\\", "/"));
        Assert.DoesNotContain(Environment.MachineName, report);
        Assert.DoesNotContain(DateTime.UtcNow.Year.ToString(System.Globalization.CultureInfo.InvariantCulture) + "-", report);
    }

    [Fact]
    public void Json_mode_keeps_stdout_to_the_report_and_puts_warnings_on_stderr()
    {
        using var work = new Workspace();
        string folder = CliHarness.CopyProduction(work);
        CliRun run = CliHarness.RunProcess(folder, "--batch", "production.batch.json", "--json");
        Assert.Equal(0, run.Exit);
        using (JsonDocument.Parse(run.Out)) { } // all of stdout is one JSON document
        Assert.StartsWith("{", run.Out);
        Assert.EndsWith("}\n", run.Out);
        Assert.Contains("warning:", run.Err);
    }

    [Fact]
    public void The_incompatible_batch_fails_with_exit_code_3_and_writes_nothing()
    {
        using var work = new Workspace();
        string folder = CliHarness.CopyProduction(work);
        CliRun run = CliHarness.RunProcess(folder, "--batch", "incompatible.batch.json");
        Assert.Equal(ExitCode.CheckFailed, run.Exit);
        Assert.Contains("incompatible-cell", run.Err);
        Assert.False(Directory.Exists(Path.Combine(folder, "out")));
    }

    [Fact]
    public void Redirected_json_is_utf8_whatever_the_console_code_page()
    {
        using var work = new Workspace();
        CliHarness.Save(work, "a.tvf", FontEdits.SetMetadata(Synthetic.Font(), Synthetic.Font().Metadata with { Family = "Čapek Ž" }));
        CliRun run = CliHarness.RunProcess(work.Root, "--inspect", "a.tvf", "--json"); // the harness reads stdout as UTF-8
        Assert.Equal(0, run.Exit);
        Assert.Equal("Čapek Ž", run.Json().GetProperty("result").GetProperty("font").GetProperty("metadata").Text("family"));
    }

    [Fact]
    public void Usage_errors_and_help_never_open_the_editor()
    {
        using var work = new Workspace();
        CliRun help = CliHarness.RunProcess(work.Root, "--help", "merge");
        Assert.Equal(0, help.Exit);
        Assert.Contains("--merge", help.Out);
        CliRun version = CliHarness.RunProcess(work.Root, "--version");
        Assert.Equal(0, version.Exit);
        Assert.Matches(@"^TSharpVision FontDesigner \d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?\r?\n$", version.Out);
        CliRun bogus = CliHarness.RunProcess(work.Root, "--bogus");
        Assert.Equal(ExitCode.Usage, bogus.Exit);
        Assert.Equal("", bogus.Out);
        Assert.NotEqual("", bogus.Err);
    }

    [Fact]
    public void The_original_inspect_command_prints_what_it_always_did()
    {
        using var work = new Workspace();
        File.Copy(Synthetic.Sample, work.At("sample.tvf"));
        CliRun inProcess = CliHarness.Run(work.Root, "--inspect", "sample.tvf");
        CliRun process = CliHarness.RunProcess(work.Root, "--inspect", "sample.tvf");
        Assert.Equal(0, process.Exit);
        Assert.Equal(inProcess.Out, process.Out.Replace("\r\n", "\n"));
    }
}
