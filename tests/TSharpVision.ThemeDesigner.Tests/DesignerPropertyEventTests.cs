using System.Globalization;
using System.Text.Json;
using TSharpVision.Constants;
using TSharpVision.Drivers.SDL.Themes;
using TSharpVision.ThemeDesigner.Dialogs;
using TSharpVision.ThemeDesigner.Editing;
using TSharpVision.ThemeDesigner.Views;
using Tv = TSharpVision.Constants.Views;

namespace TSharpVision.ThemeDesigner.Tests;

/// <summary>
/// TV20e-8b-1 Checkpoints C and D: metrics, decoration and typography through real TSharpVision events in the
/// application's own loops. No test calls a command handler.
/// </summary>
public sealed class DesignerPropertyEventTests
{
    private const string Absent = "system:tsv-no-such-font.ttf";
    private const string AbsentToo = "system:tsv-no-such-font-either.ttf";
    private const string ThirdAbsent = "system:tsv-no-third-font.ttf";
    private const ushort AltU = 0x1600;

    public static IEnumerable<object[]> EveryKey() => StyledThemeDocument.PropertyKeys.Select(k => new object[] { k });

    // TV20e-8b-3: the logo's keys need a file and an own logo; DesignerLogoTests edits them by their controls.
    public static IEnumerable<object[]> EveryStyleKey() =>
        StyledThemeDocument.PropertyKeys.Where(k => !k.StartsWith(ThemeProperties.LogoPrefix, StringComparison.Ordinal))
            .Select(k => new object[] { k });

    private static DesignerHarness Opened(Workspace work, out string file, string extra = "", RecordingService? service = null,
        ushort columns = 120, ushort rows = 37, string baseTheme = "modern-light")
    {
        file = work.Theme("brand", extra, baseTheme, "Brand");
        return new DesignerHarness(work.Root, service == null ? null : () => service, file, columns, rows);
    }

    private static DesignerHarness Select(DesignerHarness h, string key) =>
        // To the first match: a search keeps the focused row while it still matches (uiFont and uiFontSemibold).
        h.Key(Keys.kbCtrlF).Type(key).Key(Keys.kbEnter).Key(Keys.kbCtrlPgUp).Do(() => Assert.Equal(key, h.Editor.Current!.Key), $"select {key}");

    private static DesignerHarness TypeNumber(DesignerHarness h, string key, string text) =>
        Select(h, key).Key(Keys.kbEnter).Type(text);

    private static StyledThemeProperty Property(DesignerHarness h, string key) => h.Editor.Session.Document.GetProperty(key);

    private static JsonElement? Saved(string file, string key)
    {
        using JsonDocument json = JsonDocument.Parse(File.ReadAllBytes(file));
        // A root key (TV20-R2b: appearance) has no section; assets.logo.* has two levels.
        JsonElement at = json.RootElement;
        foreach (string name in key.Split('.'))
            if (at.ValueKind != JsonValueKind.Object || !at.TryGetProperty(name, out at)) return null;
        return at.Clone();
    }

    private static string[] SavedList(string file, string key) =>
        Saved(file, key)!.Value.EnumerateArray().Select(e => e.GetString()!).ToArray();

    private static DesignerHarness SaveAndQuit(DesignerHarness h) => h.Key(Keys.kbF2).ClickButton("OK").Alt('X');

    // ── Every key, by its own control ────────────────────────────────────────

