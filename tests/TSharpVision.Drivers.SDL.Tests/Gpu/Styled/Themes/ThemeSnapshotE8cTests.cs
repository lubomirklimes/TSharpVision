using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Themes;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>TV20e-8c: the unsaved snapshot is what Save and a reload would give, and nothing else changes by taking it.</summary>
public sealed class ThemeSnapshotE8cTests
{
    public static TheoryData<string> Parents()
    {
        var data = new TheoryData<string>();
        foreach (string id in MemoContrastE8b5Scene.Themes) data.Add(id);
        return data;
    }

    private static StyledThemeDocument Child(ThemeTestFiles files, string parent)
    {
        bool packaged = StyledTheme.FromId(parent) == null;
        if (packaged) files.Install(parent);
        return StyledThemeDocument.Create("child", "Child", "", parent, packaged ? files.Root : files.Folder("themes"));
    }

    // The saved theme with its fonts as the snapshot names them: by content.
    private static void AssertSameAsReload(StyledThemeSnapshot snapshot, StyledTheme reloaded)
    {
        StyledTypography held = snapshot.Theme.Typography, file = reloaded.Typography;
        Assert.Equal(file.RegularPath == null || file.CellFont, held.RegularPath == null || held.CellFont);
        if (!file.CellFont && file.RegularPath != null)
        {
            Assert.Equal(File.ReadAllBytes(file.RegularPath), snapshot.Fonts[held.RegularPath!]);
            if (file.SemiboldPath != null) Assert.Equal(File.ReadAllBytes(file.SemiboldPath), snapshot.Fonts[held.SemiboldPath!]);
        }
        Assert.Equal(reloaded.CellFace == null, snapshot.Theme.CellFace == null);
        if (reloaded.CellFace is { } face)
            Assert.Equal(File.ReadAllBytes(face.Path), snapshot.Fonts[snapshot.Theme.CellFace!.Path]);
        Assert.Equal(reloaded, snapshot.Theme with
        {
            Typography = held with { RegularPath = file.RegularPath, SemiboldPath = file.SemiboldPath, RegularContent = file.RegularContent, SemiboldContent = file.SemiboldContent },
            CellFace = reloaded.CellFace,
        });
    }

    [Theory]
    [MemberData(nameof(Parents))]
    public void An_unchanged_child_has_every_inherited_value(string parent)
    {
        using var files = new ThemeTestFiles();
        StyledThemeDocument document = Child(files, parent);
        StyledThemeSnapshot snapshot = document.CreateSnapshot();
        document.SaveAs(StyledTheme.FromId(parent) == null ? files.Root : Path.Combine(files.Root, "themes"), "child", "Child");
        AssertSameAsReload(snapshot, StyledThemeCatalog.Discover(document.ThemesDirectory!).Find("child")!.Theme!);
    }

    [Theory]
    [MemberData(nameof(Parents))]
    public void Every_key_group_resolves_as_save_and_reload_without_writing(string parent)
    {
        using var files = new ThemeTestFiles();
        StyledThemeDocument document = Child(files, parent);

        var random = new Random(8300);
        foreach (string key in StyledThemeDocument.ColorKeys) // 70 tokens and 16 cell colours
            Assert.True(document.SetColor(key, $"#{random.Next(0x1000000):X6}"), key);

        files.WriteFile("downloads", "mark.png", ThemeTestFiles.Png(8, 8, 0xFF00FFFF));
        string logo = document.ImportLogo(Path.Combine(files.Root, "downloads", "mark.png"));
        Assert.True(document.SetProperty("assets.logo.path", StyledThemeValue.FromAsset(logo), out _));
        string source = PackagedThemes.FontPathOf(parent is "atari-8" or "atari-st-gem" ? "atari-8" : PackagedThemes.ComputerId);
        string font = document.ImportFont(source);
        Assert.True(document.SetProperty("typography.uiFont", StyledThemeValue.FromFonts([font]), out _));
        Assert.True(document.SetProperty("typography.uiFontSemibold", StyledThemeValue.FromFonts([font]), out _));

        Assert.True(document.SetProperty("typography.cellFont", StyledThemeValue.FromFonts([font]), out _));

        int typed = 4;
        foreach (string key in StyledThemeDocument.PropertyKeys) // 11 + 23 + 15 + 5 + 1 (TV20-R1e.3 adds typography.cellGrid, TV20-R2b appearance)
        {
            StyledThemeProperty property = document.GetProperty(key);
            StyledThemeValue value;
            if (property.Kind == StyledThemePropertyKind.Number) value = StyledThemeValue.FromNumber(property.Maximum!.Value);
            else if (property.Kind == StyledThemePropertyKind.Choice) value = StyledThemeValue.FromChoice(property.Choices[^1]);
            else continue;
            Assert.True(document.SetProperty(key, value, out string? error), $"{key}: {error}");
            typed++;
        }
        Assert.Equal(11 + 23 + 15 + 5 + 1, typed);
        Assert.Empty(document.Errors);

        string[] before = Directory.GetFileSystemEntries(files.Root, "*", SearchOption.AllDirectories);
        int depth = document.UndoDepth;
        StyledThemeSnapshot snapshot = document.CreateSnapshot();
        Assert.Equal(before, Directory.GetFileSystemEntries(files.Root, "*", SearchOption.AllDirectories)); // no write
        Assert.Equal((depth, true), (document.UndoDepth, document.IsDirty));

        document.SaveAs(StyledTheme.FromId(parent) == null ? files.Root : Path.Combine(files.Root, "themes"), "child", "Child");
        AssertSameAsReload(snapshot, StyledThemeCatalog.Discover(document.ThemesDirectory!).Find("child")!.Theme!);
    }

