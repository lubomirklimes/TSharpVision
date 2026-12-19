namespace TSharpVision.FontDesigner.Tests.Cli;

/// <summary>The construction sample (Samples/Construction) as separate processes in separate folders.</summary>
public sealed class ConstructionProcessTests
{
    private static string Folder => Path.Combine(CliHarness.ToolFolder, "Samples", "Construction");

    private static string Copy(Workspace work, string name)
    {
        string target = Directory.CreateDirectory(work.At(name)).FullName;
        foreach (string file in Directory.EnumerateFiles(Folder, "*", SearchOption.AllDirectories))
        {
            string to = Path.Combine(target, Path.GetRelativePath(Folder, file));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(file, to);
        }
        return target;
    }

    private static Dictionary<string, string> Hashes(string folder) =>
        Directory.EnumerateFiles(Path.Combine(folder, "out"), "*", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(folder, f).Replace('\\', '/'), CliHarness.Sha256);

    [Fact]
    public void The_construction_sample_is_reproducible_across_processes_and_folders()
    {
        using var work = new Workspace();
        var runs = new List<Dictionary<string, string>>();
        foreach (string name in new[] { "first", "second folder" })
        {
            string folder = Copy(work, name);
            CliRun run = CliHarness.RunProcess(folder, "--batch", "construction.batch.json", "--json");
            Assert.True(run.Exit == 0, run.Err);
            Assert.Equal(run.Out, File.ReadAllText(Path.Combine(folder, "out", "construction-report.json")));
            CliRun failure = CliHarness.RunProcess(Path.Combine(folder, "failures"), "--batch", "cyclic-recipe.batch.json");
            Assert.Equal(1, failure.Exit);
            runs.Add(Hashes(folder));
        }
        Assert.Equal(8, runs[0].Count);
        Assert.Equal(runs[0].Keys.Order(StringComparer.Ordinal), runs[1].Keys.Order(StringComparer.Ordinal));
        foreach ((string file, string hash) in runs[0]) Assert.True(hash == runs[1][file], $"{file} differs between runs");
    }
}