    [Theory]
    [MemberData(nameof(EveryStyleKey))]
    public void Every_key_is_edited_by_its_own_control_saved_and_reset_with_F4(string key)
    {
        using var work = new Workspace();
        using var h = Opened(work, out string file);
        StyledThemeProperty start = StyledThemeDocument.Create("probe", "Probe", "", "modern-light", null).GetProperty(key);
        string expected;
        Select(h, key).Key(Keys.kbEnter);
        switch (start.Kind)
        {
            case StyledThemePropertyKind.Number:
                double number = start.Value is { } value && value.Number == start.Maximum ? start.Minimum!.Value : start.Maximum!.Value;
                expected = number.ToString("R", CultureInfo.InvariantCulture);
                h.Type(expected);
                break;
            case StyledThemePropertyKind.Choice:
                int at = start.Choices.ToList().IndexOf(start.Value!.Choice);
                int to = at + 1 < start.Choices.Count ? at + 1 : at - 1;
                expected = start.Choices[to];
                h.Do(() => Assert.IsType<ChoiceDialog>(h.Modal())).Key(to > at ? Keys.kbDown : Keys.kbUp).Key(Keys.kbEnter);
                break;
            default:
                expected = Absent;
                if (key == ThemeProperties.SemiboldKey)
                {
                    h.Key(Keys.kbEsc); // it needs the theme's own UI font
                    Select(h, ThemeProperties.UiFontKey).Key(Keys.kbEnter).Type(AbsentToo).Key(Keys.kbEnter);
                    Select(h, key).Key(Keys.kbEnter);
                }
                h.Do(() => Assert.IsType<FontDialog>(h.Modal())).Type(Absent).Key(Keys.kbEnter);
                break;
        }
        h.Do(() =>
            {
                StyledThemeProperty now = Property(h, key);
                Assert.True(now.IsOverridden && now.IsEdited);
                Assert.Equal(expected, now.Value!.ToString());
                Assert.True(h.Editor.Session.IsOwn(h.Editor.Current!));
                Assert.EndsWith("*", h.Editor.GetTitle(80));
                Assert.Equal("*•", SelectedRow.Status(h));
            })
            .Key(Keys.kbF2).ClickButton("OK")
            .Do(() =>
            {
                Assert.False(h.Editor.Session.IsDirty);
                JsonElement saved = Saved(file, key)!.Value;
                Assert.Equal(expected, saved.ValueKind == JsonValueKind.Number ? saved.GetRawText() : saved.GetString());
            })
            .Key(Keys.kbF4)
            .Do(() =>
            {
                StyledThemeProperty now = Property(h, key);
                Assert.False(now.IsOverridden);
                Assert.True(now.IsEdited);
                Assert.Contains("inherited", h.Editor.StatusText);
            })
            .Key(Keys.kbF2)
            .Do(() => Assert.Null(Saved(file, key)))
            .Alt('X');
        h.Run();
    }

    [Fact]
    public void A_new_theme_is_authored_in_all_three_sections_by_keyboard_alone()
    {
        using var work = new Workspace();
        using var h = new DesignerHarness(work.Root);
        h.Key(Keys.kbEnter).Type("shapes").Key(Keys.kbTab).Type("Shapes").Key(Keys.kbEnter);
        TypeNumber(h, "metrics.windowRadius", "12.5").Key(Keys.kbEnter);
        Select(h, "decoration.corners").Key(Keys.kbEnter).Key(Keys.kbDown).Key(Keys.kbEnter);
        Select(h, ThemeProperties.UiFontKey).Key(Keys.kbEnter).Type(Absent).Key(Keys.kbTab).Type(AbsentToo).Key(Keys.kbEnter)
            .Key(Keys.kbF2).Key(Keys.kbEnter)
            .Do(() => Assert.False(h.Editor.Session.IsDirty))
            .Alt('X');
        h.Run();

        string file = Path.Combine(work.Themes, "shapes", "theme.json");
        Assert.Equal(12.5, Saved(file, "metrics.windowRadius")!.Value.GetDouble());
        Assert.Equal("square", Saved(file, "decoration.corners")!.Value.GetString());
        Assert.Equal([Absent, AbsentToo], SavedList(file, ThemeProperties.UiFontKey));
    }

    // ── Navigation ───────────────────────────────────────────────────────────

