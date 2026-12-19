using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Themes;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>TV20e-8b-3 Checkpoint B: the document's undo and redo, its saved state and the imports they keep.</summary>
public sealed class ThemeHistoryE8b3Tests
{
    private const string Accent = "colors.accent";
    private const string UiFont = "typography.uiFont";
    private const string Logo = "assets.logo.path";

    private static string Themes(ThemeTestFiles files) => Path.Combine(files.Root, "themes");

    private static string FileOf(string folder) => Path.Combine(folder, StyledThemeLoader.FileName);

    private static StyledThemeDocument Opened(ThemeTestFiles files, string extra = "") =>
        StyledThemeDocument.Open(FileOf(files.Theme(Path.Combine("themes", "brand"), ThemeTestFiles.Json("brand", extra: extra))));

    private static string[] Names(string folder) =>
        Directory.GetFileSystemEntries(folder).Select(e => Path.GetFileName(e)!).Order(StringComparer.Ordinal).ToArray();

    private static string Png(ThemeTestFiles files, string name, uint pixel = 0x3366CCFF)
    {
        files.WriteFile("downloads", name, ThemeTestFiles.Png(2, 2, pixel));
        return Path.Combine(files.Root, "downloads", name);
    }

    private static string Font(ThemeTestFiles files, string name, byte tag = 0, int length = 0)
    {
        byte[] bytes = [.. ThemeTestFiles.FakeFont(), tag, .. new byte[length]];
        files.WriteFile("downloads", name, bytes);
        return Path.Combine(files.Root, "downloads", name);
    }

    private static void UseLogo(StyledThemeDocument document, string source) =>
        Assert.True(document.SetProperty(Logo, StyledThemeValue.FromAsset(document.ImportLogo(source)), out string? e), e);

    private static void UseFont(StyledThemeDocument document, string source) =>
        Assert.True(document.SetProperty(UiFont, StyledThemeValue.FromFonts([document.ImportFont(source)]), out string? e), e);

    // What a theme author can see of a document.
    private static string Snapshot(StyledThemeDocument d) => string.Join("|",
        new[] { d.Id, d.Name, d.Description, d.BaseThemeId, string.Join(",", d.Errors), string.Join(",", d.Warnings) }
            .Concat(StyledThemeDocument.ColorKeys.Select(k => $"{d.GetColor(k)}{d.IsOverridden(k)}{d.IsEdited(k)}"))
            .Concat(StyledThemeDocument.PropertyKeys.Select(k => d.GetProperty(k))
                .Select(p => $"{p.Value}{p.InheritedValue}{p.IsOverridden}{p.IsEdited}{p.Error}")));

    [Fact]
    public void Every_kind_of_edit_is_one_step_and_undoes_and_redoes_exactly()
    {
        using var files = new ThemeTestFiles();
        var document = StyledThemeDocument.Create("brand", "Brand", "", "modern-light", null);
        (string Key, Action Edit)[] steps =
        [
            ("id", () => document.SetId("brand-two")),
            ("name", () => document.Name = "Brand Two"),
            ("description", () => document.Description = "Second"),
            ("baseTheme", () => document.SetBaseTheme("modern-dark")),
            (Accent, () => document.SetColor(Accent, "#123456")),
            ("cellPalette.cyan", () => document.SetColor("cellPalette.cyan", "#1FA0B0")),
            ("metrics.borderWidth", () => document.SetProperty("metrics.borderWidth", StyledThemeValue.FromNumber(3), out _)),
            ("decoration.corners", () => document.SetProperty("decoration.corners", StyledThemeValue.FromChoice("square"), out _)),
            ("typography.sizeScale", () => document.SetProperty("typography.sizeScale", StyledThemeValue.FromNumber(0.8), out _)),
            (UiFont, () => UseFont(document, Font(files, "face.ttf"))),
            (Logo, () => UseLogo(document, Png(files, "mark.png"))),
            ("assets.logo.placement", () => document.SetProperty("assets.logo.placement", StyledThemeValue.FromChoice("center"), out _)),
            (Accent, () => document.ResetColor(Accent)),
            ("metrics.borderWidth", () => document.ResetProperty("metrics.borderWidth")),
            (Logo, () => document.ResetProperty(Logo)),
        ];

        var states = new List<string> { Snapshot(document) };
        foreach ((_, Action edit) in steps)
        {
            edit();
            states.Add(Snapshot(document));
        }
        Assert.Equal(steps.Length, document.UndoDepth);

        for (int round = 0; round < 2; round++)
        {
            for (int i = steps.Length - 1; i >= 0; i--)
            {
                Assert.True(document.CanUndo);
                Assert.Contains(steps[i].Key, document.Undo());
                Assert.Equal(states[i], Snapshot(document));
            }
            Assert.False(document.CanUndo);
            Assert.Empty(document.Undo());
            for (int i = 0; i < steps.Length; i++)
            {
                Assert.Contains(steps[i].Key, document.Redo());
                Assert.Equal(states[i + 1], Snapshot(document));
            }
            Assert.False(document.CanRedo);
            Assert.Empty(document.Redo());
        }
        Assert.Empty(document.Errors);
        Assert.Equal(["downloads"], Names(files.Root)); // undo and redo write nothing
    }

