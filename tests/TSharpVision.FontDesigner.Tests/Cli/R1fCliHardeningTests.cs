using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using TSharpVision.FontDesigner.Cli;
using TSharpVision.FontDesigner.Tests.Formats;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Tests.Cli;

/// <summary>TV20-R1f.2: --help and -- in the parser, invariant diagnostics, --json on malformed inputs, and output safety.</summary>
public sealed class R1fCliHardeningTests
{
    private const string Head = """{ "format": "tsharpvision-font-batch", "version": 1, "steps": [""";

    private static string FontFile(Workspace work, string name = "font.tvf") => CliHarness.Save(work, name, TrueTypeTests.ShapesFont(8, 8, 7));

    private static string Text(Workspace work, string name, string text) => work.File(name, Encoding.UTF8.GetBytes(text));

    private static string BadBdf(Workspace work) => Text(work, "bad.bdf", string.Join("\n",
        "STARTFONT 2.1", "FONTBOUNDINGBOX 5 8 0 -2", "STARTPROPERTIES 2", "FONT_ASCENT 6", "FONT_DESCENT 2", "ENDPROPERTIES",
        "CHARS 1", "STARTCHAR A", "ENCODING -5", "DWIDTH 5 0", "BBX 1 1 0 0", "BITMAP", "80", "ENDCHAR", "ENDFONT") + "\n");

    // -- --help and the end of options

    [Fact]
    public void Help_is_an_option_only_where_an_option_belongs()
    {
        using var work = new Workspace();
        FontFile(work);
        string help = HelpText.For("--export")!;

        // As the value of --family it is a value: the export runs.
        CliRun value = CliHarness.Run(work.Root, "--export", "font.tvf", "ttf", "a.ttf", "--family", "--help");
        Assert.Equal(0, value.Exit);
        Assert.DoesNotContain(help, value.Out);
        Assert.True(File.Exists(work.At("a.ttf")));

        // Where an option belongs it shows the command's help and nothing is written.
        foreach (string[] args in new[] { ["--export", "font.tvf", "ttf", "b.ttf", "--help"], ["--export", "--help"], new[] { "--export", "font.tvf", "--help", "ttf" } })
        {
            CliRun shown = CliHarness.Run(work.Root, args);
            Assert.Equal(0, shown.Exit);
            Assert.Contains(help, shown.Out);
        }
        Assert.False(File.Exists(work.At("b.ttf")));

        // The original import keeps --help after its arguments, before it looks at them.
        CliRun legacy = CliHarness.Run(work.Root, "--import", "no-such-profile", "in.bin", "out.tvf", "--help");
        Assert.Equal(0, legacy.Exit);
        Assert.Contains(HelpText.For("--import")!, legacy.Out);

        // After --, --help is a file name like any other.
        CliRun positional = CliHarness.Run(work.Root, "--inspect", "--", "--help");
        Assert.Equal(1, positional.Exit);
        Assert.DoesNotContain(HelpText.For("--inspect")!, positional.Out);
    }

    [Fact]
    public void A_double_dash_ends_the_options()
    {
        using var work = new Workspace();
        FontFile(work);
        FontFile(work, "--odd.tvf");
        Assert.Equal(0, CliHarness.Run(work.Root, "--inspect", "--", "--odd.tvf").Exit);
        Assert.Equal(0, CliHarness.Run(work.Root, "--inspect", "font.tvf", "--").Exit);
        Assert.Equal(0, CliHarness.Run(work.Root, "--inspect", "--json", "--", "--odd.tvf").Exit);
        // After it, --json is a second positional, not an option.
        CliRun extra = CliHarness.Run(work.Root, "--inspect", "--", "--odd.tvf", "--json");
        Assert.Equal(2, extra.Exit);
        Assert.Contains("one font", extra.Err);
        // Before it, an unknown option is still an error and never a file.
        Assert.Equal(2, CliHarness.Run(work.Root, "--inspect", "--bogus", "--", "font.tvf").Exit);
        // A second -- after the first is an argument.
        Assert.Equal(2, CliHarness.Run(work.Root, "--inspect", "--", "font.tvf", "--").Exit);
    }

    // -- invariant diagnostics and --json

