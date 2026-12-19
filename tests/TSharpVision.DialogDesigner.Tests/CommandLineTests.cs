using System.Xml.Linq;
using Xunit;

namespace TSharpVision.DialogDesigner.Tests;

/// <summary>The svdlgdsn command line: parsing, --version, --help and the headless --check.</summary>
public sealed class CommandLineTests
{
    [Theory]
    [InlineData(new string[0], "Run", null)]
    [InlineData(new[] { "app.trc" }, "Run", "app.trc")]
    [InlineData(new[] { "--help" }, "Help", null)]
    [InlineData(new[] { "-h" }, "Help", null)]
    [InlineData(new[] { "--version" }, "Version", null)]
    [InlineData(new[] { "--check", "app.trc" }, "Check", "app.trc")]
    [InlineData(new[] { "--check" }, "UsageError", null)]
    [InlineData(new[] { "--bogus" }, "UsageError", null)]
    [InlineData(new[] { "a.trc", "b.trc" }, "UsageError", null)]
    [InlineData(new[] { "--version", "x" }, "UsageError", null)]
    public void Parse_RecognizesEveryForm(string[] args, string action, string script)
    {
        var request = CommandLine.Parse(args);
        Assert.Equal(action, request.Action.ToString());
        Assert.Equal(script, request.Script);
    }

    [Fact]
    public void Usage_NamesTheOfficialCommandOnly()
    {
        Assert.Equal("svdlgdsn", CommandLine.CommandName);
        Assert.Contains("svdlgdsn --check", CommandLine.Usage);
        Assert.DoesNotContain(" dlgdsn", CommandLine.Usage);
    }

    [Fact]
    public void Version_IsTheRepositoryVersion()
    {
        string expected = XDocument.Load(Path.Combine(RepoFiles.Root, "Directory.Build.props"))
            .Descendants("Version").Single().Value;
        Assert.Equal(expected, CommandLine.ToolVersion());
    }

    [Fact]
    public void Assembly_IsTheProductIdentity()
    {
        Assert.Equal("TSharpVision.DialogDesigner", typeof(CommandLine).Assembly.GetName().Name);
        Assert.NotNull(typeof(CommandLine).Assembly.EntryPoint);
    }

    [Fact]
    public void Check_LocalizationScript_IsLosslessAndCompilesByteIdentical()
    {
        using var dir = new TempDir();
        string script = RepoFiles.Full(Path.Combine("resources", "localization", "tsharpvision_en.trc"));
        string output = dir.File("en.tvr");
        var (code, stdout, stderr) = Run(script, output);

        Assert.Equal(0, code);
        Assert.Equal("", stderr);
        Assert.Contains("unchanged text (lossless)", stdout);
        Assert.Contains("preview: sharpvision.intl -> TStringResource", stdout);
        Assert.Equal(File.ReadAllBytes(Path.ChangeExtension(script, ".tvr")), File.ReadAllBytes(output));
    }

    [Fact]
    public void Check_DialogScript_ReadsEveryResourceBack()
    {
        var (code, stdout, _) = Run(RepoFiles.Full(Path.Combine("samples", "TSharpVision.Samples.AotDemo", "Assets", "aotdemo.trc")), null);

        Assert.Equal(0, code);
        Assert.Contains("-> TDialog", stdout);
        Assert.EndsWith("OK" + Environment.NewLine, stdout);
    }

    [Fact]
    public void Check_BrokenOrMissingScript_FailsWithoutOutput()
    {
        using var dir = new TempDir();
        string broken = dir.Write("broken.trc", "resource dialog \"x\" { bounds = }");
        string output = dir.File("broken.tvr");

        Assert.Equal(1, Run(broken, output).Code);
        Assert.False(File.Exists(output));
        Assert.Equal(1, Run(dir.File("missing.trc"), null).Code);
    }

    private static (int Code, string Out, string Err) Run(string script, string output)
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        int code = CommandLine.Check(script, output, stdout, stderr);
        return (code, stdout.ToString(), stderr.ToString());
    }
}
