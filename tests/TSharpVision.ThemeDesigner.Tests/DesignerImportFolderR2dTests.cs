using TSharpVision.Constants;
using TSharpVision.ThemeDesigner.Dialogs;
using TSharpVision.ThemeDesigner.Editing;
using static TSharpVision.ThemeDesigner.Tests.ColourScript;

namespace TSharpVision.ThemeDesigner.Tests;

/// <summary>TV20-R2d: the folder that the font and logo import dialogs start in, through real events.</summary>
public sealed class DesignerImportFolderR2dTests
{
    private const string Import = "Import into theme";
    private static readonly byte[] s_font = [0, 1, 0, 0, 7, 0, 0, 0];

    // The smallest file the importer takes: 1 x 1, 8-bit RGB. Its picture is never drawn here.
    private static readonly byte[] s_png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAIAAACQd1PeAAAADElEQVR4nGP4z8AAAAMBAQDJ/pLvAAAAAElFTkSuQmCC");

    private static string Folder(Workspace work, params string[] parts) =>
        Directory.CreateDirectory(Path.Combine([work.Root, .. parts])).FullName;

    private static string Started(DesignerHarness h) =>
        Path.TrimEndingDirectorySeparator(Assert.IsType<TFileDialog>(h.Modal()).Directory);

    private static DesignerHarness OpenRow(DesignerHarness h, bool logo)
    {
        Select(h, logo ? ThemeProperties.LogoPathKey : ThemeProperties.UiFontKey).Key(Keys.kbEnter);
        return h.Do(() => Assert.True(logo ? h.Modal() is LogoDialog : h.Modal() is FontDialog));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void It_starts_in_the_themes_folder_then_where_the_last_import_came_from(bool logo)
    {
        using var work = new Workspace();
        string file = work.Theme("brand"), downloads = Folder(work, "dl"), refused = Folder(work, "refused");
        string name = logo ? "a.png" : "a.ttf";
        File.WriteAllBytes(Path.Combine(downloads, name), logo ? s_png : s_font);
        File.WriteAllText(Path.Combine(refused, name), "neither");
        using var h = new DesignerHarness(work.Root, openPath: file);
        OpenRow(h, logo);
        h.ClickButton(Import)
            .Do(() => Assert.Equal(Path.GetDirectoryName(file), Started(h)))
            .Key(Keys.kbEsc)
            // A file that is refused is no import, and neither is Cancel.
            .ClickButton(Import).Type(Path.Combine(refused, name)).Key(Keys.kbEnter)
            .Do(() => Assert.Equal("Error", h.ModalTitle())).Key(Keys.kbEsc)
            .ClickButton(Import)
            .Do(() => Assert.Equal(Path.GetDirectoryName(file), Started(h)))
            .Type(Path.Combine(downloads, name)).Key(Keys.kbEnter)
            .ClickButton(Import)
            .Do(() => Assert.Equal(downloads, Started(h)))
            .Type(name).Key(Keys.kbEnter) // a plain name is one of that folder
            .Do(() => Assert.NotEqual("Error", h.ModalTitle()))
            .Do(() => Directory.Delete(downloads, true))
            .ClickButton(Import)
            .Do(() => Assert.Equal(Path.GetDirectoryName(file), Started(h))) // gone: passed over
            .Key(Keys.kbEsc).Key(Keys.kbEsc)
            .Do(() => Assert.False(h.Editor.Session.IsDirty))
            .Alt('X').Run();
    }

    [Fact]
    public void Fonts_and_logos_have_a_folder_each_which_outlives_the_theme()
    {
        using var work = new Workspace();
        string first = work.Theme("first"), second = work.Theme("second");
        string fonts = Folder(work, "my fonts");
        File.WriteAllBytes(Path.Combine(fonts, "a.ttf"), s_font);
        using var h = new DesignerHarness(work.Root, openPath: first);
        OpenRow(h, logo: false);
        h.ClickButton(Import).Type(Path.Combine(fonts, "a.ttf")).Key(Keys.kbEnter).Key(Keys.kbEsc);
        OpenRow(h, logo: true);
        h.ClickButton(Import).Do(() => Assert.Equal(Path.GetDirectoryName(first), Started(h))).Key(Keys.kbEsc).Key(Keys.kbEsc)
            .Key(Keys.kbF3).Type(second).Key(Keys.kbEnter)
            .Do(() => Assert.Equal("second", h.Editor.Session.Document.Id));
        OpenRow(h, logo: true);
        h.ClickButton(Import).Do(() => Assert.Equal(Path.GetDirectoryName(second), Started(h))).Key(Keys.kbEsc).Key(Keys.kbEsc);
        OpenRow(h, logo: false);
        h.ClickButton(Import).Do(() => Assert.Equal(fonts, Started(h))).Key(Keys.kbEsc).Key(Keys.kbEsc)
            .Alt('X').Run();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_theme_without_a_folder_leaves_the_start_to_the_file_dialog(bool logo)
    {
        using var work = new Workspace();
        using var h = new DesignerHarness(work.Root);
        h.Key(Keys.kbEnter).Type("fresh").Key(Keys.kbTab).Type("Fresh").Key(Keys.kbEnter);
        OpenRow(h, logo);
        h.ClickButton(Import)
            .Do(() => Assert.Equal(Path.TrimEndingDirectorySeparator(Directory.GetCurrentDirectory()), Started(h)))
            .Key(Keys.kbEsc).Key(Keys.kbEsc).Alt('X').Type("d").Run();
    }
}
