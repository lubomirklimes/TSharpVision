using System.Globalization;
using System.Text.Json;
using TSharpVision.Constants;
using TSharpVision.Drivers.SDL.Themes;
using TSharpVision.ThemeDesigner.Dialogs;
using TSharpVision.ThemeDesigner.Editing;
using TSharpVision.ThemeDesigner.Preview;

namespace TSharpVision.ThemeDesigner.Tests;

/// <summary>
/// TV20-R2b (R2A-N04, OD-R2-3): the R1e typography keys and appearance through the Designer's real editors, in the
/// application's own loop: the choice dialog and the inline number field, Esc, own and inherited display, F4, undo,
/// redo, save, reopen and the value the loader resolves. Also the static typography warnings and notes in the
/// Validation list. No test sets a value on the document directly.
/// </summary>
public sealed class DesignerTypographyEventTests
{
    private const string Parent = "family";

    // The parent sets a value other than the format's default for each key, so its child inherits something visible.
    private const string ParentValues = """
        "appearance": "dark",
        "typography": { "graphicGlyphs": "fontPreferred", "pixelScaling": "uniform", "pixelGridWidth": 8,
            "pixelGridHeight": 16, "boldSynthesis": "none", "cellGrid": "font" }
        """;

    private static string Child(Workspace work, string extra = "")
    {
        work.Theme(Parent, ParentValues);
        return work.Theme("brand", extra, Parent, "Brand");
    }

    private static DesignerHarness Select(DesignerHarness h, string key) =>
        h.Key(Keys.kbCtrlF).Type(key).Key(Keys.kbEnter).Key(Keys.kbCtrlPgUp)
            .Do(() => Assert.Equal(key, h.Editor.Current!.Key), $"select {key}");

    private static StyledThemeProperty Property(DesignerHarness h, string key) => h.Editor.Session.Document.GetProperty(key);

    private static string Row(DesignerHarness h) => h.Editor.Properties.GetText(h.Editor.Properties.focused, int.MaxValue);

    private static JsonElement? Saved(string file, string key)
    {
        using JsonDocument json = JsonDocument.Parse(File.ReadAllBytes(file));
        JsonElement at = json.RootElement;
        foreach (string name in key.Split('.'))
            if (at.ValueKind != JsonValueKind.Object || !at.TryGetProperty(name, out at)) return null;
        return at.Clone();
    }

    private static string? SavedText(string file, string key) =>
        Saved(file, key) is { } value ? value.ValueKind == JsonValueKind.Number ? value.GetRawText() : value.GetString() : null;

    // What a reader of the file resolves, through the driver's own loader and its parent.
    private static StyledThemeProperty Reopened(string file, string key) => StyledThemeDocument.Open(file).GetProperty(key);

    // The selected row as inherited from the parent, unchanged.
    private static void AssertInherited(DesignerHarness h, string key, string parentValue)
    {
        StyledThemeProperty now = Property(h, key);
        Assert.False(now.IsOverridden, key);
        Assert.Equal(parentValue, now.Value!.ToString());
        Assert.Equal(parentValue, now.InheritedValue!.ToString());
        Assert.False(h.Editor.Session.IsOwn(h.Editor.Current!));
        Assert.Equal("Inherited", h.Editor.Session.Source(h.Editor.Current!));
        Assert.Contains("Inherited", Row(h));
        Assert.Equal(parentValue, h.Editor.Value.Data);
    }

    private static void AssertOwn(DesignerHarness h, string key, string value, string status)
    {
        StyledThemeProperty now = Property(h, key);
        Assert.True(now.IsOverridden, key);
        Assert.Equal(value, now.Value!.ToString());
        Assert.True(h.Editor.Session.IsOwn(h.Editor.Current!));
        Assert.Equal("Own", h.Editor.Session.Source(h.Editor.Current!));
        Assert.Equal(status, SelectedRow.Status(h));
        Assert.Equal(value, h.Editor.Value.Data);
    }

    // ── Choices: the choice dialog ───────────────────────────────────────────

