using System.Text.Json;
using TSharpVision.Constants;
using TSharpVision.ThemeDesigner.Dialogs;
using TSharpVision.ThemeDesigner.Editing;

namespace TSharpVision.ThemeDesigner.Tests;

/// <summary>TV20e-8b-2: Import into theme through real events, the file dialog included.</summary>
public sealed class DesignerFontImportTests
{
    private const string Absent = "system:tsv-no-such-font.ttf";
    private const string Button = "Import into theme";
    private const string Picker = "Import font into theme";

    private static string Source(Workspace work, string name, byte tag = 0)
    {
        string folder = Directory.CreateDirectory(Path.Combine(work.Root, "dl")).FullName;
        string file = Path.Combine(folder, name);
        File.WriteAllBytes(file, [0, 1, 0, 0, tag, 0, 0, 0]);
        return file;
    }

    private static DesignerHarness OpenFonts(DesignerHarness h, string key = ThemeProperties.UiFontKey) =>
        h.Key(Keys.kbCtrlF).Type(key).Key(Keys.kbEnter).Key(Keys.kbCtrlPgUp).Key(Keys.kbEnter)
            .Do(() => Assert.IsType<FontDialog>(h.Modal()), "the font dialog");

    private static DesignerHarness Import(DesignerHarness h, string file) =>
        h.ClickButton(Button).Do(() => Assert.Equal(Picker, h.ModalTitle()), "the file dialog").Type(file).Key(Keys.kbEnter);

    private static string[] Rows(DesignerHarness h) =>
        ((FontDialog)h.Modal()!).Slots.Select(s => s.Data).Where(text => text.Length > 0).ToArray();

    private static string[] SavedFonts(string file)
    {
        using JsonDocument json = JsonDocument.Parse(File.ReadAllBytes(file));
        JsonElement font = json.RootElement.GetProperty("typography").GetProperty("uiFont");
        return font.ValueKind == JsonValueKind.Array
            ? font.EnumerateArray().Select(e => e.GetString()!).ToArray()
            : [font.GetString()!];
    }

    [Theory]
    [InlineData(80, 25)]
    [InlineData(120, 37)]
    public void Import_fills_the_row_and_Save_copies_the_file(int columns, int rows)
    {
        using var work = new Workspace();
        string source = Source(work, "Pixel.ttf");
        string file = work.Theme("brand");
        string folder = Path.GetDirectoryName(file)!;
        using var h = new DesignerHarness(work.Root, openPath: file, columns: (ushort)columns, rows: (ushort)rows);
        OpenFonts(h);
        Import(h, source)
            .Do(() => Assert.Equal(["Pixel.ttf"], Rows(h)))
            .Do(() => Assert.False(h.Editor.Session.IsDirty))            // a choice in the dialog, not an edit yet
            .Key(Keys.kbEnter)
            .Do(() => Assert.True(h.Editor.Session.IsDirty))
            .Do(() => Assert.Equal([file], Directory.GetFiles(folder))) // nothing before Save
            .Key(Keys.kbF2).ClickButton("OK")
            .Do(() => Assert.False(h.Editor.Session.IsDirty))
            .Alt('X').Run();
        Assert.Equal(["Pixel.ttf"], SavedFonts(file));
        Assert.Equal(File.ReadAllBytes(source), File.ReadAllBytes(Path.Combine(folder, "Pixel.ttf")));
    }

    [Fact]
    public void A_new_theme_imports_before_it_has_a_folder()
    {
        using var work = new Workspace();
        string source = Source(work, "Early.otf");
        using var h = new DesignerHarness(work.Root);
        h.Key(Keys.kbEnter).Type("fresh").Key(Keys.kbTab).Type("Fresh").Key(Keys.kbEnter);
        OpenFonts(h);
        Import(h, source).Key(Keys.kbEnter)
            .Do(() => Assert.Empty(Directory.GetDirectories(h.Themes)))
            .Key(Keys.kbF2).Key(Keys.kbEnter) // Save As
            .Alt('X').Run();
        string folder = Path.Combine(work.Themes, "fresh");
        Assert.Equal(["Early.otf"], SavedFonts(Path.Combine(folder, "theme.json")));
        Assert.True(File.Exists(Path.Combine(folder, "Early.otf")));
        Assert.True(File.Exists(source));
    }