    [Fact]
    public void Diagnostics_are_the_same_under_a_culture_with_another_minus_sign()
    {
        using var work = new Workspace();
        BadBdf(work);
        CultureInfo before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("sv-SE");
        try
        {
            CliRun text = CliHarness.Run(work.Root, "--import", "bdf", "bad.bdf", "out.tvf");
            Assert.Equal(1, text.Exit);
            Assert.Contains("ENCODING -5 is neither", text.Err);
            CliRun json = CliHarness.Run(work.Root, "--import", "bdf", "bad.bdf", "out.tvf", "--json");
            Assert.Equal(1, json.Exit);
            Assert.Contains("ENCODING -5 is neither", json.Json().GetProperty("errors")[0].Text("message"));
            Assert.DoesNotContain('\u2212', text.Err + json.Out + json.Err);
            Assert.Equal("sv-SE", CultureInfo.CurrentCulture.Name); // the command restores the caller's culture
        }
        finally { CultureInfo.CurrentCulture = before; }
    }

    [Fact]
    public void Malformed_inputs_fail_with_one_exit_code_and_only_json_on_stdout()
    {
        using var work = new Workspace();
        FontFile(work);
        BadBdf(work);
        work.File("bad.png", [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H']);
        work.File("bad.psf", [0x72, 0xB5, 0x4A, 0x86, 0, 0]);
        work.File("bad.ttf", Encoding.ASCII.GetBytes("not a font at all"));
        work.File("bad.bin", [1, 2, 3]);
        string[][] commands =
        [
            ["--import", "bdf", "bad.bdf", "out.tvf"],
            ["--import", "atlas", "bad.png", "out.tvf", "--cell", "8x8", "--baseline", "7"],
            ["--import", "psf", "bad.psf", "out.tvf"],
            ["--import", "pixel-ttf", "bad.ttf", "out.tvf"],
            ["--import", "raw", "bad.bin", "out.tvf", "--cell", "8x8", "--baseline", "7"],
            ["--import", "bdf", "missing.bdf", "out.tvf"],
            ["--inspect", "bad.bdf"],
        ];
        foreach (string[] command in commands)
        {
            CliRun run = CliHarness.Run(work.Root, [.. command, "--json"]);
            Assert.True(run.Exit == 1, $"{string.Join(' ', command)}: exit {run.Exit}\n{run.Err}");
            Assert.True(run.Out.StartsWith('{'), $"{string.Join(' ', command)}: stdout '{run.Out}'\n{run.Err}");
            JsonElement report = run.Json(); // stdout is one JSON document and nothing else
            Assert.Equal(1, report.GetProperty("exitCode").GetInt32());
            Assert.NotEmpty(report.GetProperty("errors").EnumerateArray());
            Assert.NotEmpty(run.Err);
            Assert.False(File.Exists(work.At("out.tvf")));
        }

        // A malformed command line is exit 2 with a message, and stdout stays empty rather than half a report.
        CliRun usage = CliHarness.Run(work.Root, "--import", "bdf", "bad.bdf", "out.tvf", "--json", "--bogus");
        Assert.Equal(2, usage.Exit);
        Assert.Equal("", usage.Out);
        Assert.Contains("--bogus", usage.Err);
    }

    // -- output safety

    [Fact]
    public void A_failed_commit_removes_the_folders_it_created()
    {
        using var work = new Workspace();
        FontFile(work);
        Directory.CreateDirectory(work.At("kept"));
        Text(work, "job.json", Head + """
              { "op": "open", "name": "font", "input": "font.tvf" },
              { "op": "export", "font": "font", "format": "ttf", "output": "new/deeper/r1f-a.ttf" },
              { "op": "export", "font": "font", "format": "psf2", "output": "kept/inside/r1f-b.psf" },
              { "op": "export", "font": "font", "format": "bdf", "output": "other/r1f-fail.bdf" }
            ] }
            """);
        OutputFiles.BeforePlace = path =>
        {
            if (path.EndsWith("r1f-fail.bdf", StringComparison.Ordinal)) throw new IOException("injected failure");
        };
        CliRun run;
        try { run = CliHarness.Run(work.Root, "--batch", "job.json", "--json"); }
        finally { OutputFiles.BeforePlace = null; }
        Assert.Equal(1, run.Exit);
        Assert.Equal("write-failed", run.Json().GetProperty("errors")[0].Text("code"));
        Assert.False(Directory.Exists(work.At("new")));
        Assert.False(Directory.Exists(work.At("other")));
        Assert.False(Directory.Exists(work.At(Path.Combine("kept", "inside"))));
        Assert.True(Directory.Exists(work.At("kept"))); // it existed before

        // A folder that is no longer empty stays.
        OutputFiles.BeforePlace = path =>
        {
            if (path.EndsWith("r1f-fail.bdf", StringComparison.Ordinal))
            {
                File.WriteAllText(work.At(Path.Combine("new", "someone-elses.txt")), "x");
                throw new IOException("injected failure");
            }
        };
        try { run = CliHarness.Run(work.Root, "--batch", "job.json"); }
        finally { OutputFiles.BeforePlace = null; }
        Assert.Equal(1, run.Exit);
        Assert.True(File.Exists(work.At(Path.Combine("new", "someone-elses.txt"))));
        Assert.False(Directory.Exists(work.At(Path.Combine("new", "deeper"))));
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateHardLinkW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLinkWindows(string link, string existing, IntPtr security);

    [DllImport("libc", EntryPoint = "link", SetLastError = true)]
    private static extern int LinkUnix(byte[] existing, byte[] link);

    private static byte[] CString(string text) => [.. Encoding.UTF8.GetBytes(text), 0];

    private static bool TryHardLink(string existing, string link)
    {
        try { return OperatingSystem.IsWindows() ? CreateHardLinkWindows(link, existing, IntPtr.Zero) : LinkUnix(CString(existing), CString(link)) == 0; }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { return false; }
    }

    [Fact]
    public void An_output_that_is_a_hard_link_of_an_input_never_changes_the_input()
    {
        using var work = new Workspace();
        string input = FontFile(work);
        string alias = work.At("alias.tvf");
        bool linked = TryHardLink(input, alias);
        Assert.True(linked || !OperatingSystem.IsWindows(), "NTFS has hard links");
        if (!linked) return; // a file system without hard links: nothing to prove here
        string original = CliHarness.Sha256(input);
        Assert.Equal(original, CliHarness.Sha256(alias)); // one file under two names

        // The alias is not recognised as the input (documented), so --overwrite replaces it; the input stays as it was,
        // because the output is a new file renamed into the alias's place, never a write into the shared data.
        CliRun run = CliHarness.Run(work.Root, "--edit", "font.tvf", "alias.tvf", "--family", "Changed", "--overwrite");
        Assert.Equal(0, run.Exit);
        Assert.Equal(original, CliHarness.Sha256(input));
        Assert.NotEqual(original, CliHarness.Sha256(alias));
        Assert.Equal("Changed", TvfFont.Load(alias).Metadata.Family);
        Assert.NotEqual("Changed", TvfFont.Load(input).Metadata.Family);

        // Without --overwrite the existing alias is refused like any existing file.
        Assert.True(TryHardLink(input, work.At("alias2.tvf")));
        Assert.Equal(1, CliHarness.Run(work.Root, "--edit", "font.tvf", "alias2.tvf", "--family", "Changed").Exit);
        Assert.Equal(original, CliHarness.Sha256(input));
    }

    [Fact]
    public void Recipes_repertoires_sidecars_and_manifests_are_never_outputs()
    {
        using var work = new Workspace();
        FontFile(work);
        string art = string.Join(",", Enumerable.Repeat("\"#.#.#.#.\"", 8));
        string recipes = Text(work, "r.json", "{\"format\":\"tsharpvision-glyph-recipes\",\"version\":1,\"recipes\":[{\"id\":\"x\",\"target\":\"U+E000\",\"op\":\"bitmap\",\"art\":[" + art + "]}]}");
        string repertoire = Text(work, "rep.txt", "chars: A\n");
        Assert.Equal(0, CliHarness.Run(work.Root, "--export", "font.tvf", "raw", "f.bin", "--metadata", "f.json").Exit);
        string manifest = Text(work, "job.json", Head + """{ "op": "open", "name": "font", "input": "font.tvf" } ] }""");
        string sidecar = work.At("f.json");
        var cases = new (string File, string[] Args)[]
        {
            (recipes, ["--recipes", "font.tvf", "r.json", "out.tvf", "--report", "r.json", "--overwrite"]),
            (recipes, ["--complete", "font.tvf", "rep.txt", "out.tvf", "--recipes", "r.json", "--report", "r.json", "--overwrite"]),
            (repertoire, ["--coverage", "font.tvf", "rep.txt", "--report", "rep.txt", "--overwrite"]),
            (repertoire, ["--complete", "font.tvf", "rep.txt", "out.tvf", "--report", "rep.txt", "--overwrite"]),
            (sidecar, ["--import", "raw", "f.bin", "out.tvf", "--metadata", "f.json", "--report", "f.json", "--overwrite"]),
            (manifest, ["--batch", "job.json", "--report", "job.json", "--overwrite"]),
        };
        foreach ((string file, string[] args) in cases)
        {
            string before = CliHarness.Sha256(file);
            CliRun run = CliHarness.Run(work.Root, args);
            Assert.True(run.Exit is 1 or 2, $"{string.Join(' ', args)}: exit {run.Exit}");
            Assert.Contains("input", run.Err);
            Assert.Equal(before, CliHarness.Sha256(file));
            Assert.False(File.Exists(work.At("out.tvf")));
        }
    }
}
