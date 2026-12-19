using TSharpVision.Constants;
using TSharpVision.ThemeDesigner.Dialogs;
using TSharpVision.ThemeDesigner.Editing;
using TSharpVision.ThemeDesigner.Preview;
using TSharpVision.ThemeDesigner.Views;
using static TSharpVision.ThemeDesigner.Tests.ColourScript;

namespace TSharpVision.ThemeDesigner.Tests;

/// <summary>TV20-R2d-B: the Cell grid note (A3), the status after typing a value (A4), whole validation messages (A5).</summary>
public sealed class DesignerFeedbackR2dBTests
{
    private const string Radius = "metrics.controlRadius";

    private static DesignerHarness Opened(Workspace work, string extra = "", ushort columns = 120, ushort rows = 37) =>
        new(work.Root, null, work.Theme("brand", extra), columns, rows);

    private static DesignerHarness EnterValue(DesignerHarness h, string text) =>
        h.Alt('V').Do(() => h.Editor.Value.SelectAll(true), "select the value").Type(text);

    // ── A3 ───────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(true, "applied", true, false, "own grid")]
    [InlineData(true, "pending", true, false, "being checked")]
    [InlineData(true, "refused", true, false, "refused, base cell")]
    [InlineData(true, "unavailable", true, false, "unavailable")]
    [InlineData(true, "applied", false, false, "not drawn yet")]
    [InlineData(true, "refused", false, false, "not drawn yet")]
    [InlineData(true, null, false, false, "not rendered yet")]
    [InlineData(true, null, false, true, "not rendered yet")]
    [InlineData(false, "not requested", true, false, "base font's cell")]
    [InlineData(true, "applied", true, true, "Last valid state: font grid")]
    [InlineData(false, "applied", true, true, "Last valid state: font grid")]
    [InlineData(true, "refused", true, true, "Last valid state: base cell")]
    public void The_cell_grid_note_says_what_became_of_the_setting(bool wanted, string? state, bool current, bool stale, string says)
    {
        string note = PreviewNotes.CellGrid(wanted, state, current, stale);
        Assert.Contains(says, note);
        Assert.InRange(note.Length, 1, 39); // the docked window's line
        if (state != "applied" || !current || stale) Assert.DoesNotContain("own grid", note);
    }

    [Fact]
    public void Without_a_report_the_note_does_not_claim_a_font_grid()
    {
        using var work = new Workspace();
        using var h = Opened(work, """ "typography": { "cellGrid": "font" } """);
        Select(h, "typography.cellGrid").Key(Keys.kbF9)
            .Do(() => { })
            .Do(() =>
            {
                Assert.DoesNotContain("own grid", h.App.Live.Window!.NoteText); // no GPU here: it says that
                Assert.Equal("Font grid set; not rendered yet.",
                    PreviewNotes.For(h.Editor.Session.Document, "typography.cellGrid", true, true));
            })
            .Key(Keys.kbF8).Alt('X');
        h.Run();
    }

    // ── A4 ───────────────────────────────────────────────────────────────────

    [Fact]
    public void A_value_typed_after_a_dropped_entry_is_reported_like_one_from_a_dialog()
    {
        using var work = new Workspace();
        using var h = Opened(work);
        Select(h, Radius);
        EnterValue(h, "9999")
            .Do(() => Assert.Contains("not a valid value", h.Editor.StatusText))
            .Key(Keys.kbEsc)
            .Do(() =>
            {
                Assert.Equal("The invalid entry was dropped.", h.Editor.StatusText);
                Assert.False(h.Editor.Session.IsDirty);
            });
        EnterValue(h, "9").Key(Keys.kbEnter)
            .Do(() =>
            {
                Assert.Equal("Control corner radius: 9. Not saved yet.", h.Editor.StatusText);
                Assert.Contains("Control corner radius: 9. Not saved yet.", h.Screen());
                Assert.True(h.Editor.Session.IsDirty);
                Assert.True(h.Editor.Session.IsOwn(h.Editor.Current!));
            })
            .Key(Keys.kbCtrlZ)
            .Do(() =>
            {
                Assert.StartsWith("Undo: Control corner radius", h.Editor.StatusText);
                Assert.Contains("As saved", h.Editor.StatusText);
                Assert.False(h.Editor.Session.IsOwn(h.Editor.Current!));
            })
            .Key(Keys.kbCtrlY)
            .Do(() => Assert.StartsWith("Redo: Control corner radius", h.Editor.StatusText))
            .Key(Keys.kbCtrlZ).Alt('X');
        h.Run();
    }