    [Theory]
    [InlineData("Metrics", 11)]
    [InlineData("Decoration", 23)]
    [InlineData("  Frames", 8)]
    [InlineData("  Controls", 9)]
    [InlineData("  Menus", 4)]
    [InlineData("Typography", 15)]
    public void Each_section_is_reached_by_keyboard(string group, int count)
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        int down = ThemeProperties.Groups.ToList().IndexOf(group);
        h.Alt('G').Key(Keys.kbDown, down)
            .Do(() =>
            {
                Assert.Equal(count, h.Editor.Rows.Count);
                Assert.All(h.Editor.Rows, r => Assert.True(r.IsTyped && r.IsIn(group), r.Key));
            })
            .Key(Keys.kbEnter)
            .Do(() => Assert.Same(h.Editor.Properties, h.Editor.current))
            .Alt('X');
        h.Run();
    }

    [Fact]
    public void A_section_a_row_and_a_value_are_reached_by_mouse()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        int group = ThemeProperties.Groups.ToList().IndexOf("Metrics");
        h.Click(() => h.Editor.Groups.MakeGlobal(new TPoint(2, group - h.Editor.Groups.topItem)))
            .Click(() => h.Editor.Properties.MakeGlobal(new TPoint(2, 3)))
            .Do(() => Assert.Equal("metrics.borderWidth", h.Editor.Current!.Key))
            .Click(() => h.Editor.Value.MakeGlobal(new TPoint(h.Editor.Value.size.x - 2, 0)))
            .Key(Keys.kbBack).Type("3")
            .Do(() => Assert.Equal(3, Property(h, "metrics.borderWidth").Value!.Number))
            .Alt('X').Type("d");
        h.Run();
    }

    [Theory]
    [InlineData("metrics.", 11)]
    [InlineData("decoration.", 23)]
    [InlineData("typography.", 15)]
    [InlineData("Title weight", 1)]
    public void Find_reaches_the_new_properties_by_key_and_by_name(string text, int count)
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        h.Key(Keys.kbCtrlF).Type(text)
            .Do(() =>
            {
                Assert.Equal(count, h.Editor.Rows.Count);
                Assert.All(h.Editor.Rows, r => Assert.True(r.IsTyped));
            })
            .Key(Keys.kbEnter).Alt('X');
        h.Run();
    }

    [Fact]
    public void Own_values_and_unsaved_edits_list_typed_properties()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _, """ "decoration": { "buttons": "bevel" } """);
        TypeNumber(h, "metrics.borderWidth", "2").Key(Keys.kbEnter)
            .Alt('G').Key(Keys.kbCtrlPgDn) // Unsaved edits
            .Do(() => Assert.Equal("metrics.borderWidth", Assert.Single(h.Editor.Rows).Key))
            .Key(Keys.kbUp) // Own values
            .Do(() => Assert.Equal(["metrics.borderWidth", "decoration.buttons"], h.Editor.Rows.Select(r => r.Key)))
            .Alt('X').Type("d");
        h.Run();
    }

    // ── Numbers ──────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("metrics.controlRadius", "25")]
    [InlineData("metrics.controlRadius", "-1")]
    [InlineData("metrics.controlRadius", "2,5")]
    [InlineData("metrics.controlRadius", " 3")]
    [InlineData("metrics.controlRadius", "3px")]
    [InlineData("metrics.controlRadius", "NaN")]
    [InlineData("metrics.controlRadius", "Infinity")]
    [InlineData("metrics.controlRadius", "1e400")]
    [InlineData("metrics.focusRingWidth", "0")]
    [InlineData("typography.sizeScale", "0.5")]
    [InlineData("typography.titleOffset", "-")]
    public void An_invalid_number_is_kept_as_typed_blocks_save_and_preview_and_esc_restores(string key, string text)
    {
        using var work = new Workspace();
        var service = new RecordingService(Path.Combine(work.Root, "staging"));
        using var h = Opened(work, out string file, service: service);
        string before = File.ReadAllText(file);
        TypeNumber(h, key, text)
            .Key(Keys.kbEnter).Key(Keys.kbEnter) // out to the list and back in: still as typed
            .Do(() =>
            {
                Assert.Equal(text, h.Editor.Value.Data);
                Assert.True(h.Editor.Session.IsInvalid(key));
                Assert.Contains(key, h.Editor.Session.Problems.First(p => p.IsError).Text);
                Assert.Contains("Invalid:", h.Screen());
            })
            .Key(Keys.kbF2).Do(() => Assert.Equal("Error", h.ModalTitle())).Key(Keys.kbEsc)
            .Key(Keys.kbShiftF9).Do(() => Assert.Equal("Error", h.ModalTitle())).Key(Keys.kbEsc)
            .Do(() => Assert.Empty(service.Calls))
            .Key(Keys.kbEsc)
            .Do(() =>
            {
                Assert.False(h.Editor.Session.HasErrors);
                Assert.False(h.Editor.Session.IsDirty);
            })
            .Alt('X');
        h.Run();
        Assert.Equal(before, File.ReadAllText(file));
    }

    [Theory]
    [InlineData("", "5")]
    [InlineData(""" "metrics": { "controlRadius": 9 } """, "9")]
    public void Esc_on_an_invalid_number_undoes_its_valid_prefixes_too(string extra, string restored)
    {
        using var work = new Workspace();
        using var h = Opened(work, out _, extra);
        // "3" is a valid radius, "30" is not.
        TypeNumber(h, "metrics.controlRadius", "30")
            .Do(() => Assert.Equal(restored, Property(h, "metrics.controlRadius").Value!.ToString())) // never the prefix
            .Key(Keys.kbEsc)
            .Do(() =>
            {
                StyledThemeProperty now = Property(h, "metrics.controlRadius");
                Assert.Equal(restored, now.Value!.ToString());
                Assert.Equal(extra.Length > 0, now.IsOverridden);
                Assert.False(h.Editor.Session.IsDirty);
                Assert.Equal(restored, h.Editor.Value.Data);
            })
            .Alt('X');
        h.Run();
    }

    [Fact]
    public void Esc_restores_only_as_far_as_the_last_visit_of_the_field()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        TypeNumber(h, "metrics.controlRadius", "12")
            .Key(Keys.kbTab).Key(Keys.kbShiftTab) // away and back: 12 is what stands
            .Type("300")
            .Key(Keys.kbEsc)
            .Do(() => Assert.Equal(12, Property(h, "metrics.controlRadius").Value!.Number))
            .Alt('X').Type("d");
        h.Run();
    }

    [Fact]
    public void An_auto_metric_says_so_takes_a_number_and_goes_back_with_the_reset_button()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        Select(h, "metrics.windowRadius")
            .Do(() =>
            {
                Assert.Contains("Effective Auto (formula)", h.Screen());
                Assert.Contains("0 to 24 DIP", h.Screen());
                Assert.Equal("", h.Editor.Value.Data);
            })
            .Key(Keys.kbEnter).Type("10")
            .Do(() => Assert.Contains("Effective 10", h.Screen()))
            .Key(Keys.kbEnter)
            .ClickButton("Reset")
            .Do(() =>
            {
                Assert.Null(Property(h, "metrics.windowRadius").Value);
                Assert.False(h.Editor.Session.IsDirty);
            })
            .Alt('X');
        h.Run();
    }

    [Fact]
    public void An_explicit_value_equal_to_the_parent_is_shown_as_own_and_a_stray_letter_does_not_reset_it()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _, """ "metrics": { "controlRadius": 5 } """);
        Select(h, "metrics.controlRadius").Type("rs")
            .Do(() =>
            {
                Assert.Contains("Own = parent", h.Screen());
                Assert.True(Property(h, "metrics.controlRadius").IsOverridden);
            })
            .Key(Keys.kbF4)
            .Do(() => Assert.Equal("*", SelectedRow.Status(h)))
            .Alt('X').Type("d");
        h.Run();
    }

    // ── Choices ──────────────────────────────────────────────────────────────

    [Fact]
    public void A_choice_dialog_changes_nothing_until_it_is_confirmed()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        Select(h, "decoration.buttons").Key(Keys.kbEnter)
            .Key(Keys.kbDown, 2)
            .Do(() =>
            {
                Assert.Equal("flat", Property(h, "decoration.buttons").Value!.Choice);
                Assert.Contains("Raised 3D edges", h.Screen()); // each value's meaning
            })
            .Key(Keys.kbEsc)
            .Do(() =>
            {
                Assert.Null(h.Modal());
                Assert.False(h.Editor.Session.IsDirty);
            })
            .Key(Keys.kbEnter).Key(Keys.kbEnter) // OK on the value it has
            .Do(() => Assert.False(h.Editor.Session.IsDirty))
            .Key(Keys.kbEnter).Key(Keys.kbDown).ClickButton("Cancel")
            .Do(() => Assert.False(h.Editor.Session.IsDirty))
            .Alt('X');
        h.Run();
    }

    [Fact]
    public void The_choice_field_cannot_be_typed_into_and_a_click_opens_the_values()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        Select(h, "decoration.corners")
            .Key(Keys.kbTab)
            .Do(() => Assert.Same(h.Editor.Value, h.Editor.current))
            .Type("wavy").Type("a").Key(Keys.kbBack).Key(Keys.kbDel)
            .Do(() =>
            {
                Assert.Null(h.Modal()); // "a" is the Parent button's hotkey
                Assert.Same(h.Editor.Value, h.Editor.current);
                Assert.Equal("rounded", h.Editor.Value.Data);
                Assert.False(h.Editor.Session.IsDirty);
            })
            .Key(Keys.kbEnter) // from the field
            .Do(() => Assert.IsType<ChoiceDialog>(h.Modal()))
            .Key(Keys.kbEsc)
            .Click(() => h.Editor.Value.MakeGlobal(new TPoint(2, 0)))
            .Do(() => Assert.IsType<ChoiceDialog>(h.Modal()))
            .Click(() => ((ChoiceDialog)h.Modal()!).List.MakeGlobal(new TPoint(3, 1)))
            .ClickButton("OK")
            .Do(() =>
            {
                Assert.Equal("square", Property(h, "decoration.corners").Value!.Choice);
                Assert.Equal("square", h.Editor.Value.Data);
                Assert.Same(h.Editor.Properties, h.Editor.current);
            })
            .Alt('X').Type("d");
        h.Run();
    }

    [Fact]
    public void The_menu_opens_the_values_and_says_when_there_are_none()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        Select(h, "typography.rendering")
            .Alt('E').Type("c")
            .Do(() => Assert.IsType<ChoiceDialog>(h.Modal()))
            .Key(Keys.kbEsc);
        Select(h, "metrics.borderWidth")
            .Alt('E').Type("c")
            .Do(() =>
            {
                Assert.Null(h.Modal());
                Assert.Contains("Choose value", h.Editor.StatusText);
            })
            .Alt('X');
        h.Run();
    }

    [Theory]
    [InlineData("decoration.buttons", false)]
    [InlineData("decoration.buttons", true)]
    [InlineData(ThemeProperties.UiFontKey, false)]
    [InlineData(ThemeProperties.UiFontKey, true)]
    public void A_native_close_during_a_picker_is_safe(string key, bool dirty)
    {
        using var work = new Workspace();
        using var h = Opened(work, out string file);
        string before = File.ReadAllText(file);
        if (dirty) TypeNumber(h, "metrics.borderWidth", "2").Key(Keys.kbEnter);
        Select(h, key).Key(Keys.kbEnter);
        if (key == ThemeProperties.UiFontKey) h.Type(Absent);
        else h.Key(Keys.kbDown);
        h.Command(Tv.cmQuit);
        if (dirty) h.Do(() => Assert.Equal("Unsaved changes", h.ModalTitle())).Type("d");
        h.Run();
        Assert.Equal(before, File.ReadAllText(file));
    }

    // ── Fonts ────────────────────────────────────────────────────────────────

    [Fact]
    public void The_font_list_is_ordered_by_keyboard_and_by_mouse()
    {
        using var work = new Workspace();
        using var h = Opened(work, out string file,
            $$""" "typography": { "uiFont": ["{{Absent}}", "{{AbsentToo}}", "{{ThirdAbsent}}"] } """);
        Select(h, ThemeProperties.UiFontKey).Key(Keys.kbEnter)
            .Key(Keys.kbTab).Key(AltU) // the second, up
            .Do(() => Assert.Equal([AbsentToo, Absent], ((FontDialog)h.Modal()!).Slots.Take(2).Select(s => s.Data)))
            .Click(() => ((FontDialog)h.Modal()!).Slots[1].MakeGlobal(new TPoint(2, 0)))
            .ClickButton("Move down")
            .Key(Keys.kbEnter);
        SaveAndQuit(h);
        h.Run();
        Assert.Equal([AbsentToo, ThirdAbsent, Absent], SavedList(file, ThemeProperties.UiFontKey));
    }

    [Fact]
    public void A_bad_font_keeps_the_dialog_and_the_text_and_cancel_restores()
    {
        using var work = new Workspace();
        using var h = Opened(work, out string file, $$""" "typography": { "uiFont": "{{Absent}}" } """);
        string before = File.ReadAllText(file);
        Select(h, ThemeProperties.UiFontKey).Key(Keys.kbEnter)
            .Type("fonts/missing.ttf").Key(Keys.kbEnter)
            .Do(() =>
            {
                Assert.Equal("Error", h.ModalTitle());
                Assert.Contains("not found", h.Screen());
            })
            .Key(Keys.kbEsc)
            .Do(() => Assert.Equal("fonts/missing.ttf", ((FontDialog)h.Modal()!).Slots[0].Data))
            .Key(Keys.kbEsc)
            .Do(() =>
            {
                Assert.Equal([Absent], Property(h, ThemeProperties.UiFontKey).Value!.Fonts);
                Assert.False(h.Editor.Session.IsDirty);
            })
            .Alt('X');
        h.Run();
        Assert.Equal(before, File.ReadAllText(file));
    }

    [Fact]
    public void A_comma_never_becomes_a_list()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        Select(h, ThemeProperties.UiFontKey).Key(Keys.kbEnter)
            .Type("one.ttf,two.ttf").Key(Keys.kbEnter)
            .Do(() => Assert.Equal("Error", h.ModalTitle()))
            .Key(Keys.kbEsc).Key(Keys.kbEsc)
            .Do(() => Assert.Null(Property(h, ThemeProperties.UiFontKey).Value))
            .Alt('X');
        h.Run();
    }

    [Fact]
    public void A_font_already_in_the_theme_folder_is_referenced_by_its_path()
    {
        using var work = new Workspace();
        using var h = Opened(work, out string file);
        File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(file)!, "Brand Sans.ttf"), [0, 1, 0, 0, 0, 0, 0, 0]);
        Select(h, ThemeProperties.UiFontKey).Key(Keys.kbEnter).Type("Brand Sans.ttf").Key(Keys.kbEnter);
        SaveAndQuit(h);
        h.Run();
        Assert.Equal("Brand Sans.ttf", Saved(file, ThemeProperties.UiFontKey)!.Value.GetString());
    }

    [Fact]
    public void Use_cell_writes_the_cell_font()
    {
        using var work = new Workspace();
        using var h = Opened(work, out string file, $$""" "typography": { "uiFont": ["{{Absent}}", "{{AbsentToo}}"] } """);
        Select(h, ThemeProperties.UiFontKey).Key(Keys.kbEnter).ClickButton("Use cell").Key(Keys.kbEnter);
        SaveAndQuit(h);
        h.Run();
        Assert.Equal("cell", Saved(file, ThemeProperties.UiFontKey)!.Value.GetString());
    }

    [Fact]
    public void An_inherited_list_stays_inherited_on_OK_and_becomes_own_on_Make_own()
    {
        using var work = new Workspace();
        work.Theme("family", $$""" "typography": { "uiFont": ["{{Absent}}", "{{AbsentToo}}"] } """);
        using var h = Opened(work, out string file, baseTheme: "family");
        Select(h, ThemeProperties.UiFontKey)
            .Do(() => Assert.Contains("+1", h.Screen()))
            .Key(Keys.kbEnter).Key(Keys.kbEnter)
            .Do(() => Assert.False(h.Editor.Session.IsDirty))
            .Key(Keys.kbEnter).ClickButton("Make own")
            .Do(() => Assert.True(Property(h, ThemeProperties.UiFontKey).IsOverridden));
        SaveAndQuit(h);
        h.Run();
        Assert.Equal([Absent, AbsentToo], SavedList(file, ThemeProperties.UiFontKey));
    }

    [Fact]
    public void Semibold_explains_that_it_needs_an_own_ui_font()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        Select(h, ThemeProperties.SemiboldKey).Key(Keys.kbEnter).Type(Absent).Key(Keys.kbEnter)
            .Do(() => Assert.Equal("Error", h.ModalTitle()))
            .Key(Keys.kbEsc).Key(Keys.kbEsc)
            .Do(() => Assert.False(h.Editor.Session.IsDirty))
            .Alt('X');
        h.Run();
    }

    [Fact]
    public void A_font_conflict_blocks_save_and_its_finding_jumps_to_the_property()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _,
            $$""" "typography": { "uiFont": "{{Absent}}", "uiFontSemibold": "{{AbsentToo}}" } """);
        Select(h, ThemeProperties.UiFontKey).Key(Keys.kbF4)
            .Do(() => Assert.Contains(h.Editor.Session.Problems, p => p.IsError && p.Key == ThemeProperties.SemiboldKey))
            .Key(Keys.kbF2).Do(() => Assert.Equal("Error", h.ModalTitle())).Key(Keys.kbEsc)
            .Alt('O').Key(Keys.kbEnter) // the first finding
            .Do(() =>
            {
                Assert.Equal(ThemeProperties.SemiboldKey, h.Editor.Current!.Key);
                Assert.Contains("Invalid: see Validation", h.Screen());
            })
            .Key(Keys.kbF4)
            .Do(() => Assert.False(h.Editor.Session.HasErrors))
            .Alt('X').Type("d");
        h.Run();
    }

    // ── Unsaved changes, parent, preview ─────────────────────────────────────

    [Theory]
    [InlineData("Alt+X")]
    [InlineData("Ctrl+W")]
    [InlineData("native close")]
    public void A_typed_edit_is_protected_like_a_colour(string route)
    {
        using var work = new Workspace();
        using var h = Opened(work, out string file);
        string before = File.ReadAllText(file);
        Select(h, "decoration.shadows").Key(Keys.kbEnter).Key(Keys.kbDown).Key(Keys.kbEnter);
        _ = route switch
        {
            "Alt+X" => h.Alt('X'),
            "Ctrl+W" => h.Key(Keys.kbCtrlW),
            _ => h.Command(Tv.cmQuit),
        };
        h.Do(() => Assert.Equal("Unsaved changes", h.ModalTitle()))
            .Key(Keys.kbEsc)
            .Do(() => Assert.Equal("hard", Property(h, "decoration.shadows").Value!.Choice))
            .Alt('X').Type("d");
        h.Run();
        Assert.Equal(before, File.ReadAllText(file));
    }

    [Fact]
    public void Revert_restores_all_three_sections()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        TypeNumber(h, "metrics.borderWidth", "3").Key(Keys.kbEnter);
        Select(h, "decoration.fields").Key(Keys.kbEnter).Key(Keys.kbDown).Key(Keys.kbEnter);
        TypeNumber(h, "typography.sizeScale", "0.8").Key(Keys.kbEnter)
            .Alt('E').Type("v").ClickButton("OK")
            .Do(() =>
            {
                Assert.False(h.Editor.Session.IsDirty);
                Assert.Equal("1", h.Editor.Value.Data); // the field follows
            })
            .Alt('X');
        h.Run();
    }

    [Fact]
    public void A_parent_change_keeps_own_values_and_refreshes_inherited_ones()
    {
        using var work = new Workspace();
        work.Theme("shapes", """ "metrics": { "controlRadius": 11, "borderWidth": 3 } """);
        using var h = Opened(work, out _, """ "metrics": { "borderWidth": 2 } """);
        Select(h, "metrics.controlRadius")
            .Command(Cmd.ChangeParent).Key(Keys.kbDown, 2).Key(Keys.kbEnter)
            .Do(() =>
            {
                Assert.Equal("shapes", h.Editor.Session.Document.BaseThemeId);
                Assert.Equal("11", h.Editor.Value.Data);
                Assert.Equal(2, Property(h, "metrics.borderWidth").Value!.Number);
            })
            .Alt('X').Type("d");
        h.Run();
    }

    [Fact]
    public void A_typed_edit_previews_only_after_saving_and_F8_restores()
    {
        using var work = new Workspace();
        var service = new RecordingService(Path.Combine(work.Root, "staging"));
        using var h = Opened(work, out string file, service: service);
        TypeNumber(h, "metrics.windowRadius", "14").Key(Keys.kbShiftF9)
            .Do(() => Assert.Equal("Preview", h.ModalTitle()))
            .Key(Keys.kbEsc)
            .Do(() =>
            {
                Assert.Empty(service.Calls);
                Assert.Null(Saved(file, "metrics.windowRadius"));
            })
            .Key(Keys.kbShiftF9).Key(Keys.kbEnter).ClickButton("OK")
            .Do(() =>
            {
                Assert.Equal("brand", service.ActiveThemeId);
                Assert.Equal(14, Saved(file, "metrics.windowRadius")!.Value.GetDouble());
            })
            .Key(Keys.kbF8)
            .Do(() => Assert.Equal("modern-light", service.ActiveThemeId))
            .Alt('X');
        h.Run();
    }

    // ── Help and layout ──────────────────────────────────────────────────────

    [Fact]
    public void Shift_F1_explains_the_selected_property_with_its_values()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _, columns: 80, rows: 25);
        Select(h, "decoration.windowButtonPlacement").Key(Keys.kbShiftF1)
            .Do(() =>
            {
                string screen = h.Screen();
                Assert.Equal("Information", h.ModalTitle());
                Assert.Contains("decoration.windowButtonPlacement", screen);
                foreach (string value in new[] { "center:", "edge:", "frame:", "left:" }) Assert.Contains(value, screen);
            })
            .Key(Keys.kbEsc).Alt('X');
        h.Run();
    }

    [Theory]
    [MemberData(nameof(EveryKey))]
    public void The_whole_explanation_fits_in_a_dialog_at_80x25(string key)
    {
        using var work = new Workspace();
        using var h = Opened(work, out _, columns: 80, rows: 25);
        PropertyHelp help = PropertyHelp.Find(key)!;
        Select(h, key).Key(Keys.kbShiftF1)
            .Do(() => Assert.Contains(help.Explain().Split(' ', '\n')[^1], ModalText(h)))
            .Key(Keys.kbEsc).Alt('X');
        h.Run();
    }

    [Theory]
    [InlineData(80, 25)]
    [InlineData(100, 30)]
    [InlineData(120, 37)]
    [InlineData(200, 60)]
    public void Every_property_is_readable_and_nothing_overlaps(ushort columns, ushort rows)
    {
        using var work = new Workspace();
        using var h = Opened(work, out _, columns: columns, rows: rows);
        foreach (string key in StyledThemeDocument.PropertyKeys)
            Select(h, key).Do(() => AssertReadable(h, key, columns), key);
        h.Alt('X').Run();
    }

    [Theory]
    [MemberData(nameof(EveryStyleKey))]
    public void Each_picker_shows_its_whole_content_at_80x25(string key)
    {
        using var work = new Workspace();
        using var h = Opened(work, out _, columns: 80, rows: 25);
        StyledThemeProperty property = StyledThemeDocument.Create("probe", "Probe", "", "modern-light", null).GetProperty(key);
        if (property.Kind == StyledThemePropertyKind.Number) return;
        Select(h, key).Key(Keys.kbEnter)
            .Do(() =>
            {
                TWindow dialog = h.Modal()!;
                TRect bounds = dialog.GetBounds();
                Assert.True(bounds.a.x >= 0 && bounds.a.y >= 0 && bounds.b.x <= h.App.DeskTop!.size.x && bounds.b.y <= h.App.DeskTop.size.y,
                    $"{bounds.a.x},{bounds.a.y}-{bounds.b.x},{bounds.b.y}");
                AssertLayout(dialog);
                string screen = h.Screen();
                Assert.Contains("OK", screen);
                Assert.Contains("Cancel", screen);
                foreach (string value in property.Choices)
                {
                    Assert.Contains(value, screen);
                    Assert.Contains(PropertyHelp.Find(key)!.Values.First(v => v.Name == value).Meaning, screen);
                }
            })
            .Key(Keys.kbEsc).Alt('X');
        h.Run();
    }

    [Fact]
    public void Resizing_with_a_typed_property_selected_keeps_it_editable_and_laid_out()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        Select(h, "metrics.horizontalScrollBarThickness")
            .Resize(80, 25).Do(() => AssertReadable(h, "metrics.horizontalScrollBarThickness", 80))
            .Resize(40, 12)
            .Resize(200, 60).Do(() => AssertReadable(h, "metrics.horizontalScrollBarThickness", 200))
            .Resize(80, 25)
            .Key(Keys.kbEnter).Type("8")
            .Do(() => Assert.Equal(8, Property(h, "metrics.horizontalScrollBarThickness").Value!.Number))
            .Alt('X').Type("d");
        h.Run();
    }

    [Fact]
    public void Colour_rows_get_their_swatch_layout_back()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        var swatches = new List<TRect>();
        Select(h, "colors.accent")
            .Do(() => swatches.AddRange(DesignerHarness.Find<Swatch>(h.Editor).Select(s => s.GetBounds())));
        Select(h, "metrics.controlRadius");
        Select(h, "colors.accent")
            .Do(() => Assert.Equal(swatches, DesignerHarness.Find<Swatch>(h.Editor).Select(s => s.GetBounds())))
            .Alt('X');
        h.Run();
    }

    // The line under the table, then the editor below it: the left half, then the right one, each from top to bottom.
    private static string Panel(DesignerHarness h)
    {
        EditorWindow editor = h.Editor;
        string[] screen = h.Screen().Split('\n');
        TPoint window = editor.MakeGlobal(new TPoint(0, 0));
        int left = editor.Properties.origin.x, right = editor.size.x - 2;
        int split = left + Math.Max(31, (right - left) * 2 / 5);
        Heading heading = DesignerHarness.Find<Heading>(editor).Single();
        int beside = Math.Max(split, left + heading.Caption.Length + 1); // TV20e-8d-1b: the key is never cut
        int top = heading.origin.y, bottom = editor.ProblemList.origin.y - 1;
        var parts = new List<string> { Row(top, left, beside) };
        for (int y = editor.Value.origin.y; y < bottom; y++) parts.Add(Row(y, left, split));
        for (int y = top; y < bottom; y++) parts.Add(Row(y, beside + 1, right));
        return string.Join(' ', parts);

        string Row(int y, int from, int to) => screen[window.y + y].Substring(window.x + from, to - from).Trim();
    }

    private static string ModalText(DesignerHarness h)
    {
        TWindow dialog = h.Modal()!;
        TPoint from = dialog.MakeGlobal(new TPoint(1, 1));
        string[] screen = h.Screen().Split('\n');
        return string.Join(' ', Enumerable.Range(from.y, dialog.size.y - 2).Select(y => screen[y].Substring(from.x, dialog.size.x - 2).Trim()));
    }

    private static void AssertReadable(DesignerHarness h, string key, int columns)
    {
        AssertLayout(h.Editor);
        StyledThemeProperty property = Property(h, key);
        PropertyHelp help = PropertyHelp.Find(key)!;
        string panel = string.Join(' ', Panel(h).Split(' ', StringSplitOptions.RemoveEmptyEntries));

        Assert.StartsWith(key + " ", panel);
        Assert.Contains("Reset", panel);
        Assert.Equal("", SelectedRow.Status(h)); // inherited
        switch (property.Kind)
        {
            case var _ when key.StartsWith(ThemeProperties.LogoPrefix, StringComparison.Ordinal) && key != ThemeProperties.LogoPathKey:
                Assert.Contains("Set Logo file first", panel); // TV20e-8b-3: this theme has no logo of its own
                break;
            case StyledThemePropertyKind.Asset:
                Assert.Contains("Enter or click to import", panel);
                break;
            case StyledThemePropertyKind.Number:
                Assert.Contains(string.Create(CultureInfo.InvariantCulture, $"{property.Minimum} to {property.Maximum} {help.Unit}"), panel);
                break;
            case StyledThemePropertyKind.Choice:
                Assert.Contains($"{property.Choices.Count} values", panel);
                break;
            default:
                Assert.Contains("Enter or click to edit", panel);
                break;
        }
        if (help.WhenUnset != "-" && property.Value == null) Assert.Contains($"Effective {help.WhenUnset}", panel);

        // At the default size the whole explanation; at any supported size never a cut one.
        if (columns >= 120) Assert.Contains(string.Join(' ', help.Detail.Split(' ', StringSplitOptions.RemoveEmptyEntries)), panel);
        else Assert.True(panel.Contains(help.Summary) || panel.Contains(help.Detail), $"{key}: {panel}");
    }

    private static void AssertLayout(TGroup group)
    {
        var views = new List<TView>();
        group.ForEachView(v =>
        {
            // TV20e-8b-4: a colour's pairs and a property's text share a place, one of them hidden.
            // TV20e-8d-1: the swatches are in front of the table, on purpose.
            if (v is not TFrame and not RowSwatch && (v.state & Tv.sfVisible) != 0) views.Add(v);
        });
        foreach (TView view in views)
        {
            TRect r = view.GetBounds();
            Assert.True(r.a.x >= 1 && r.a.y >= 1 && r.b.x <= group.size.x - 1 && r.b.y <= group.size.y - 1 && r.b.x > r.a.x && r.b.y > r.a.y,
                $"{view.GetType().Name} {r.a.x},{r.a.y}-{r.b.x},{r.b.y} leaves {group.size.x}x{group.size.y}");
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