    [Theory]
    [InlineData("typography.graphicGlyphs", "fontPreferred", "fontOnly", true)]
    [InlineData("typography.pixelScaling", "uniform", "independent", true)]
    [InlineData("typography.boldSynthesis", "none", "auto", false)]
    [InlineData("typography.cellGrid", "font", "base", false)]
    [InlineData("appearance", "dark", "light", false)]
    public void A_choice_is_edited_cancelled_undone_saved_reopened_and_reset_by_its_dialog(string key, string parentValue,
        string ownValue, bool down)
    {
        using var work = new Workspace();
        string file = Child(work);
        ushort step = down ? Keys.kbDown : Keys.kbUp;

        using (var h = new DesignerHarness(work.Root, null, file))
        {
            Select(h, key)
                .Do(() =>
                {
                    AssertInherited(h, key, parentValue);
                    Assert.Equal("", SelectedRow.Status(h));
                    Assert.Contains("Enter or click", h.Screen());
                })
                // The field takes no text: a choice cannot be typed, so nothing invalid reaches the theme.
                .Key(Keys.kbTab).Type("wavy")
                .Do(() =>
                {
                    Assert.Null(h.Modal());
                    Assert.Equal(parentValue, h.Editor.Value.Data);
                    Assert.False(h.Editor.Session.IsDirty);
                })
                .Key(Keys.kbEnter) // from the field: the values
                .Do(() => Assert.IsType<ChoiceDialog>(h.Modal()))
                .Key(step).Key(Keys.kbEsc) // cancel
                .Do(() =>
                {
                    Assert.Null(h.Modal());
                    AssertInherited(h, key, parentValue);
                    Assert.False(h.Editor.Session.IsDirty);
                })
                .Key(Keys.kbEnter)
                .Do(() => Assert.IsType<ChoiceDialog>(h.Modal()))
                .Key(step).Key(Keys.kbEnter) // confirm
                .Do(() =>
                {
                    AssertOwn(h, key, ownValue, "*•");
                    Assert.True(Property(h, key).IsEdited);
                    Assert.EndsWith("*", h.Editor.GetTitle(80));
                })
                .Key(Keys.kbCtrlZ)
                .Do(() =>
                {
                    AssertInherited(h, key, parentValue);
                    Assert.False(h.Editor.Session.IsDirty);
                })
                .Key(Keys.kbCtrlY)
                .Do(() => AssertOwn(h, key, ownValue, "*•"))
                .Key(Keys.kbF2).ClickButton("OK")
                .Do(() =>
                {
                    Assert.False(h.Editor.Session.IsDirty);
                    Assert.Equal(ownValue, SavedText(file, key));
                    AssertOwn(h, key, ownValue, " •");
                })
                .Alt('X');
            h.Run();
        }

        StyledThemeProperty saved = Reopened(file, key);
        Assert.True(saved.IsOverridden);
        Assert.Equal(ownValue, saved.Value!.ToString());
        Assert.Equal(parentValue, saved.InheritedValue!.ToString());

        using (var h = new DesignerHarness(work.Root, null, file))
        {
            Select(h, key)
                .Do(() => AssertOwn(h, key, ownValue, " •"))
                .Key(Keys.kbF4)
                .Do(() =>
                {
                    AssertInherited(h, key, parentValue);
                    Assert.Equal("*", SelectedRow.Status(h));
                    Assert.Contains("inherited", h.Editor.StatusText);
                })
                .Key(Keys.kbCtrlZ)
                .Do(() => AssertOwn(h, key, ownValue, " •"))
                .Key(Keys.kbCtrlY)
                .Do(() => AssertInherited(h, key, parentValue))
                .Key(Keys.kbF2).ClickButton("OK")
                .Do(() => Assert.Null(Saved(file, key)))
                .Alt('X');
            h.Run();
        }

        StyledThemeProperty reset = Reopened(file, key);
        Assert.False(reset.IsOverridden);
        Assert.Equal(parentValue, reset.Value!.ToString());
    }

    // ── Numbers: the inline field ────────────────────────────────────────────

