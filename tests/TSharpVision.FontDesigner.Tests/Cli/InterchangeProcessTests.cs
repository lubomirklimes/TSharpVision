using System.Text.Json;

namespace TSharpVision.FontDesigner.Tests.Cli;

/// <summary>The interchange sample (Samples/Interop) as separate processes in separate folders.</summary>
public sealed class InterchangeProcessTests
{
    private static string Folder => Path.Combine(CliHarness.ToolFolder, "Samples", "Interop");

    /// <summary>The sample and the font it reads, in a folder of their own.</summary>
    private static string Copy(Workspace work, string name)
    {
        string root = Directory.CreateDirectory(work.At(name)).FullName;
        File.Copy(Synthetic.Sample, Path.Combine(root, "tsharpvision-sample.tvf"));
        string target = Directory.CreateDirectory(Path.Combine(root, "Interop")).FullName;
        foreach (string file in Directory.EnumerateFiles(Folder)) File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
        return target;
    }

    private static Dictionary<string, string> Hashes(string folder) =>
        Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Where(f => !f.EndsWith(".batch.json", StringComparison.Ordinal))
            .ToDictionary(f => Path.GetRelativePath(folder, f).Replace('\\', '/'), CliHarness.Sha256);

    [Fact]
    public void The_interchange_sample_round_trips_and_is_reproducible_across_processes_and_folders()
    {
        using var work = new Workspace();
        var runs = new List<Dictionary<string, string>>();
        foreach (string name in new[] { "first", "second folder" })
        {
            string folder = Copy(work, name);
            CliRun export = CliHarness.RunProcess(folder, "--batch", "interop.export.batch.json", "--json");
            Assert.True(export.Exit == 0, export.Err);
            CliRun reimport = CliHarness.RunProcess(folder, "--batch", "interop.reimport.batch.json", "--json");
            Assert.True(reimport.Exit == 0, reimport.Err);

            using JsonDocument report = JsonDocument.Parse(reimport.Out);
            JsonElement[] steps = [.. report.RootElement.GetProperty("result").GetProperty("steps").EnumerateArray()];
            // RAW and atlas with their sidecars are lossless and identical to the source.
            foreach (int step in new[] { 2, 3 })
                Assert.True(steps[step].GetProperty("conversion").GetProperty("lossless").GetBoolean());
            Assert.Equal(["ok", "ok"], steps[6..8].Select(s => s.Text("status")));
            Assert.All(steps[11..14], s => Assert.Equal("ok", s.Text("status"))); // printable ASCII survives every format
            Assert.Equal(export.Out, File.ReadAllText(Path.Combine(folder, "out", "export-report.json")));
            runs.Add(Hashes(folder));
        }
        Assert.Equal(runs[0].Keys.Order(StringComparer.Ordinal), runs[1].Keys.Order(StringComparer.Ordinal));
        foreach ((string file, string hash) in runs[0]) Assert.True(hash == runs[1][file], $"{file} differs between runs");
        Assert.Contains("out/sample.ttf", runs[0].Keys);
        Assert.Contains("back/from-bdf.tvf", runs[0].Keys);
    }
}