    [Fact]
    public void Refused_and_unchanged_edits_make_no_step_and_keep_the_redo()
    {
        using var files = new ThemeTestFiles();
        StyledThemeDocument document = Opened(files);
        document.SetColor(Accent, "#111111");
        document.Undo();

        Assert.False(document.SetColor(Accent, "blue"));
        Assert.False(document.SetProperty("metrics.borderWidth", StyledThemeValue.FromNumber(99), out _));
        Assert.False(document.SetProperty(Logo, StyledThemeValue.FromAsset("none.png"), out _));
        document.ResetColor(Accent);
        document.Name = document.Name;
        Assert.Throws<StyledThemeDocumentException>(() => document.SetBaseTheme("no-such-theme"));
        document.BeginEdit();
        document.EndEdit();

        Assert.False(document.CanUndo);
        Assert.True(document.CanRedo);
        document.Redo();
        Assert.Equal("#111111", document.GetColor(Accent));
    }

    [Fact]
    public void A_group_is_one_step_a_cancelled_one_is_none_and_two_properties_are_two()
    {
        using var files = new ThemeTestFiles();
        StyledThemeDocument document = Opened(files);
        document.BeginEdit();
        foreach (string prefix in new[] { "#111111", "#222222", "#333333" }) document.SetColor(Accent, prefix);
        Assert.True(document.CanUndo);
        document.EndEdit();
        document.SetColor("colors.panel", "#EEEEEE");
        Assert.Equal(2, document.UndoDepth);

        document.BeginEdit();
        document.SetColor(Accent, "#444444");
        document.CancelEdit();
        Assert.Equal((2, "#333333"), (document.UndoDepth, document.GetColor(Accent)));

        document.Undo();
        document.BeginEdit();
        document.SetColor(Accent, "#555555");
        Assert.False(document.CanRedo); // an edit in progress
        document.SetColor(Accent, "#333333");
        document.EndEdit();             // back where it was: no step, so the redo is still there
        Assert.True(document.CanRedo);

        document.BeginEdit();
        document.SetColor(Accent, "#666666");
        Assert.Contains(Accent, document.Undo()); // an open group is the last step
        Assert.Equal("#333333", document.GetColor(Accent));
    }

    [Fact]
    public void A_new_edit_ends_the_redo()
    {
        using var files = new ThemeTestFiles();
        StyledThemeDocument document = Opened(files);
        document.SetColor(Accent, "#111111");
        document.Undo();
        document.SetColor(Accent, "#222222");
        Assert.False(document.CanRedo);
    }

    [Fact]
    public void Dirty_compares_with_the_saved_state_not_with_the_depth_of_the_history()
    {
        using var files = new ThemeTestFiles();
        StyledThemeDocument document = Opened(files);
        document.SetColor(Accent, "#111111");
        Assert.True(document.IsDirty);
        document.Undo();
        Assert.False(document.IsDirty);
        document.Redo();
        document.Save();
        Assert.False(document.IsDirty);
        Assert.True(document.CanUndo);

        byte[] saved = File.ReadAllBytes(document.FilePath!);
        document.Undo(); // to before the save
        Assert.True(document.IsDirty);
        Assert.False(document.IsOverridden(Accent));
        Assert.Equal(saved, File.ReadAllBytes(document.FilePath!));
        document.Redo();
        Assert.False(document.IsDirty);

        document.SetColor(Accent, "#222222");
        document.SetColor(Accent, "#111111"); // the saved value again, two steps deep
        Assert.False(document.IsDirty);

        document.Undo();
        document.Undo();
        document.Undo();
        document.Save();
        Assert.DoesNotContain("accent", File.ReadAllText(document.FilePath!));
    }

