// AotDemo's help and resource loading (samples/TSharpVision.Samples.AotDemo/DemoAssets.cs): a missing, damaged or
// incomplete file is reported with its path instead of starting the application. The compiled files themselves are
// checked by the sample's --smoke run under the JIT and Native AOT.
using TSharpVision.Samples.AotDemo;
using Xunit;

namespace TSharpVision.Tests.Samples;

public sealed class AotDemoAssetsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "tsv-aotdemo-" + Guid.NewGuid().ToString("N"));

    public AotDemoAssetsTests()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "Help"));
        StreamableRegistration.RegisterAll();
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private string ResourcePath => Path.Combine(_dir, DemoAssets.ResourceFileName);
    private string HelpPath => Path.Combine(_dir, "Help", DemoAssets.HelpFileName);

    private void WriteResources(bool withStrings = true, bool withDialog = true)
    {
        var stream = new Fpstream(ResourcePath);
        try
        {
            var file = new TResourceFile(stream);
            if (withStrings)
                file.Put(new TStringResource(new Dictionary<string, string> { ["AotDemo_About"] = "About" }), DemoAssets.StringsKey);
            if (withDialog)
                file.Put(new TDialog(new TRect(0, 0, 40, 10), "Greeting"), DemoAssets.DialogKey);
            file.Flush();
        }
        finally
        {
            stream.Close();
        }
    }

    private static DemoAssetException LoadFails(string directory) =>
        Assert.Throws<DemoAssetException>(() => DemoAssets.Load(directory).Dispose());

    [Fact]
    public void A_missing_resource_file_is_named()
    {
        DemoAssetException ex = LoadFails(_dir);
        Assert.Contains(ResourcePath, ex.Message);
        Assert.Contains("was not found", ex.Message);
    }

    [Fact]
    public void A_file_that_is_not_a_resource_file_is_rejected()
    {
        File.WriteAllBytes(ResourcePath, new byte[512]);
        Assert.Contains("is not a TSharpVision resource file", LoadFails(_dir).Message);
    }

    [Fact]
    public void A_resource_file_without_the_dialog_is_rejected()
    {
        WriteResources(withDialog: false);
        Assert.Contains($"has no dialog \"{DemoAssets.DialogKey}\"", LoadFails(_dir).Message);
    }

    [Fact]
    public void A_resource_file_without_the_string_table_is_rejected()
    {
        WriteResources(withStrings: false);
        Assert.Contains($"has no string table \"{DemoAssets.StringsKey}\"", LoadFails(_dir).Message);
    }

    [Fact]
    public void A_missing_help_file_is_named_after_the_resources_load()
    {
        WriteResources();
        DemoAssetException ex = LoadFails(_dir);
        Assert.Contains(HelpPath, ex.Message);
        Assert.Contains("was not found", ex.Message);
    }

    [Fact]
    public void A_file_that_is_not_a_help_file_is_rejected_and_left_unchanged()
    {
        WriteResources();
        byte[] garbage = Enumerable.Range(0, 300).Select(i => (byte)(i * 7)).ToArray();
        File.WriteAllBytes(HelpPath, garbage);
        Assert.Contains("is not a TSharpVision help file", LoadFails(_dir).Message);
        Assert.Equal(garbage, File.ReadAllBytes(HelpPath));
    }
}