    [Theory]
    [InlineData("typography.pixelGridWidth", "8")]
    [InlineData("typography.pixelGridHeight", "16")]
    public void A_pixel_grid_number_is_validated_cancelled_undone_saved_reopened_and_reset_in_its_field(string key,
        string parentValue)
    {
        using var work = new Workspace();
        string file = Child(work);
        StyledThemeProperty probe = StyledThemeDocument.Create("probe", "Probe", "", "modern-light", null).GetProperty(key);
        Assert.True(probe.IsInteger);
        string tooLarge = (probe.Maximum!.Value + 1).ToString(CultureInfo.InvariantCulture);
        string tooSmall = (probe.Minimum!.Value - 1).ToString(CultureInfo.InvariantCulture);
        const string own = "12";

        using (var h = new DesignerHarness(work.Root, null, file))
        {
            Select(h, key).Do(() =>
            {
                AssertInherited(h, key, parentValue);
                Assert.Contains(string.Create(CultureInfo.InvariantCulture, $"{probe.Minimum} to {probe.Maximum}"), h.Screen());
            });
            foreach (string invalid in new[] { "4.5", tooLarge, tooSmall, "8px" })
            {
                Select(h, key).Key(Keys.kbEnter).Type(invalid)
                    .Do(() =>
                    {
                        Assert.True(h.Editor.Session.IsInvalid(key), invalid);
                        Assert.Equal(invalid, h.Editor.Value.Data);
                        Problem error = h.Editor.Session.Problems.First(p => p.IsError);
                        Assert.Equal(key, error.Key);
                        Assert.Contains("whole number", error.Text);
                        Assert.Equal(parentValue, Property(h, key).Value!.ToString()); // the theme keeps its value
                        Assert.False(Property(h, key).IsOverridden);
                        Assert.Contains("Invalid:", h.Screen());
                    }, $"invalid {invalid}")
                    .Key(Keys.kbF2).Do(() => Assert.Equal("Error", h.ModalTitle())).Key(Keys.kbEsc) // save is blocked
                    .Key(Keys.kbEsc) // drop the entry
                    .Do(() =>
                    {
                        Assert.False(h.Editor.Session.HasErrors);
                        Assert.False(h.Editor.Session.IsDirty);
                        AssertInherited(h, key, parentValue);
                    }, $"dropped {invalid}");
            }
            // Esc without an entry steps back to the list and changes nothing.
            Select(h, key).Key(Keys.kbEnter)
                .Do(() => Assert.Same(h.Editor.Value, h.Editor.current))
                .Key(Keys.kbEsc)
                .Do(() =>
                {
                    Assert.Same(h.Editor.Properties, h.Editor.current);
                    AssertInherited(h, key, parentValue);
                    Assert.False(h.Editor.Session.IsDirty);
                });
            Select(h, key).Key(Keys.kbEnter).Type(own).Key(Keys.kbEnter)
                .Do(() =>
                {
                    AssertOwn(h, key, own, "*•");
                    Assert.Contains("Own", Row(h));
                })
                .Key(Keys.kbCtrlZ)
                .Do(() =>
                {
                    AssertInherited(h, key, parentValue);
                    Assert.False(h.Editor.Session.IsDirty);
                })
                .Key(Keys.kbCtrlY)
                .Do(() => AssertOwn(h, key, own, "*•"))
                .Key(Keys.kbF2).ClickButton("OK")
                .Do(() =>
                {
                    Assert.Equal(own, SavedText(file, key));
                    AssertOwn(h, key, own, " •");
                })
                .Alt('X');
            h.Run();
        }

        StyledThemeProperty saved = Reopened(file, key);
        Assert.True(saved.IsOverridden);
        Assert.Equal(12, saved.Value!.Number);
        Assert.Equal(parentValue, saved.InheritedValue!.ToString());

        using (var h = new DesignerHarness(work.Root, null, file))
        {
            Select(h, key)
                .Do(() => AssertOwn(h, key, own, " •"))
                .Key(Keys.kbF4)
                .Do(() =>
                {
                    AssertInherited(h, key, parentValue);
                    Assert.Equal("*", SelectedRow.Status(h));
                })
                .Key(Keys.kbCtrlZ)
                .Do(() => AssertOwn(h, key, own, " •"))
                .Key(Keys.kbCtrlY)
                .Do(() => AssertInherited(h, key, parentValue))
                .Key(Keys.kbF2).ClickButton("OK")
                .Do(() => Assert.Null(Saved(file, key)))
                .Alt('X');
            h.Run();
        }

        StyledThemeProperty reset = Reopened(file, key);
        Assert.False(reset.IsOverridden);
        Assert.Equal(parentValue, reset.Value!.ToString());
    }