    [Fact]
    public void Revert_starts_a_new_history_and_reinstates_no_import()
    {
        using var files = new ThemeTestFiles();
        StyledThemeDocument document = Opened(files);
        UseLogo(document, Png(files, "mark.png"));
        document.Undo();
        document.SetColor(Accent, "#111111");
        UseFont(document, Font(files, "face.ttf"));

        document.Revert();
        Assert.False(document.CanUndo || document.CanRedo || document.IsDirty);
        Assert.Empty(document.StagedImports);
        Assert.Empty(document.Undo());
        Assert.False(document.SetProperty(UiFont, StyledThemeValue.FromFonts(["face.ttf"]), out _));
    }

    [Fact]
    public void An_undone_import_survives_a_save_for_its_redo()
    {
        using var files = new ThemeTestFiles();
        StyledThemeDocument document = Opened(files);
        string folder = Path.GetDirectoryName(document.FilePath!)!;
        document.SetColor(Accent, "#111111");
        UseLogo(document, Png(files, "mark.png"));
        document.Undo();
        document.DiscardUnusedImports(); // a dialog opened and cancelled meanwhile
        document.Save();
        Assert.Equal(["theme.json"], Names(folder)); // not referenced: not written

        document.Redo();
        Assert.Empty(document.Errors);
        document.Save();
        Assert.Equal(["mark.png", "theme.json"], Names(folder));
        Assert.Empty(document.StagedImports);
    }

    [Fact]
    public void An_import_is_released_when_the_last_step_that_needs_it_goes()
    {
        using var files = new ThemeTestFiles();
        StyledThemeDocument document = Opened(files);
        UseLogo(document, Png(files, "mark.png"));
        document.Undo();
        Assert.Single(document.StagedImports);
        document.SetColor(Accent, "#111111"); // ends the redo
        Assert.Empty(document.StagedImports);
    }

    [Fact]
    public void Equal_content_is_held_once_and_a_name_still_in_the_history_is_not_reused()
    {
        using var files = new ThemeTestFiles();
        StyledThemeDocument document = Opened(files);
        UseLogo(document, Png(files, "one.png"));
        UseLogo(document, Png(files, "two.png"));
        Assert.Same(document.StagedImports["one.png"], document.StagedImports["two.png"]);

        document.DiscardUnusedImports();
        Assert.Equal("one-2.png", document.ImportLogo(Png(files, "one.png", 0xFF0000FF)));
    }

    [Fact]
    public void The_history_is_capped_by_steps()
    {
        using var files = new ThemeTestFiles();
        StyledThemeDocument document = Opened(files);
        UseLogo(document, Png(files, "first.png"));
        document.ResetProperty(Logo);
        for (int i = 0; i < StyledThemeDocument.MaxHistory + 20; i++) document.SetColor(Accent, $"#{0x100000 + i:X6}");
        Assert.Equal(StyledThemeDocument.MaxHistory, document.UndoDepth);
        Assert.Empty(document.StagedImports); // the steps that needed it have gone
    }

    [Fact]
    public void Staged_content_that_only_history_needs_is_capped_by_bytes()
    {
        using var files = new ThemeTestFiles();
        StyledThemeDocument document = Opened(files);
        const int size = 20 * 1024 * 1024;
        for (byte i = 1; i <= 6; i++) UseFont(document, Font(files, $"f{i}.ttf", i, size));

        long held = document.StagedImports.Where(p => p.Key != "f6.ttf").Sum(p => (long)p.Value.Length);
        Assert.InRange(held, 1, StyledThemeDocument.MaxHistoryBytes);
        Assert.Contains("f6.ttf", document.StagedImports.Keys);
        while (document.CanUndo) document.Undo();
        Assert.Empty(document.Errors);
    }

