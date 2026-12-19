using System.Text.Json;
using TSharpVision.Constants;
using TSharpVision.ThemeDesigner.Dialogs;
using TSharpVision.ThemeDesigner.Views;
using Tv = TSharpVision.Constants.Views;

namespace TSharpVision.ThemeDesigner.Tests;

/// <summary>
/// Checkpoint C / D: the designer through real TSharpVision events (keys, menu, status keys, mouse, native quit) in
/// the application's own loops. No test calls a command handler.
/// </summary>
public sealed class DesignerEventTests
{
    private static string Read(string path) => File.ReadAllText(path);

    // The full path with every symbolic link on the way replaced by its target (what getcwd reports).
    private static string WithLinksResolved(string path)
    {
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        string? parent = Path.GetDirectoryName(full);
        if (parent == null) return full;
        string here = Path.Combine(WithLinksResolved(parent), Path.GetFileName(full));
        FileSystemInfo? target = new DirectoryInfo(here).ResolveLinkTarget(returnFinalTarget: true);
        return target == null ? here : WithLinksResolved(target.FullName);
    }

    private static string? Colour(string file, string token)
    {
        using JsonDocument json = JsonDocument.Parse(Read(file));
        return json.RootElement.TryGetProperty("colors", out JsonElement colours) && colours.TryGetProperty(token, out JsonElement value)
            ? value.GetString() : null;
    }

    // Find "colors.accent", Enter to the list, Alt+V into the field (all selected), type. TV20e-8b-4: Enter on a
    // colour opens the picker (ColourPickerTests); these tests are about typing in the field.
    private static DesignerHarness EditAccent(DesignerHarness h, string value = "#123456") =>
        h.Key(Keys.kbCtrlF).Type("colors.accent").Key(Keys.kbEnter).Alt('V').Type(value);

    private static DesignerHarness Opened(Workspace work, out string file, RecordingService? service = null,
        ushort columns = 120, ushort rows = 37)
    {
        file = work.Theme("brand", """ "colors": { "panel": "#F0F0F0" } """, name: "Brand");
        return new DesignerHarness(work.Root, service == null ? null : () => service, file, columns, rows);
    }

    [Fact]
    public void The_harness_fails_a_test_whose_assertion_fails_inside_the_loop()
    {
        using var work = new Workspace();
        using var h = new DesignerHarness(work.Root);
        h.Do(() => Assert.Equal("never", h.ModalTitle()));
        Assert.ThrowsAny<Exception>(h.Run);
    }

    // ── Start, New, Save As ──────────────────────────────────────────────────

    [Fact]
    public void Keyboard_only_authoring_from_start_to_saved_file()
    {
        using var work = new Workspace();
        using var h = new DesignerHarness(work.Root);
        h.Do(() => Assert.Equal("Theme Designer", h.ModalTitle()))
            .Key(Keys.kbEnter) // New is the default
            .Do(() => Assert.IsType<NewThemeDialog>(h.Modal()))
            .Type("ocean").Key(Keys.kbTab).Type("Ocean").Key(Keys.kbTab).Type("Deep blue")
            .Alt('P').Key(Keys.kbDown).Key(Keys.kbEnter) // parent: modern-dark
            .Do(() =>
            {
                Assert.Equal(("ocean", "Ocean", "modern-dark"), (h.Editor.Session.Document.Id, h.Editor.Session.Document.Name, h.Editor.Session.Document.BaseThemeId));
                Assert.Equal("Deep blue", h.Editor.Session.Document.Description);
                Assert.EndsWith("*", h.Editor.GetTitle(80));
            });
        EditAccent(h, "#136A8A")
            .Key(Keys.kbCtrlF).Type("cellPalette.cyan").Key(Keys.kbEnter).Alt('V').Type("#1FA0B0")
            .Key(Keys.kbF2)
            .Do(() => Assert.IsType<SaveAsDialog>(h.Modal()))
            .Key(Keys.kbEnter)
            .Do(() =>
            {
                Assert.False(h.Editor.Session.IsDirty);
                Assert.Equal("Theme Designer - Ocean", h.Editor.GetTitle(80));
                Assert.Contains("Saved:", h.Editor.StatusText);
            })
            .Alt('X'); // clean: no question
        h.Run();

        string file = Path.Combine(work.Themes, "ocean", "theme.json");
        using JsonDocument json = JsonDocument.Parse(Read(file));
        Assert.Equal("modern-dark", json.RootElement.GetProperty("baseTheme").GetString());
        Assert.Equal("#136A8A", Assert.Single(json.RootElement.GetProperty("colors").EnumerateObject()).Value.GetString());
        Assert.Equal("#1FA0B0", Assert.Single(json.RootElement.GetProperty("cellPalette").EnumerateObject()).Value.GetString());
    }