    // ── Appearance is metadata ───────────────────────────────────────────────

    [Fact]
    public void Appearance_is_listed_with_the_theme_metadata_and_says_it_changes_no_rendering()
    {
        using var work = new Workspace();
        string file = Child(work);
        int theme = ThemeProperties.Groups.ToList().IndexOf(ThemeProperties.Metadata);
        using var h = new DesignerHarness(work.Root, null, file, 120, 37);
        h.Alt('G').Key(Keys.kbDown, theme)
            .Do(() => Assert.Equal(["id", "name", "description", "baseTheme", "appearance"], h.Editor.Rows.Select(r => r.Key)));
        Select(h, "appearance")
            .Do(() =>
            {
                Assert.Contains("nothing reads it", h.Screen());
                Assert.Equal("Not a visual property.", PreviewNotes.For(h.Editor.Session.Document, "appearance", true, true));
            })
            .Key(Keys.kbShiftF1)
            .Do(() =>
            {
                string screen = h.Screen();
                Assert.Equal("Information", h.ModalTitle());
                Assert.Contains("descriptive", screen);
                Assert.Contains("version 2.0", screen);
            })
            .Key(Keys.kbEsc).Alt('X');
        h.Run();
    }

    [Fact]
    public void The_reserved_close_button_color_says_it_has_no_effect()
    {
        using var work = new Workspace();
        string file = work.Theme("brand", "", "modern-light", "Brand");
        using var h = new DesignerHarness(work.Root, null, file, 120, 37);
        Select(h, ThemeProperties.CloseButtonKey)
            .Do(() => Assert.StartsWith("Reserved", PreviewNotes.For(h.Editor.Session.Document, ThemeProperties.CloseButtonKey, true, true)))
            .Key(Keys.kbShiftF1)
            .Do(() =>
            {
                Assert.Equal("Information", h.ModalTitle());
                string screen = h.Screen();
                Assert.Contains("A reserved compatibility token with no rendering effect", screen);
                Assert.Contains("in version 2.0", screen);
            })
            .Key(Keys.kbEsc).Alt('X');
        h.Run();
    }

    // ── Validation: typography warnings and notes ───────────────────────────

    [Fact]
    public void A_typography_warning_is_listed_by_its_key_and_Enter_selects_its_row()
    {
        using var work = new Workspace();
        string file = work.Theme("brand", """ "typography": { "pixelGridWidth": 8 } """, "modern-light", "Brand");
        using var h = new DesignerHarness(work.Root, null, file);
        h.Do(() =>
            {
                Problem first = h.Editor.Session.Problems[0];
                Assert.True(first.IsWarning, first.Text);
                Assert.Equal("typography.pixelGridWidth", first.Key);
                Assert.StartsWith("typography.pixelGridWidth: 8 is declared without pixelGridHeight", first.Text);
                Assert.Contains("fix: set pixelGridHeight", first.Text);
                Assert.NotEqual("typography.pixelGridWidth", h.Editor.Current?.Key);
                Assert.False(h.Editor.Session.HasErrors); // a warning never blocks saving
            })
            .Alt('O').Key(Keys.kbEnter)
            .Do(() =>
            {
                Assert.Equal("typography.pixelGridWidth", h.Editor.Current!.Key);
                Assert.Contains("Warning typography.pixelGridWidth", h.Screen());
            });
        // Completing the grid clears this warning (TW01 then says the grid has no TrueType font to apply to).
        Select(h, "typography.pixelGridHeight").Key(Keys.kbEnter).Type("16").Key(Keys.kbEnter)
            .Do(() => Assert.DoesNotContain(h.Editor.Session.Problems, p => p.Text.Contains("is declared without", StringComparison.Ordinal)))
            .Alt('X').Type("d");
        h.Run();
    }

