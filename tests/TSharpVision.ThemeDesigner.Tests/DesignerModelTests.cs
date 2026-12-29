using TSharpVision.Drivers.SDL.Themes;
using TSharpVision.ThemeDesigner.Dialogs;
using TSharpVision.ThemeDesigner.Editing;
using TSharpVision.ThemeDesigner.Preview;
using TSharpVision.ThemeDesigner.Views;

namespace TSharpVision.ThemeDesigner.Tests;

public sealed class DesignerModelTests
{
    [Fact]
    public void Every_document_key_has_one_named_row_in_a_real_group()
    {
        ThemeProperty[] colours = ThemeProperties.Rows.Where(r => r.IsColour).ToArray();
        Assert.Equal(StyledThemeDocument.ColorKeys.Order(), colours.Select(r => r.Key).Order());
        Assert.DoesNotContain(colours, r => r.Group == ThemeProperties.Other);
        Assert.Equal(colours.Length, colours.Select(r => r.Label).Distinct().Count());
        Assert.Equal(16, colours.Count(r => r.Group == ThemeProperties.CellPalette));
        Assert.All(ThemeProperties.Rows, r => Assert.InRange(r.Label.Length, 1, 22));
        foreach (string group in ThemeProperties.Groups.Except([ThemeProperties.All, ThemeProperties.Overridden, ThemeProperties.Edited]))
            Assert.Contains(ThemeProperties.Rows, r => r.Group == group);
    }

    [Fact]
    public void An_invalid_entry_is_kept_as_typed_blocks_and_can_be_dropped()
    {
        var session = new EditSession(StyledThemeDocument.Create("x", "X", "", "modern-light", null), false);
        ThemeProperty accent = ThemeProperties.Rows.First(r => r.Key == "colors.accent");
        string before = session.Text(accent);
        session.Edit(accent, "#12 4");
        Assert.Equal("#12 4", session.Text(accent));
        Assert.True(session.HasErrors);
        Assert.Equal("colors.accent", session.Problems.First(p => p.IsError).Key);
        Assert.True(session.CancelInvalid(accent));
        Assert.Equal(before, session.Text(accent));
        Assert.False(session.HasErrors);
    }

    [Fact]
    public void A_warning_is_not_an_error_and_leads_to_its_colour()
    {
        var session = new EditSession(StyledThemeDocument.Create("x", "X", "", "modern-light", null), false);
        session.Edit(ThemeProperties.Rows.First(r => r.Key == "colors.text"), session.Document.GetColor("colors.panel")!);
        Assert.False(session.HasErrors);
        Assert.Contains(session.Problems, p => !p.IsError && p.Key == "colors.text");
    }

    [Fact]
    public void Translucent_swatches_are_composited_and_junk_shows_none()
    {
        Assert.Equal(new TColorRGB(0x123456u), Colours.Shown("#123456", null));
        Assert.Equal(new TColorRGB(0, 0, 0), Colours.Shown("#FFFFFF00", "#000000"));
        Assert.Equal(new TColorRGB(127, 127, 127), Colours.Shown("#00000080", "#FFFFFF"));
        Assert.Null(Colours.Shown("blue", "#FFFFFF"));
    }