    [Fact]
    public void Start_can_be_cancelled_and_the_tool_exits()
    {
        using var work = new Workspace();
        using var h = new DesignerHarness(work.Root);
        h.Key(Keys.kbEsc).Do(() => Assert.Null(h.App.Editor)).Alt('X');
        h.Run();
    }

    [Fact]
    public void New_keeps_what_was_typed_after_a_validation_error()
    {
        using var work = new Workspace();
        using var h = new DesignerHarness(work.Root);
        h.Key(Keys.kbEnter).Type("modern-light").Key(Keys.kbEnter)
            .Do(() => Assert.Equal("Error", h.ModalTitle()))
            .Key(Keys.kbEsc)
            .Do(() => Assert.Equal("modern-light", Assert.IsType<NewThemeDialog>(h.Modal()).IdInput.Data))
            .Key(Keys.kbEsc).Alt('X');
        h.Run();
    }

    [Fact]
    public void Save_as_refuses_an_existing_theme_and_keeps_the_document()
    {
        using var work = new Workspace();
        string taken = work.Theme("taken");
        string before = Read(taken);
        using var h = Opened(work, out string source);
        string original = Read(source);
        h.Command(Cmd.SaveAs).Type("taken").Key(Keys.kbEnter)
            .Do(() => Assert.Equal("Error", h.ModalTitle()))
            .Key(Keys.kbEsc).Key(Keys.kbEsc)
            .Do(() => Assert.Equal(("brand", source), (h.Editor.Session.Document.Id, h.Editor.Session.Document.FilePath)))
            .Alt('X');
        h.Run();
        Assert.Equal((before, original), (Read(taken), Read(source)));
    }

    [Fact]
    public void Save_as_offers_to_copy_a_missing_parent()
    {
        using var work = new Workspace();
        work.Theme("family");
        string child = work.Theme("child", baseTheme: "family");
        string target = Path.Combine(work.Root, "target");
        using var h = new DesignerHarness(work.Root, openPath: child);
        h.Command(Cmd.SaveAs).Type("grandchild").Alt('F').Type(target).Key(Keys.kbEnter)
            .Do(() => Assert.Equal("Confirm", h.ModalTitle()))
            .ClickButton("OK")
            .Alt('X');
        h.Run();
        Assert.True(File.Exists(Path.Combine(target, "family", "theme.json")));
        Assert.True(File.Exists(Path.Combine(target, "grandchild", "theme.json")));
    }

    // ── Open ─────────────────────────────────────────────────────────────────

    [Fact]
    public void Open_through_the_file_dialog()
    {
        using var work = new Workspace();
        string file = work.Theme("picked", name: "Picked");
        using var h = new DesignerHarness(work.Root);
        h.Type("o").Do(() => Assert.IsAssignableFrom<TFileDialog>(h.Modal()))
            .Type(file).Key(Keys.kbEnter)
            .Do(() => Assert.Equal(file, h.Editor.Session.Document.FilePath))
            .Alt('X');
        h.Run();
    }