    [Fact]
    public void Cancel_in_either_dialog_imports_nothing()
    {
        using var work = new Workspace();
        string source = Source(work, "No.ttf");
        string file = work.Theme("brand");
        string before = File.ReadAllText(file);
        using var h = new DesignerHarness(work.Root, openPath: file);
        OpenFonts(h);
        h.ClickButton(Button).Do(() => Assert.Equal(Picker, h.ModalTitle())).Key(Keys.kbEsc)
            .Do(() => Assert.Empty(Rows(h)));
        Import(h, source)
            .Do(() => Assert.Equal(["No.ttf"], Rows(h)))
            .Key(Keys.kbEsc)
            .Do(() => Assert.False(h.Editor.Session.IsDirty))
            .Do(() => Assert.False(h.Editor.Session.Document.GetProperty(ThemeProperties.UiFontKey).IsOverridden))
            .Alt('X').Run();
        Assert.Equal([file], Directory.GetFiles(Path.GetDirectoryName(file)!));
        Assert.Equal(before, File.ReadAllText(file));
    }

    [Fact]
    public void A_file_that_is_not_a_font_is_reported_and_changes_nothing()
    {
        using var work = new Workspace();
        string source = Source(work, "Not.ttf");
        File.WriteAllText(source, "plain text");
        string file = work.Theme("brand");
        using var h = new DesignerHarness(work.Root, openPath: file);
        OpenFonts(h);
        Import(h, source)
            .Do(() => Assert.Equal("Error", h.ModalTitle()))
            .Key(Keys.kbEsc)
            .Do(() => Assert.Empty(Rows(h)))
            .Key(Keys.kbEsc)
            .Alt('X').Run();
        Assert.Equal([file], Directory.GetFiles(Path.GetDirectoryName(file)!));
    }

    [Fact]
    public void An_import_takes_the_focused_rows_place_and_keeps_the_rest_in_order()
    {
        using var work = new Workspace();
        string source = Source(work, "Middle.ttf");
        string file = work.Theme("brand", $$""" "typography": { "uiFont": ["{{Absent}}", "system:tsv-other.ttf"] } """);
        using var h = new DesignerHarness(work.Root, openPath: file);
        OpenFonts(h);
        h.Key(Keys.kbTab); // the second row
        Import(h, source).Key(Keys.kbEnter).Key(Keys.kbF2).ClickButton("OK").Alt('X').Run();
        Assert.Equal([Absent, "Middle.ttf", "system:tsv-other.ttf"], SavedFonts(file));
    }

    [Theory]
    [InlineData("\"cell\"", new[] { "Own.ttf" })]
    [InlineData("\"Base.ttf\"", new[] { "Own.ttf" })]
    [InlineData("[\"Base.ttf\", \"system:tsv-no-such-font.ttf\"]", new[] { "Own.ttf", Absent })]
    public void An_inherited_bundled_font_or_cell_gives_way_to_the_imported_one(string inherited, string[] expected)
    {
        using var work = new Workspace();
        string parent = work.Theme("parent", $$""" "typography": { "uiFont": {{inherited}} } """);
        File.Copy(Source(work, "Base.ttf", 7), Path.Combine(Path.GetDirectoryName(parent)!, "Base.ttf"));
        string source = Source(work, "Own.ttf");
        string file = work.Theme("child", baseTheme: "parent");
        using var h = new DesignerHarness(work.Root, openPath: file);
        OpenFonts(h);
        Import(h, source).Key(Keys.kbEnter).Key(Keys.kbF2).ClickButton("OK").Alt('X').Run();
        Assert.Equal(expected, SavedFonts(file));
    }

    [Fact]
    public void The_semibold_dialog_offers_import_only_with_an_own_ui_font()
    {
        using var work = new Workspace();
        using var h = new DesignerHarness(work.Root, openPath: work.Theme("brand"));
        OpenFonts(h, ThemeProperties.SemiboldKey)
            .Do(() => Assert.DoesNotContain(DesignerHarness.Find<TButton>(h.Modal()!), b => b.Title.Replace("~", "") == Button))
            .Key(Keys.kbEsc).Alt('X').Run();
    }
}