    [Fact]
    public void Options_resolve_paths_and_refuse_junk()
    {
        string appBase = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "designer-base"));
        Assert.Equal(Path.Combine(appBase, "themes"), DesignerOptions.Parse([], null, appBase).ThemesDirectory);
        string save = DesignerOptions.Parse([], null, appBase).SaveDirectory;
        Assert.False(save.StartsWith(appBase, StringComparison.OrdinalIgnoreCase), save); // not among the shipped copies
        Assert.Equal(Path.Combine(appBase, "brands"), DesignerOptions.Parse([], "brands", appBase).SaveDirectory);
        Assert.Equal(Path.Combine(appBase, "brands"), DesignerOptions.Parse([], "brands", appBase).ThemesDirectory);
        string chosen = Path.Combine(appBase, "chosen");
        DesignerOptions options = DesignerOptions.Parse([Path.Combine(chosen, "x", "theme.json"), "--themes", chosen], "brands", appBase);
        Assert.Equal((chosen, Path.Combine(chosen, "x", "theme.json")), (options.ThemesDirectory, options.OpenPath));
        Assert.True(DesignerOptions.Parse(["--help"], null, appBase).ShowUsage);
        Assert.True(DesignerOptions.Parse(["--version"], null, appBase).ShowVersion);
        Assert.Matches(@"^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$", DesignerOptions.ToolVersion);
        Assert.Throws<ArgumentException>(() => DesignerOptions.Parse(["--themes"], null, appBase));
        Assert.Throws<ArgumentException>(() => DesignerOptions.Parse(["--bogus"], null, appBase));
        Assert.Throws<ArgumentException>(() => DesignerOptions.Parse(["a", "b"], null, appBase));
    }

    [Fact]
    public void Parents_list_built_ins_first_and_examples_and_broken_folders_last()
    {
        using var work = new Workspace();
        work.Theme("a-example");
        work.Theme("zebra");
        work.Theme("engine-fixture");
        File.WriteAllText(work.Theme("broken"), "{");
        Assert.Equal(["modern-light", "modern-dark", "zebra", "a-example", "engine-fixture", "invalid:broken"],
            ParentChoices.List(work.Themes).Select(p => p.Theme.Id));
        Assert.Contains("example", ParentChoices.List(work.Themes)[3].Text);
        Assert.DoesNotContain(ParentChoices.List(work.Themes, "zebra"), p => p.Theme.Id == "zebra");
    }

    // ── Preview: the calls on the service ────────────────────────────────────

    private static (ThemePreview Preview, RecordingService Service, string Staging) NewPreview(Workspace work)
    {
        string staging = Path.Combine(work.Root, "staging");
        Directory.CreateDirectory(staging);
        var service = new RecordingService(staging);
        return (new ThemePreview(() => service, staging), service, staging);
    }

    [Fact]
    public void Preview_scans_applies_reloads_and_does_nothing_when_unchanged()
    {
        using var work = new Workspace();
        var document = StyledThemeDocument.Open(work.Theme("brand"));
        (ThemePreview preview, RecordingService service, _) = NewPreview(work);

        Assert.True(preview.Show(document).Success);
        Assert.Equal(["rescan", "apply brand"], service.Calls);

        service.Calls.Clear();
        Assert.True(preview.Show(document).Success);
        Assert.Empty(service.Calls); // no catalog or reprojection churn

        document.SetColor("colors.accent", "#123456");
        document.Save();
        Assert.True(preview.Show(document).Success);
        Assert.Equal(["reload"], service.Calls);

        service.Calls.Clear();
        Assert.True(preview.Restore().Success);
        Assert.True(preview.Show(document).Success);
        Assert.Equal(["apply modern-light", "apply brand"], service.Calls); // nothing new on disk: no scan
    }

    [Fact]
    public void A_failed_preview_keeps_the_last_good_theme()
    {
        using var work = new Workspace();
        var good = StyledThemeDocument.Open(work.Theme("good"));
        string gonePath = work.Theme("gone");
        var gone = StyledThemeDocument.Open(gonePath);
        (ThemePreview preview, RecordingService service, _) = NewPreview(work);
        Assert.True(preview.Show(good).Success);
        service.Calls.Clear();

        File.Delete(gonePath);
        Assert.False(preview.Show(gone).Success);
        Assert.Empty(service.Calls);
        Assert.Equal("good", service.ActiveThemeId);

        var other = StyledThemeDocument.Open(work.Theme("other"));
        service.Fail = true;
        Assert.False(preview.Show(other).Success);
        Assert.Equal("good", service.ActiveThemeId);
        service.Fail = false;
        Assert.True(preview.Show(other).Success);
        Assert.Equal("other", service.ActiveThemeId);
    }

    [Fact]
    public void Preview_copies_parents_and_drops_what_the_next_preview_does_not_need()
    {
        using var work = new Workspace();
        work.Theme("parent");
        var child = StyledThemeDocument.Open(work.Theme("child", baseTheme: "parent"));
        (ThemePreview preview, _, string staging) = NewPreview(work);
        Assert.True(preview.Show(child).Success);
        Assert.Equal(2, Directory.GetDirectories(staging).Length);
        Assert.True(preview.Show(StyledThemeDocument.Open(work.Theme("solo"))).Success);
        Assert.StartsWith("solo-", Path.GetFileName(Assert.Single(Directory.GetDirectories(staging))));
    }

    [Fact]
    public void Preview_without_a_theme_service_says_what_it_needs()
    {
        using var work = new Workspace();
        var preview = new ThemePreview(() => null, work.Root);
        Assert.Contains("SDL GPU", preview.Show(StyledThemeDocument.Open(work.Theme("x"))).Message);
    }
}
