using System.Runtime.CompilerServices;
using System.Text.Json;
using TSharpVision.Constants;
using TSharpVision.Drivers.SDL.Themes;
using TSharpVision.ThemeDesigner.Dialogs;
using TSharpVision.ThemeDesigner.Editing;
using TSharpVision.ThemeDesigner.HelpSystem;

namespace TSharpVision.ThemeDesigner.Tests;

/// <summary>TV20e-8d-3: <c>typography.cellFont</c> through the Designer's own dialog, keys and help.</summary>
public sealed class DesignerCellFontTests
{
    private const string Key = ThemeProperties.CellFontKey;

    private static string OutlineFont([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "Fixtures", "Themes", "fixture-computer", "fixture-computer.ttf"));

    private static string Download(Workspace work, byte[] content)
    {
        string file = Path.Combine(Directory.CreateDirectory(Path.Combine(work.Root, "dl")).FullName, "cells.ttf");
        File.WriteAllBytes(file, content);
        return file;
    }

    private static DesignerHarness Opened(Workspace work, string file) =>
        new(work.Root, () => new RecordingService(Path.Combine(work.Root, "staging")), file, 120, 37);

    private static DesignerHarness OpenDialog(DesignerHarness h) =>
        h.Key(Keys.kbCtrlF).Type(Key).Key(Keys.kbEnter).Key(Keys.kbCtrlPgUp).Key(Keys.kbEnter)
            .Do(() => Assert.IsType<FontDialog>(h.Modal()), "the font dialog");

    private static DesignerHarness Import(DesignerHarness h, string source) =>
        h.ClickButton("Import into theme").Type(source).Key(Keys.kbEnter);

    private static StyledThemeProperty Value(DesignerHarness h) => h.Editor.Session.Document.GetProperty(Key);

    [Fact]
    public void An_import_is_previewed_unsaved_undone_redone_and_written_by_Save_alone()
    {
        using var work = new Workspace();
        string source = Download(work, File.ReadAllBytes(OutlineFont()));
        string file = work.Theme("brand");
        string folder = Path.GetDirectoryName(file)!, before = File.ReadAllText(file);
        using var h = Opened(work, file);
        StyledThemeSnapshot? plain = null;
        h.Key(Keys.kbF9).Do(() => plain = h.App.Live.Window!.View.Theme);
        OpenDialog(h);
        Import(h, source).Key(Keys.kbEnter)
            .Do(() =>
            {
                Assert.Equal(["cells.ttf"], Value(h).Value!.Fonts);
                Assert.Equal("Own", h.Editor.Session.Source(ThemeProperties.Rows.Single(r => r.Key == Key)));
                Assert.False(h.Editor.Session.Document.GetProperty(ThemeProperties.UiFontKey).IsOverridden);
                Assert.NotSame(plain, h.App.Live.Window!.View.Theme); // the preview followed the confirmed dialog
                Assert.Equal([file], Directory.GetFiles(folder));
                Assert.Equal(before, File.ReadAllText(file));
            })
            .Key(Keys.kbCtrlZ)
            .Do(() => Assert.Null(Value(h).Value))
            .Key(Keys.kbCtrlY)
            .Do(() => Assert.Equal(["cells.ttf"], Value(h).Value!.Fonts))
            .Key(Keys.kbF2).ClickButton("OK")
            .Do(() => Assert.False(h.Editor.Session.IsDirty))
            .Alt('X').Run();

        using JsonDocument saved = JsonDocument.Parse(File.ReadAllBytes(file));
        Assert.Equal("cells.ttf", saved.RootElement.GetProperty("typography").GetProperty("cellFont").GetString());
        Assert.Equal(File.ReadAllBytes(source), File.ReadAllBytes(Path.Combine(folder, "cells.ttf")));
    }

    [Fact]
    public void Cancel_after_an_import_leaves_no_value_and_no_file()
    {
        using var work = new Workspace();
        string source = Download(work, File.ReadAllBytes(OutlineFont()));
        string file = work.Theme("brand");
        string before = File.ReadAllText(file);
        using var h = Opened(work, file);
        OpenDialog(h);
        Import(h, source).Key(Keys.kbEsc)
            .Do(() =>
            {
                Assert.Null(Value(h).Value);
                Assert.False(h.Editor.Session.IsDirty);
            })
            .Alt('X').Run();
        Assert.Equal([file], Directory.GetFiles(Path.GetDirectoryName(file)!));
        Assert.Equal(before, File.ReadAllText(file));
    }

    [Fact]
    public void A_damaged_font_is_refused_by_OK_and_changes_nothing()
    {
        using var work = new Workspace();
        string source = Download(work, [0, 1, 0, 0, 0, 0, 0, 0]); // a signature alone
        string file = work.Theme("brand");
        using var h = Opened(work, file);
        OpenDialog(h);
        Import(h, source).Key(Keys.kbEnter)
            .Do(() =>
            {
                Assert.Equal("Error", h.ModalTitle());
                Assert.Contains("damaged", h.Screen());
            })
            .Key(Keys.kbEsc).Key(Keys.kbEsc)
            .Do(() => Assert.False(h.Editor.Session.IsDirty))
            .Alt('X').Run();
    }

    [Fact]
    public void Use_cell_switches_an_inherited_face_off_and_F4_brings_it_back()
    {
        using var work = new Workspace();
        string parent = work.Theme("parent", """ "typography": { "cellFont": "cells.ttf" } """);
        File.Copy(OutlineFont(), Path.Combine(Path.GetDirectoryName(parent)!, "cells.ttf"));
        string file = work.Theme("brand", baseTheme: "parent");
        using var h = Opened(work, file);
        h.Do(() => Assert.Equal(["cells.ttf"], Value(h).Value!.Fonts));
        OpenDialog(h);
        h.ClickButton("Use cell").Key(Keys.kbEnter)
            .Do(() => Assert.Equal(["cell"], Value(h).Value!.Fonts))
            .Key(Keys.kbF4)
            .Do(() =>
            {
                Assert.False(Value(h).IsOverridden);
                Assert.Equal(["cells.ttf"], Value(h).Value!.Fonts);
            })
            .Alt('X').Run();
    }

    [Fact]
    public void Help_finds_the_property_and_the_cell_font_rules()
    {
        using var help = new THelpCollection();
        help.Open(Path.Combine(AppContext.BaseDirectory, "Help", "theme-designer.hlp"));

        string property = Text(help.GetTopic(HelpTopics.ForProperty(Key)));
        foreach (string word in new[] { "Input fields", "memos", "editors", "lists", "tables", "grid", "built-in cell font" })
            Assert.Contains(word, property, StringComparison.OrdinalIgnoreCase);

        string index = Text(help.GetTopic(HelpTopics.Index));
        foreach (string entry in new[] { "Cell font (typography.cellFont)", "Cell fonts", "Glyph fallback in cells" })
            Assert.Contains(entry, index);

        Assert.Contains(help.Search("character set of its own"), found => found.Title.Contains("Cell fonts", StringComparison.Ordinal));
        Assert.Contains(help.Search("cellFont"), found => found.Title.Contains("typography.cellFont", StringComparison.Ordinal));
    }

    private static string Text(THelpTopic topic)
    {
        string text = "";
        for (TParagraph? p = topic.paragraphs; p != null; p = p.next) text += p.Text;
        return text.Replace('ÿ', ' ').Replace('\n', ' ');
    }
}