    [Fact]
    public void Open_by_browsing_the_folders()
    {
        using var work = new Workspace();
        string file = work.Theme("browsed");
        using var h = new DesignerHarness(work.Root);
        h.Type("o")
            .Alt('F').Key(Keys.kbDown).Key(Keys.kbUp).Key(Keys.kbEnter) // into the only folder
            .Key(Keys.kbDown).Key(Keys.kbUp).Key(Keys.kbEnter) // its theme.json
            .Do(() => Assert.Equal(file, h.Editor.Session.Document.FilePath, ignoreCase: true))
            .Alt('X');
        h.Run();
    }

    [Fact]
    public void A_search_without_matches_is_harmless()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        h.Key(Keys.kbCtrlF).Type("no such property")
            .Do(() => Assert.Empty(h.Editor.Rows))
            .Key(Keys.kbEnter).Key(Keys.kbEnter).Key(Keys.kbF4).Key(Keys.kbDown).Type(" ")
            .Do(() => Assert.False(h.Editor.Session.IsDirty))
            .Alt('X');
        h.Run();
    }

    [Fact]
    public void Choosing_a_group_ends_a_search()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        h.Key(Keys.kbCtrlF).Type("accent")
            .Do(() => Assert.All(h.Editor.Rows, r => Assert.True(r.Matches("accent"))))
            .Click(() => h.Editor.Groups.MakeGlobal(new TPoint(2, 0))) // "All", already the group in front
            .Do(() =>
            {
                Assert.Equal("", h.Editor.Find.Data);
                Assert.True(h.Editor.Rows.Count > 80);
            })
            .Alt('X');
        h.Run();
    }

    [Fact]
    public void A_long_saved_path_keeps_the_verb_and_the_file_in_the_status()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        string target = Path.Combine(work.Root, new string('d', 120));
        h.Command(Cmd.SaveAs).Type("copy").Alt('F').Type(target).Key(Keys.kbEnter)
            .Do(() =>
            {
                string row = h.Screen().Split('\n').Last(line => line.Contains("Saved:"));
                Assert.Contains("theme.json", row);
            })
            .Alt('X');
        h.Run();
    }

    [Fact]
    public void A_bad_file_is_reported_and_costs_the_current_document_nothing()
    {
        using var work = new Workspace();
        string bad = work.Theme("bad");
        File.WriteAllText(bad, "{ not json");
        using var h = Opened(work, out string file);
        EditAccent(h)
            .Key(Keys.kbF3).Type(bad).Key(Keys.kbEnter)
            .Do(() => Assert.Equal("Error", h.ModalTitle())) // no Save / Discard question for a file that cannot open
            .Key(Keys.kbEsc)
            .Do(() =>
            {
                Assert.Equal(file, h.Editor.Session.Document.FilePath);
                Assert.Equal("#123456", h.Editor.Session.Document.GetColor("colors.accent"));
                Assert.True(h.Editor.Session.IsDirty);
            })
            .Alt('X').Type("d");
        h.Run();
    }

    [Fact]
    public void A_bad_file_on_the_command_line_leaves_a_usable_designer()
    {
        using var work = new Workspace();
        string bad = work.Theme("bad", """ "colours": {} """);
        using var h = new DesignerHarness(work.Root, openPath: bad);
        h.Do(() => Assert.Equal("Error", h.ModalTitle())).Key(Keys.kbEsc)
            .Key(Keys.kbCtrlN).Do(() => Assert.IsType<NewThemeDialog>(h.Modal())).Key(Keys.kbEsc).Alt('X');
        h.Run();
    }

    // ── Unsaved changes: every route out ─────────────────────────────────────

    public static IEnumerable<object[]> RoutesOut() =>
    [
        ["Alt+X"], ["File menu Exit"], ["native close"], ["Ctrl+W"], ["close gadget"], ["Alt+F3"], ["New"], ["Open"], ["parent"],
    ];

    [Theory]
    [MemberData(nameof(RoutesOut))]
    public void Every_route_asks_and_cancel_leaves_the_document_intact(string route)
    {
        using var work = new Workspace();
        string other = work.Theme("other");
        using var h = Opened(work, out string file);
        string before = Read(file);
        EditorWindow? window = null;
        EditAccent(h).Do(() => window = h.Editor);
        Leave(h, route, other)
            .Do(() => Assert.Equal("Unsaved changes", h.ModalTitle()))
            .Key(Keys.kbEsc)
            .Do(() =>
            {
                Assert.Same(window, h.Editor);
                Assert.Equal(file, h.Editor.Session.Document.FilePath);
                Assert.Equal("modern-light", h.Editor.Session.Document.BaseThemeId);
                Assert.Equal("#123456", h.Editor.Session.Document.GetColor("colors.accent"));
                Assert.True(h.Editor.Session.IsDirty);
            })
            .Alt('X').Type("d");
        h.Run();
        Assert.Equal(before, Read(file));
    }

    private static DesignerHarness Leave(DesignerHarness h, string route, string other) => route switch
    {
        "Alt+X" => h.Alt('X'),
        "File menu Exit" => h.Alt('F').Type("x"),
        "native close" => h.Command(Tv.cmQuit),
        "Ctrl+W" => h.Key(Keys.kbCtrlW),
        "close gadget" => h.Click(() => h.Editor.MakeGlobal(new TPoint(3, 0))),
        "Alt+F3" => h.Key(Keys.kbAltF3),
        "New" => h.Key(Keys.kbCtrlN).Type("fresh").Key(Keys.kbEnter),
        "Open" => h.Key(Keys.kbF3).Type(other).Key(Keys.kbEnter),
        "parent" => h.Command(Cmd.ChangeParent).Key(Keys.kbDown).Key(Keys.kbEnter),
        _ => throw new ArgumentOutOfRangeException(nameof(route)),
    };

    [Theory]
    [InlineData("s", "#123456")]
    [InlineData("d", null)]
    public void Quit_saves_or_discards_as_answered(string answer, string? accent)
    {
        using var work = new Workspace();
        using var h = Opened(work, out string file);
        EditAccent(h).Alt('X').Type(answer);
        if (answer == "s") h.Do(() => Assert.Equal("Confirm", h.ModalTitle())).ClickButton("OK"); // first overwrite of an opened file
        h.Run();
        Assert.Equal(accent, Colour(file, "accent"));
    }

    [Fact]
    public void Declining_the_overwrite_stops_the_quit()
    {
        using var work = new Workspace();
        using var h = Opened(work, out string file);
        string before = Read(file);
        EditAccent(h).Alt('X').Type("s").Key(Keys.kbEsc)
            .Do(() => Assert.True(h.Editor.Session.IsDirty))
            .Alt('X').Type("d");
        h.Run();
        Assert.Equal(before, Read(file));
    }

    [Fact]
    public void A_failed_write_stops_the_quit_and_keeps_the_work()
    {
        using var work = new Workspace();
        using var h = Opened(work, out string file);
        EditAccent(h)
            .Do(() => File.SetAttributes(file, FileAttributes.ReadOnly))
            .Alt('X').Type("s").ClickButton("OK")
            .Do(() => Assert.Equal("Error", h.ModalTitle()))
            .Key(Keys.kbEsc)
            .Do(() =>
            {
                Assert.True(h.Editor.Session.IsDirty);
                Assert.Equal(file, h.Editor.Session.Document.FilePath);
                File.SetAttributes(file, FileAttributes.Normal);
            })
            .Alt('X').Type("d");
        h.Run();
        Assert.Null(Colour(file, "accent"));
    }

    [Fact]
    public void A_native_close_during_a_dialog_still_asks()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        EditAccent(h).Key(Keys.kbCtrlN).Command(Tv.cmQuit)
            .Do(() => Assert.Equal("Unsaved changes", h.ModalTitle()))
            .Key(Keys.kbEsc)
            .Do(() => Assert.True(h.Editor.Session.IsDirty))
            .Alt('X').Type("d");
        h.Run();
    }

    [Fact]
    public void A_native_close_during_the_question_cancels_it()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        EditAccent(h).Alt('X').Command(Tv.cmQuit)
            .Do(() =>
            {
                Assert.Null(h.Modal());
                Assert.True(h.Editor.Session.IsDirty);
            })
            .Alt('X').Type("d");
        h.Run();
    }

    [Fact]
    public void Closing_a_clean_theme_then_opening_again_works()
    {
        using var work = new Workspace();
        using var h = Opened(work, out string file);
        h.Click(() => h.Editor.MakeGlobal(new TPoint(3, 0)))
            .Do(() =>
            {
                Assert.Null(h.App.Editor);
                Assert.False(TView.CommandEnabled(Cmd.Save));
            })
            .Key(Keys.kbF3).Type(file).Key(Keys.kbEnter)
            .Do(() =>
            {
                Assert.Equal(file, h.Editor.Session.Document.FilePath);
                Assert.True(TView.CommandEnabled(Cmd.Save));
            })
            .Alt('X');
        h.Run();
    }

    // ── Editing ──────────────────────────────────────────────────────────────

    [Fact]
    public void An_invalid_colour_survives_navigation_blocks_save_and_esc_drops_it()
    {
        using var work = new Workspace();
        using var h = Opened(work, out string file);
        string before = Read(file);
        EditAccent(h, "#12G")
            .Key(Keys.kbEnter).Key(Keys.kbDown).Key(Keys.kbUp)
            .Do(() =>
            {
                Assert.Equal("#12G", h.Editor.Value.Data);
                Assert.True(h.Editor.Session.IsInvalid("colors.accent"));
                Assert.Contains("Invalid:", h.Screen());
            })
            .Key(Keys.kbF2).Do(() => Assert.Equal("Error", h.ModalTitle())).Key(Keys.kbEsc)
            .Key(Keys.kbShiftF9).Do(() => Assert.Equal("Error", h.ModalTitle())).Key(Keys.kbEsc)
            .Key(Keys.kbEsc)
            .Do(() =>
            {
                Assert.False(h.Editor.Session.HasErrors);
                Assert.False(h.Editor.Session.IsDirty);
            })
            .Alt('X');
        h.Run();
        Assert.Equal(before, Read(file));
    }

    [Fact]
    public void F4_resets_to_the_parent_and_a_stray_letter_does_not()
    {
        using var work = new Workspace();
        using var h = Opened(work, out string file);
        h.Key(Keys.kbCtrlF).Type("colors.panel").Key(Keys.kbEnter)
            .Type("rs")
            .Do(() => Assert.True(h.Editor.Session.Document.IsOverridden("colors.panel")))
            .Key(Keys.kbF4)
            .Do(() =>
            {
                Assert.False(h.Editor.Session.Document.IsOverridden("colors.panel"));
                Assert.Contains("inherited", h.Editor.StatusText);
            })
            .Key(Keys.kbF2).ClickButton("OK").Alt('X');
        h.Run();
        Assert.Null(Colour(file, "panel"));
    }

    [Fact]
    public void The_reset_button_works_by_mouse()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        h.Key(Keys.kbCtrlF).Type("colors.panel").Key(Keys.kbEnter)
            .ClickButton("Reset")
            .Do(() => Assert.False(h.Editor.Session.Document.IsOverridden("colors.panel")))
            .Alt('X').Type("d");
        h.Run();
    }

    [Fact]
    public void Groups_rows_and_swatches_navigate_by_keyboard_and_mouse()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        h.Alt('G').Key(Keys.kbDown).Key(Keys.kbDown) // All, Theme, Surfaces
            .Do(() => Assert.All(h.Editor.Rows, r => Assert.Equal("Surfaces", r.Group)))
            .Click(() => h.Editor.Properties.MakeGlobal(new TPoint(2, 2)))
            .Do(() => Assert.Equal("colors.panel", h.Editor.Current!.Key))
            .Click(() => h.Editor.SwatchOf("colors.panelBorder")!.MakeGlobal(new TPoint(0, 0)))
            .Do(() => Assert.Equal("colors.panelBorder", h.Editor.Current!.Key))
            .Alt('X');
        h.Run();
    }

    [Fact]
    public void The_swatches_show_the_exact_colour()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        EditAccent(h, "#123456")
            .Do(() =>
            {
                Swatch effective = DesignerHarness.Find<Swatch>(h.Editor).First(s => s.Colour == new TColorRGB(0x123456u));
                TPoint at = effective.MakeGlobal(new TPoint(0, 0));
                Assert.Equal(new TColorRGB(0x123456u), TScreen.ScreenBuffer!.GetChar((uint)at.x, (uint)at.y).BackgroundRgb);
            })
            .Alt('X').Type("d");
        h.Run();
    }

    [Fact]
    public void Name_is_editable_and_the_id_of_a_saved_theme_is_not()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        h.Do(() =>
            {
                Assert.Equal("id", h.Editor.Current!.Key);
                Assert.NotEqual(0, h.Editor.Value.state & Tv.sfDisabled);
            })
            .Key(Keys.kbEnter).Do(() => Assert.Contains("Save As", h.Editor.StatusText))
            .Key(Keys.kbDown).Key(Keys.kbEnter).Type("Renamed")
            .Do(() =>
            {
                Assert.Equal("Renamed", h.Editor.Session.Document.Name);
                Assert.Equal("Theme Designer - Renamed *", h.Editor.GetTitle(80));
            })
            .Alt('X').Type("d");
        h.Run();
    }

    [Fact]
    public void The_parent_row_opens_the_chooser_and_changes_inheritance()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        h.Key(Keys.kbDown, 3).Key(Keys.kbEnter)
            .Do(() => Assert.IsType<ParentDialog>(h.Modal()))
            .Key(Keys.kbDown).Key(Keys.kbEnter)
            .Do(() => Assert.Equal("modern-dark", h.Editor.Session.Document.BaseThemeId))
            .Alt('X').Type("d");
        h.Run();
    }

    [Fact]
    public void Revert_asks_then_restores()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        EditAccent(h).Command(Cmd.Revert)
            .Do(() => Assert.Equal("Confirm", h.ModalTitle()))
            .ClickButton("OK")
            .Do(() => Assert.False(h.Editor.Session.IsDirty))
            .Alt('X');
        h.Run();
    }

    // ── Preview ──────────────────────────────────────────────────────────────

    [Fact]
    public void Nothing_touches_the_theme_service_until_preview_is_asked()
    {
        using var work = new Workspace();
        var service = new RecordingService(Path.Combine(work.Root, "staging"));
        using var h = Opened(work, out _, service);
        EditAccent(h).Key(Keys.kbF2).ClickButton("OK").Alt('X');
        h.Run();
        Assert.Empty(service.Calls);
    }

    [Fact]
    public void Preview_asks_to_save_then_applies_and_closing_restores_the_editor_look()
    {
        using var work = new Workspace();
        var service = new RecordingService(Path.Combine(work.Root, "staging"));
        using var h = Opened(work, out string file, service);
        EditAccent(h).Key(Keys.kbShiftF9)
            .Do(() => Assert.Equal("Preview", h.ModalTitle()))
            .Key(Keys.kbEsc)
            .Do(() => Assert.Empty(service.Calls)) // Cancel: neither saved nor applied
            .Key(Keys.kbShiftF9).Key(Keys.kbEnter).ClickButton("OK")
            .Do(() =>
            {
                Assert.Equal("brand", service.ActiveThemeId);
                Assert.Equal("#123456", Colour(file, "accent"));
                Assert.Same(h.App.PreviewWindow, h.Window());
            })
            .Key(Keys.kbEsc)
            .Do(() =>
            {
                Assert.Null(h.App.PreviewWindow);
                Assert.Equal("modern-light", service.ActiveThemeId);
                Assert.Same(h.Editor, h.Window());
            })
            .Alt('X');
        h.Run();
    }

    [Theory]
    [InlineData("gadget")]
    [InlineData("button")]
    [InlineData("F8")]
    [InlineData("Alt+F3")]
    public void Every_way_of_closing_the_preview_restores_and_it_can_reopen(string how)
    {
        using var work = new Workspace();
        var service = new RecordingService(Path.Combine(work.Root, "staging"));
        using var h = Opened(work, out _, service);
        h.Key(Keys.kbShiftF9).Do(() => Assert.Equal("brand", service.ActiveThemeId));
        _ = how switch
        {
            "gadget" => h.Click(() => h.App.PreviewWindow!.MakeGlobal(new TPoint(3, 0))),
            "button" => h.ClickButton("Close"),
            "F8" => h.Key(Keys.kbF8),
            _ => h.Key(Keys.kbAltF3),
        };
        h.Do(() =>
            {
                Assert.Null(h.App.PreviewWindow);
                Assert.Equal("modern-light", service.ActiveThemeId);
            })
            .Key(Keys.kbShiftF9)
            .Do(() =>
            {
                Assert.NotNull(h.App.PreviewWindow);
                Assert.Equal("brand", service.ActiveThemeId);
            })
            .Alt('X');
        h.Run();
    }

    [Fact]
    public void A_removed_file_fails_the_preview_without_losing_document_or_theme()
    {
        using var work = new Workspace();
        var service = new RecordingService(Path.Combine(work.Root, "staging"));
        using var h = Opened(work, out string file, service);
        h.Key(Keys.kbShiftF9)
            .Do(() => File.Delete(file))
            .Key(Keys.kbShiftF9)
            .Do(() => Assert.Equal("Error", h.ModalTitle()))
            .Key(Keys.kbEsc)
            .Do(() =>
            {
                Assert.Equal("brand", service.ActiveThemeId);
                Assert.Equal(file, h.Editor.Session.Document.FilePath);
                Assert.NotNull(h.App.PreviewWindow);
            })
            .Alt('X');
        h.Run();
    }

    [Fact]
    public void Minimized_preview_comes_back_on_F9()
    {
        using var work = new Workspace();
        var service = new RecordingService(Path.Combine(work.Root, "staging"));
        using var h = Opened(work, out _, service);
        h.Key(Keys.kbShiftF9)
            .Command(Tv.cmMinimize)
            .Do(() => Assert.True(h.App.PreviewWindow!.IsMinimized))
            .Key(Keys.kbShiftF9)
            .Do(() => Assert.False(h.App.PreviewWindow!.IsMinimized))
            .Alt('X');
        h.Run();
    }

    // ── The remaining commands ───────────────────────────────────────────────

    [Fact]
    public void Browse_picks_a_folder_and_leaves_the_current_directory_alone()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        string target = Path.Combine(work.Root, "picked");
        Directory.CreateDirectory(target);
        string current = Directory.GetCurrentDirectory();
        h.Command(Cmd.SaveAs)
            .ClickButton("Browse...")
            .Do(() => Assert.IsType<TChDirDialog>(h.Modal()))
            .Alt('N').Type(target).Key(Keys.kbEnter)
            .Do(() =>
            {
                // The picker reports the folder as the operating system names it: on macOS the temporary folder
                // under /var is /private/var (a link), so the two names are compared as the folders they are.
                Assert.Equal(WithLinksResolved(target), WithLinksResolved(Assert.IsType<SaveAsDialog>(h.Modal()).FolderInput.Data),
                    ignoreCase: true);
                Assert.Equal(current, Directory.GetCurrentDirectory());
            })
            .Key(Keys.kbEsc).Alt('X');
        h.Run();
    }

    [Fact]
    public void The_editors_own_look_and_the_key_help_work_from_the_menus()
    {
        using var work = new Workspace();
        var service = new RecordingService(Path.Combine(work.Root, "staging"));
        using var h = Opened(work, out _, service);
        h.Alt('P').Type("d")
            .Do(() => Assert.Equal("modern-dark", service.ActiveThemeId))
            .Key(Keys.kbShiftF9)
            .Do(() => Assert.Equal("brand", service.ActiveThemeId))
            .Key(Keys.kbF8)
            .Do(() => Assert.Equal("modern-dark", service.ActiveThemeId)) // the chosen look is what comes back
            .Key(Keys.kbF1)
            .Do(() => Assert.Equal("Help", h.ModalTitle()))
            .Key(Keys.kbEsc)
            .Alt('X');
        h.Run();
    }

    // ── Layout ───────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(80, 25)]
    [InlineData(100, 30)]
    [InlineData(120, 37)]
    [InlineData(200, 60)]
    public void The_layout_fits_and_nothing_overlaps(ushort columns, ushort rows)
    {
        using var work = new Workspace();
        using var h = Opened(work, out _, columns: columns, rows: rows);
        h.Do(() => AssertLayout(h.Editor)).Alt('X');
        h.Run();
    }

    [Fact]
    public void Resizing_down_and_up_again_restores_the_layout()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        TRect initial = default;
        h.Do(() => initial = h.Editor.Properties.GetBounds())
            .Resize(80, 25).Do(() => AssertLayout(h.Editor))
            .Resize(40, 12)
            .Resize(120, 37)
            .Do(() =>
            {
                AssertLayout(h.Editor);
                Assert.Equal(initial, h.Editor.Properties.GetBounds());
            })
            .Alt('X');
        h.Run();
    }

    [Fact]
    public void Tab_visits_every_editor_control_and_comes_back()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        var seen = new HashSet<TView>();
        h.Key(Keys.kbDown); // the editable Name row
        for (int i = 0; i < 12; i++) h.Key(Keys.kbTab).Do(() => seen.Add(h.Editor.current!));
        h.Do(() =>
            {
                foreach (TView control in new TView[] { h.Editor.Find, h.Editor.Groups, h.Editor.Properties, h.Editor.Value, h.Editor.ProblemList })
                    Assert.Contains(control, seen);
                Assert.Equal(3, seen.OfType<TButton>().Count()); // Reset, Edit, Parent
            })
            .Alt('X');
        h.Run();
    }

    private static void AssertLayout(EditorWindow editor)
    {
        var views = new List<TView>();
        editor.ForEachView(v =>
        {
            // TV20e-8b-4: a colour's pairs and a property's text share a place, one of them hidden.
            // TV20e-8d-1: the swatches are in front of the table, on purpose.
            if (v is not TFrame and not RowSwatch && (v.state & Tv.sfVisible) != 0) views.Add(v);
        });
        foreach (TView view in views)
        {
            TRect r = view.GetBounds();
            Assert.True(r.a.x >= 1 && r.a.y >= 1 && r.b.x <= editor.size.x - 1 && r.b.y <= editor.size.y - 1 && r.b.x > r.a.x && r.b.y > r.a.y,
                $"{view.GetType().Name} {r.a.x},{r.a.y}-{r.b.x},{r.b.y} leaves {editor.size.x}x{editor.size.y}");
        }
        for (int i = 0; i < views.Count; i++)
            for (int j = i + 1; j < views.Count; j++)
            {
                TRect a = views[i].GetBounds(), b = views[j].GetBounds();
                bool apart = a.b.x <= b.a.x || b.b.x <= a.a.x || a.b.y <= b.a.y || b.b.y <= a.a.y;
                Assert.True(apart, $"{views[i].GetType().Name} {a.a.x},{a.a.y}-{a.b.x},{a.b.y} overlaps "
                    + $"{views[j].GetType().Name} {b.a.x},{b.a.y}-{b.b.x},{b.b.y}");
            }
    }
}