    [Fact]
    public void A_snapshot_does_not_follow_the_document()
    {
        StyledThemeDocument document = StyledThemeDocument.Create("x", "X", "", "modern-light", null);
        document.SetColor("colors.accent", "#102030");
        StyledThemeSnapshot first = document.CreateSnapshot();
        document.SetColor("colors.accent", "#405060");
        Assert.Equal(0x102030FFu, first.Theme.Accent);
        Assert.Equal(0x405060FFu, document.CreateSnapshot().Theme.Accent);
    }

    [Fact]
    public void A_candidate_is_a_snapshot_and_leaves_value_history_and_redo()
    {
        StyledThemeDocument document = StyledThemeDocument.Create("x", "X", "", "modern-light", null);
        document.SetColor("colors.panel", "#EEEEEE");
        document.SetColor("colors.accent", "#102030");
        document.Undo();
        (int depth, bool redo, string? accent) = (document.UndoDepth, document.CanRedo, document.GetColor("colors.accent"));

        document.BeginEdit();
        document.SetColor("colors.accent", "#FF0000");
        StyledThemeSnapshot candidate = document.CreateSnapshot();
        document.CancelEdit();

        Assert.Equal(0xFF0000FFu, candidate.Theme.Accent);
        Assert.Equal((depth, redo, accent), (document.UndoDepth, document.CanRedo, document.GetColor("colors.accent")));
    }

    [Fact]
    public void An_invalid_state_is_refused_with_its_reason()
    {
        using var files = new ThemeTestFiles();
        string folder = files.Theme("broken", ThemeTestFiles.Json("broken", extra: """ "typography": { "uiFont": "here.ttf" } """));
        files.WriteFile("broken", "here.ttf", ThemeTestFiles.FakeFont());
        StyledThemeDocument document = StyledThemeDocument.Open(Path.Combine(folder, "theme.json"));
        document.CreateSnapshot();

        File.Delete(Path.Combine(folder, "here.ttf"));
        StyledThemeDocumentException missing = Assert.Throws<StyledThemeDocumentException>(() => document.CreateSnapshot());
        Assert.Contains("uiFont", string.Join(" ", missing.Errors));

        StyledThemeDocument named = StyledThemeDocument.Create("x", "X", "", "modern-light", null);
        named.Name = "";
        Assert.Contains("name", string.Join(" ", Assert.Throws<StyledThemeDocumentException>(() => named.CreateSnapshot()).Errors));
    }

    [Fact]
    public void New_bytes_under_the_same_path_are_another_font_and_another_logo()
    {
        using var files = new ThemeTestFiles();
        string folder = files.Theme("same", ThemeTestFiles.Json("same",
            extra: """ "typography": { "uiFont": "face.ttf" }, "assets": { "logo": { "path": "mark.png" } } """));
        files.WriteFile("same", "face.ttf", ThemeTestFiles.FakeFont());
        files.WriteFile("same", "mark.png", ThemeTestFiles.Png(4, 4, 0xFF0000FF));
        StyledThemeDocument document = StyledThemeDocument.Open(Path.Combine(folder, "theme.json"));
        StyledThemeSnapshot before = document.CreateSnapshot();

        files.WriteFile("same", "face.ttf", [.. ThemeTestFiles.FakeFont(), 7]);
        files.WriteFile("same", "mark.png", ThemeTestFiles.Png(4, 4, 0x0000FFFF));
        StyledThemeSnapshot after = document.CreateSnapshot();

        Assert.NotEqual(before.Theme.Typography, after.Theme.Typography);
        Assert.Equal(9, after.Fonts[after.Theme.Typography.RegularPath!].Length);
        Assert.NotEqual(before.Theme.Logo!.Image, after.Theme.Logo!.Image);
        Assert.Equal(after.Theme, document.CreateSnapshot().Theme); // and equal content is one identity
    }
}