    [Fact]
    public void A_first_save_keeps_the_history_of_a_new_theme()
    {
        using var files = new ThemeTestFiles();
        var document = StyledThemeDocument.Create("draft", "Draft", "", "modern-light", null);
        document.SetColor(Accent, "#111111");
        document.SetId("final");
        document.SaveAs(Themes(files), "final", "Draft");
        Assert.False(document.IsDirty);

        Assert.Equal([Accent], document.Undo()); // the id's own step is gone: a saved id is fixed
        Assert.Equal("final", document.Id);
        Assert.True(document.IsDirty);
        Assert.False(document.CanUndo);
        document.Save();
        Assert.DoesNotContain("#111111", File.ReadAllText(document.FilePath!));
    }

    [Fact]
    public void Save_As_moves_the_history_and_stages_what_only_it_needs()
    {
        using var files = new ThemeTestFiles();
        files.WriteFile(Path.Combine("themes", "brand"), "fonts/Old.ttf", ThemeTestFiles.FakeFont());
        files.WriteFile(Path.Combine("themes", "brand"), "img/old.png", ThemeTestFiles.Png(3, 3));
        StyledThemeDocument document = Opened(files,
            """ "typography": { "uiFont": "fonts/Old.ttf" }, "assets": { "logo": { "path": "img/old.png" } } """);
        document.ResetProperty(UiFont);
        document.ResetProperty(Logo);

        document.SaveAs(Themes(files), "copy", "Copy");
        string folder = Path.Combine(Themes(files), "copy");
        Assert.Equal(["theme.json"], Names(folder));

        document.Undo();
        document.Undo();
        Assert.Equal(("copy", "Copy"), (document.Id, document.Name));
        Assert.Empty(document.Errors);
        Assert.Equal("img/old.png", document.GetProperty(Logo).Value!.AssetPath);
        document.Save();
        Assert.Equal(["fonts", "img", "theme.json"], Names(folder));
        Assert.True(File.Exists(Path.Combine(folder, "img", "old.png")));
        Assert.Empty(StyledThemeDocument.Open(document.FilePath!).Errors);
        Assert.Empty(document.StagedImports);
    }

    [Fact]
    public void A_second_Save_As_writes_a_nested_asset_that_undo_brought_back()
    {
        using var files = new ThemeTestFiles();
        files.WriteFile(Path.Combine("themes", "brand"), "fonts/Old.ttf", ThemeTestFiles.FakeFont());
        StyledThemeDocument document = Opened(files, """ "typography": { "uiFont": "fonts/Old.ttf" } """);
        document.ResetProperty(UiFont);
        document.SaveAs(Themes(files), "copy", "Copy");
        document.Undo(); // the font is staged now, under its path

        document.SaveAs(Themes(files), "third", "Third");
        Assert.True(File.Exists(Path.Combine(Themes(files), "third", "fonts", "Old.ttf")));
        Assert.Equal(["theme.json"], Names(Path.Combine(Themes(files), "copy")));
        Assert.False(document.IsDirty);
    }

    [Fact]
    public void Save_As_ends_the_history_before_a_parent_the_new_directory_lacks()
    {
        using var files = new ThemeTestFiles();
        files.Theme(Path.Combine("themes", "parent"), ThemeTestFiles.Json("parent"));
        var document = StyledThemeDocument.Open(FileOf(
            files.Theme(Path.Combine("themes", "brand"), ThemeTestFiles.Json("brand", "parent"))));
        document.SetBaseTheme("modern-dark");
        document.SetColor(Accent, "#111111");

        document.SaveAs(Path.Combine(files.Root, "elsewhere"), "brand", document.Name);
        Assert.Equal([Accent], document.Undo());
        Assert.False(document.CanUndo);
        Assert.Empty(document.Errors);
    }

    [Fact]
    public void A_failed_Save_As_leaves_history_and_imports_as_they_were()
    {
        using var files = new ThemeTestFiles();
        StyledThemeDocument document = Opened(files);
        UseLogo(document, Png(files, "mark.png"));
        files.Folder(Path.Combine("themes", "taken"));
        Assert.Throws<StyledThemeDocumentException>(() => document.SaveAs(Themes(files), "taken", "Taken"));
        Assert.Single(document.StagedImports);
        Assert.Contains(Logo, document.Undo());
        Assert.Equal("brand", document.Id);
    }
}
