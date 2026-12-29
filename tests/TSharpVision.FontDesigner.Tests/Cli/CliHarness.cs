using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using TSharpVision.FontDesigner.Mapping;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Tests.Cli;

/// <summary>What one command printed and returned.</summary>
internal sealed record CliRun(int? Exit, string Out, string Err)
{
    public JsonElement Json()
    {
        using JsonDocument document = JsonDocument.Parse(Out);
        return document.RootElement.Clone();
    }
}

/// <summary>Runs the command line in this process, with a working directory of its own, or as a separate process.</summary>
internal static class CliHarness
{
    /// <summary>tools/TSharpVision.FontDesigner, found from the sample font every test project knows.</summary>
    public static string ToolFolder => Path.GetDirectoryName(Path.GetDirectoryName(Synthetic.Sample)!)!;

    /// <summary>The shipped profiles and the invented ones of these tests, beside the test program.</summary>
    public static string BuiltInProfiles => MappingTest.Folder;

    public static CliRun Run(string directory, params string[] args)
    {
        var output = new StringWriter { NewLine = "\n" };
        var error = new StringWriter { NewLine = "\n" };
        int? exit = CommandLine.TryRun(args, output, error, directory, new MappingCatalog { Folder = BuiltInProfiles });
        return new CliRun(exit, output.ToString(), error.ToString());
    }

    /// <summary>The program as its own process, through the dotnet host, in <paramref name="directory"/>.</summary>
    public static CliRun RunProcess(string directory, params string[] args)
    {
        string program = Path.Combine(AppContext.BaseDirectory, "svfd.dll");
        Assert.True(File.Exists(program), $"{program} is not built beside the tests.");
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } host ? host : "dotnet")
        {
            WorkingDirectory = directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            StandardOutputEncoding = new System.Text.UTF8Encoding(false), // what the program writes when redirected
        };
        start.ArgumentList.Add("exec");
        start.ArgumentList.Add(program);
        foreach (string arg in args) start.ArgumentList.Add(arg);
        using Process process = System.Diagnostics.Process.Start(start)!;
        process.StandardInput.Close(); // noninteractive: there is nothing to read
        Task<string> stdout = process.StandardOutput.ReadToEndAsync(), stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(120_000))
        {
            process.Kill(entireProcessTree: true);
            Assert.Fail($"The Font Designer did not exit: {string.Join(' ', args)}");
        }
        return new CliRun(process.ExitCode, stdout.Result, stderr.Result);
    }

    public static string Sha256(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));

    public static string Save(Workspace work, string name, TvfFont font) => work.File(name, font.ToArray());

    /// <summary>The synthetic production sample, copied into a workspace.</summary>
    public static string CopyProduction(Workspace work, string folder = "production")
    {
        string target = work.At(folder);
        Directory.CreateDirectory(target);
        foreach (string file in Directory.EnumerateFiles(SyntheticProduction.Folder))
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
        return target;
    }

    public static string Text(this JsonElement element, string property) => element.GetProperty(property).GetString()!;

    public static int Int(this JsonElement element, string property) => element.GetProperty(property).GetInt32();
}