    [Fact]
    public void A_typography_note_is_shown_as_a_note_without_its_prefix_and_Enter_selects_its_row()
    {
        using var work = new Workspace();
        string file = work.Theme("brand", """ "typography": { "uiFont": "cell", "boldSynthesis": "none" } """,
            "modern-light", "Brand");
        using var h = new DesignerHarness(work.Root, null, file);
        h.Do(() =>
            {
                Problem note = Assert.Single(h.Editor.Session.Problems, p => p.Key == "typography.boldSynthesis");
                Assert.True(note.IsNote);
                Assert.False(note.IsWarning);
                Assert.StartsWith("typography.boldSynthesis: none turns synthetic bold off", note.Text);
                Assert.DoesNotContain(h.Editor.Session.Problems, p => p.Text.StartsWith("note: ", StringComparison.Ordinal));
                Assert.Same(note, h.Editor.Session.Problems[^1]); // notes come last
            })
            .Alt('O').Key(Keys.kbCtrlPgDn).Key(Keys.kbEnter)
            .Do(() =>
            {
                Assert.Equal("typography.boldSynthesis", h.Editor.Current!.Key);
                Assert.Contains("Note    typography.boldSynthesis", h.Screen());
            });
        // Bold synthesis auto removes the note.
        Select(h, "typography.boldSynthesis").Key(Keys.kbEnter).Key(Keys.kbUp).Key(Keys.kbEnter)
            .Do(() => Assert.DoesNotContain(h.Editor.Session.Problems, p => p.Key == "typography.boldSynthesis"))
            .Alt('X').Type("d");
        h.Run();
    }

    [Fact]
    public void Inherited_typography_findings_name_the_parent_that_declares_the_value()
    {
        using var work = new Workspace();
        string file = Child(work);
        using var h = new DesignerHarness(work.Root, null, file);
        h.Do(() =>
            {
                IReadOnlyList<Problem> problems = h.Editor.Session.Problems;
                // cellGrid font without a cell font falls back: a warning, even when inherited.
                Problem grid = Assert.Single(problems, p => p.Key == "typography.cellGrid");
                Assert.True(grid.IsWarning, grid.Text);
                Assert.StartsWith($"typography.cellGrid: font (from '{Parent}')", grid.Text);
                // An inherited graphicGlyphs without a cell font only has no effect: a note the child cannot fix.
                Problem glyphs = Assert.Single(problems, p => p.Key == "typography.graphicGlyphs");
                Assert.True(glyphs.IsNote, glyphs.Text);
                Assert.Contains($"(from '{Parent}')", glyphs.Text);
                Assert.False(h.Editor.Session.HasErrors);
            })
            .Alt('X');
        h.Run();
    }

    [Fact]
    public void The_session_maps_document_notes_to_notes_linked_to_their_row()
    {
        var session = new EditSession(StyledThemeDocument.Create("x", "X", "", "modern-light", null), overwriteConfirmed: false);
        ThemeProperty bold = ThemeProperties.Rows.Single(r => r.Key == "typography.boldSynthesis");
        ThemeProperty font = ThemeProperties.Rows.Single(r => r.Key == ThemeProperties.UiFontKey);
        Assert.DoesNotContain(session.Problems, p => p.Key == bold.Key);
        Assert.Null(session.SetFonts(font, ["cell"])); // the cell font has no semibold file
        Assert.Null(session.Choose(bold, "none"));

        Assert.Contains(session.Document.Warnings, w => w.StartsWith("note: typography.boldSynthesis: ", StringComparison.Ordinal));
        Problem note = Assert.Single(session.Problems, p => p.Key == bold.Key);
        Assert.True(note.IsNote && !note.IsError && !note.IsWarning);
        Assert.StartsWith("typography.boldSynthesis: none turns synthetic bold off", note.Text); // own value: no (from ...)
        Assert.DoesNotContain(session.Problems, p => p.Text.StartsWith("note: ", StringComparison.Ordinal));

        // Back to auto: the note goes.
        Assert.Null(session.Choose(bold, "auto"));
        Assert.DoesNotContain(session.Problems, p => p.Key == bold.Key);
    }
}