    [Fact]
    public void Entering_the_saved_value_again_is_as_saved_and_reading_a_value_reports_nothing()
    {
        using var work = new Workspace();
        using var h = Opened(work, """ "metrics": { "controlRadius": 7 } """);
        string before = "";
        Select(h, Radius).Do(() => before = h.Editor.StatusText)
            .Alt('V').Key(Keys.kbHome).Key(Keys.kbEnter)
            .Do(() => Assert.Equal(before, h.Editor.StatusText)); // nothing typed
        EnterValue(h, "8").Do(() => Assert.Equal("Control corner radius: 8. Not saved yet.", h.Editor.StatusText));
        EnterValue(h, "7").Key(Keys.kbEnter)
            .Do(() =>
            {
                Assert.Equal("Control corner radius: 7. As saved.", h.Editor.StatusText);
                Assert.False(h.Editor.Session.IsDirty);
            });
        Select(h, "colors.accent");
        EnterValue(h, "#C04020").Do(() => Assert.Contains("#C04020. Not saved yet.", h.Editor.StatusText));
        Select(h, "name");
        EnterValue(h, "Other").Do(() => Assert.Equal("Name changed. Not saved yet.", h.Editor.StatusText))
            .Alt('X').Key((ushort)'d');
        h.Run();
    }

    // ── A5 ───────────────────────────────────────────────────────────────────

    // Fixtures of the static rules: no pixel face (TW06), a UI font without a bold (TW08), fontOnly (TW10).
    private const string Long = """ "typography": { "cellFont": ["system:consola.ttf"], "cellGrid": "font", "graphicGlyphs": "fontOnly", "boldSynthesis": "none", "uiFont": ["system:segoeui.ttf"] } """;

    private static string Joined(IEnumerable<string> rows) => string.Join(' ', rows.Select(r => r.Trim()));

    [Theory]
    [InlineData(120, 37, true)]
    [InlineData(80, 25, false)]
    public void Every_message_is_whole_in_its_dialog_and_Enter_still_goes_to_the_property(ushort columns, ushort rows, bool preview)
    {
        using var work = new Workspace();
        using var h = Opened(work, Long, columns, rows);
        if (preview) h.Key(Keys.kbF9);
        h.Do(() =>
        {
            IReadOnlyList<Problem> problems = h.Editor.Session.Problems;
            int[] typography = [.. Enumerable.Range(0, problems.Count).Where(i => problems[i].Text.StartsWith("typography.", StringComparison.Ordinal))];
            Assert.True(typography.Length >= 3, string.Join('\n', problems.Select(p => p.Text)));
            Assert.Contains(typography, i => problems[i].Text.Length > h.Editor.ProblemList.size.x);
        });
        for (int n = 0; n < 3; n++)
        {
            int nth = n, index = -1;
            string key = "", status = "";
            h.Alt('O').Do(() =>
            {
                IReadOnlyList<Problem> problems = h.Editor.Session.Problems;
                index = Enumerable.Range(0, problems.Count).Where(i => problems[i].Text.StartsWith("typography.", StringComparison.Ordinal)).ElementAt(nth);
                h.Editor.ProblemList.FocusItem(index);
                (key, status) = (h.Editor.Current!.Key, h.Editor.StatusText);
            })
            .Key(Keys.kbCtrlL).Do(() =>
            {
                var dialog = Assert.IsType<MessageDialog>(h.Modal());
                Problem problem = h.Editor.Session.Problems[index];
                Assert.Equal(problem.Text, Joined(dialog.Rows));
                Assert.All(dialog.Rows, row => Assert.True(row.Length < dialog.List.size.x, row)); // nothing cut
                Assert.Equal(problem.IsNote ? "Validation note" : "Validation warning", h.ModalTitle());
                AssertLayout(dialog);
            })
            .Key(Keys.kbEnter).Do(() =>
            {
                Assert.Null(h.Modal());
                Assert.Equal(index, h.Editor.ProblemList.focused);
                Assert.Equal((key, status), (h.Editor.Current!.Key, h.Editor.StatusText)); // reading changes nothing
                Assert.True(h.Editor.ProblemList.GetState(Constants.Views.sfFocused));
            })
            .Key(Keys.kbEnter).Do(() => Assert.Equal(h.Editor.Session.Problems[index].Key, h.Editor.Current!.Key))
            .Key(Keys.kbCtrlL).Do(() => Assert.IsType<MessageDialog>(h.Modal())) // the same message, from the property
            .Key(Keys.kbEsc);
        }
        h.Alt('X').Run();
    }

