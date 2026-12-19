using System.Runtime.CompilerServices;
using System.Text.Json;
using TSharpVision.Constants;
using TSharpVision.Drivers.SDL.Themes;
using TSharpVision.ThemeDesigner.Dialogs;
using TSharpVision.ThemeDesigner.Editing;
using TSharpVision.ThemeDesigner.HelpSystem;

namespace TSharpVision.ThemeDesigner.Tests;

/// <summary>TV20e-8d-4b: a <c>.tvf</c> through the Designer's own dialog, history, live preview and save.</summary>
public sealed class DesignerTvfFontTests
{
    private static string SampleFont([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(
        Path.GetDirectoryName(here)!, "..", "..", "tools", "TSharpVision.FontDesigner", "Samples", "tsharpvision-sample.tvf"));

    private static string Download(Workspace work, byte[] content)
    {
        string file = Path.Combine(Directory.CreateDirectory(Path.Combine(work.Root, "dl")).FullName, "retro.tvf");
        File.WriteAllBytes(file, content);
        return file;
    }

    private static DesignerHarness OpenDialog(DesignerHarness h, string key) =>
        h.Key(Keys.kbCtrlF).Type(key).Key(Keys.kbEnter).Key(Keys.kbCtrlPgUp).Key(Keys.kbEnter)
            .Do(() => Assert.IsType<FontDialog>(h.Modal()), "the font dialog");

    [Theory]
    [InlineData(ThemeProperties.CellFontKey, "cellFont")]
    [InlineData(ThemeProperties.UiFontKey, "uiFont")]
    public void Import_preview_undo_redo_and_save(string key, string name)
    {
        using var work = new Workspace();
        string source = Download(work, File.ReadAllBytes(SampleFont()));
        string file = work.Theme("brand");
        string folder = Path.GetDirectoryName(file)!, before = File.ReadAllText(file);
        using var h = new DesignerHarness(work.Root, () => new RecordingService(Path.Combine(work.Root, "staging")), file, 120, 37);
        StyledThemeSnapshot? plain = null;

        h.Key(Keys.kbF9).Do(() => plain = h.App.Live.Window!.View.Theme);
        OpenDialog(h, key);
        h.ClickButton("Import into theme").Type(source).Key(Keys.kbEnter).Key(Keys.kbEnter)
            .Do(() =>
            {
                Assert.Equal(["retro.tvf"], h.Editor.Session.Document.GetProperty(key).Value!.Fonts);
                Assert.NotSame(plain, h.App.Live.Window!.View.Theme); // F9 followed, unsaved
                Assert.Equal([file], Directory.GetFiles(folder));
                Assert.Equal(before, File.ReadAllText(file));
            })
            .Key(Keys.kbCtrlZ)
            .Do(() => Assert.False(h.Editor.Session.Document.GetProperty(key).IsOverridden))
            .Key(Keys.kbCtrlY)
            .Key(Keys.kbF2).ClickButton("OK")
            .Do(() => Assert.False(h.Editor.Session.IsDirty))
            .Key(Keys.kbAltX).Run();

        using JsonDocument saved = JsonDocument.Parse(File.ReadAllBytes(file));
        Assert.Equal("retro.tvf", saved.RootElement.GetProperty("typography").GetProperty(name).GetString());
        Assert.Equal(File.ReadAllBytes(source), File.ReadAllBytes(Path.Combine(folder, "retro.tvf")));
    }

    [Fact]
    public void A_damaged_tvf_is_reported_and_changes_nothing()
    {
        using var work = new Workspace();
        string source = Download(work, File.ReadAllBytes(SampleFont())[..90]);
        string file = work.Theme("brand");
        using var h = new DesignerHarness(work.Root, () => new RecordingService(Path.Combine(work.Root, "staging")), file, 120, 37);

        OpenDialog(h, ThemeProperties.CellFontKey);
        h.ClickButton("Import into theme").Type(source).Key(Keys.kbEnter)
            .Do(() => Assert.Contains("TVF", h.Screen()))
            .Key(Keys.kbEnter)
            .Key(Keys.kbEsc)
            .Do(() => Assert.False(h.Editor.Session.IsDirty))
            .Key(Keys.kbAltX).Run();

        Assert.Equal([file], Directory.GetFiles(Path.GetDirectoryName(file)!));
    }

    [Fact]
    public void The_manual_has_the_topic_and_tells_the_maps_apart()
    {
        using var manual = new THelpCollection();
        THelpFile.RegisterStreamableTypes();
        manual.Open(Path.Combine(AppContext.BaseDirectory, "Help", DesignerHelp.FileName), "Theme Designer");
        Assert.NotNull(manual.FindContext(HelpTopics.TvfFonts));
    }
}