    [Fact]
    public void A_message_of_any_length_scrolls_to_its_last_word()
    {
        string text = "typography.cellGrid: " + string.Join(' ', Enumerable.Range(1, 400).Select(i => $"word{i}")) + "\nthe-last-line "
            + new string('x', 200);
        var dialog = new MessageDialog(new TPoint(78, 23), new Problem(true, text));
        try
        {
            Assert.True(dialog.size.y <= 23 && dialog.size.x <= 76);
            Assert.True(dialog.Rows.Count > dialog.List.size.y);
            Assert.Contains("word400", Joined(dialog.Rows));
            Assert.Equal(200, string.Concat(dialog.Rows).Count(c => c == 'x'));
            dialog.List.FocusItem(dialog.Rows.Count - 1);
            Assert.InRange(dialog.List.focused, dialog.List.topItem, dialog.List.topItem + dialog.List.size.y - 1);
            Assert.Equal("Validation error", dialog.GetTitle(short.MaxValue));
        }
        finally { dialog.ShutDown(); }
    }

    [Fact]
    public void A_message_in_wide_characters_is_wrapped_by_cells()
    {
        string wide = string.Concat(Enumerable.Repeat("\u6f22\u5b57", 60));
        var dialog = new MessageDialog(new TPoint(78, 23), new Problem(true, $"name: '{wide}' is not valid"));
        try
        {
            Assert.All(dialog.Rows, row => Assert.True(Cells.Width(row) < dialog.List.size.x, row));
            Assert.Equal(120, string.Concat(dialog.Rows).Count(c => c is '\u6f22' or '\u5b57'));
        }
        finally { dialog.ShutDown(); }
    }

    [Fact]
    public void An_error_is_shown_whole_from_the_menu_and_without_a_theme_there_is_no_command()
    {
        using var work = new Workspace();
        using var h = Opened(work);
        Select(h, Radius);
        EnterValue(h, "9999").Key(Keys.kbEnter).Alt('O').Do(() => h.Editor.ProblemList.FocusItem(0))
            .Alt('E').Key((ushort)'m')
            .Do(() =>
            {
                Assert.Equal("Validation error", h.ModalTitle());
                Assert.Contains("9999", Joined(Assert.IsType<MessageDialog>(h.Modal()).Rows));
                Assert.True(h.Editor.Session.IsInvalid(Radius)); // the entry stays as typed
            })
            .Key(Keys.kbEsc).Key(Keys.kbEsc)
            .Key(Keys.kbCtrlW).Key((ushort)'d')
            .Do(() => { })
            .Do(() => Assert.False(TView.CommandEnabled(Cmd.WholeMessage)))
            .Alt('X');
        h.Run();
    }
}
