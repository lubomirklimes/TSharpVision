using System.Text.Json;
using TSharpVision.Constants;
using TSharpVision.Drivers.SDL.Themes;
using TSharpVision.ThemeDesigner.Dialogs;
using TSharpVision.ThemeDesigner.Editing;
using TSharpVision.ThemeDesigner.Views;
using static TSharpVision.ThemeDesigner.Tests.ColourScript;
using Tv = TSharpVision.Constants.Views;

namespace TSharpVision.ThemeDesigner.Tests;

/// <summary>TV20e-8b-4: the list's colour states, the 16-colour table and the contrast pairs in context.</summary>
public sealed class DesignerColourWorkflowTests
{
    private static DesignerHarness Opened(Workspace work, out string file, string extra = "", ushort columns = 120, ushort rows = 37)
    {
        file = work.Theme("brand", extra, name: "Brand");
        return new DesignerHarness(work.Root, openPath: file, columns: columns, rows: rows);
    }

    private static PaletteDialog Table(DesignerHarness h) => Assert.IsType<PaletteDialog>(h.Modal());

    private static string RowOf(DesignerHarness h, string key)
    {
        int index = h.Editor.Rows.ToList().FindIndex(row => row.Key == key);
        TPoint at = h.Editor.Properties.MakeGlobal(new TPoint(0, index - h.Editor.Properties.topItem));
        return h.Screen().Split('\n')[at.y].Substring(at.x, h.Editor.Properties.size.x);
    }

    // ── States, reset, selection ─────────────────────────────────────────────

    [Fact]
    public void The_list_says_the_four_states_by_mark_and_word()
    {
        using var work = new Workspace();
        string same = StyledThemeDocument.Create("x", "X", "", "modern-light", null).GetColor("colors.accentHover")!;
        using var h = Opened(work, out _, $$""" "colors": { "accent": "#654321", "accentHover": "{{same}}" } """);
        Select(h, Accent)
            .Do(() =>
            {
                Assert.EndsWith(" Own", RowOf(h, Accent).TrimEnd());
                Assert.Contains("Own = parent", RowOf(h, "colors.accentHover"));
                Assert.Contains("Inherited", RowOf(h, "colors.accentPressed"));
                Assert.Equal(" •", SelectedRow.Status(h));
                Assert.DoesNotContain("own value", h.Screen()); // no second telling under the table
                Assert.DoesNotContain("! invalid", h.Screen());
            })
            .Key(Keys.kbEnter).Type("#123456").Key(Keys.kbEnter)
            .Do(() =>
            {
                Assert.StartsWith(" *•", RowOf(h, Accent));
                Assert.Equal("*•", SelectedRow.Status(h));
            })
            .Key(Keys.kbF4)
            .Do(() =>
            {
                Assert.StartsWith(" *", RowOf(h, Accent));
                Assert.Contains("Inherited", RowOf(h, Accent));
                Assert.Equal("*", SelectedRow.Status(h));
            })
            .Alt('X').Type("d").Run();
    }

    [Fact]
    public void A_narrow_screen_keeps_the_key_and_the_worst_pair()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _, """ "colors": { "link": "#FFFFF0" } """, columns: 80, rows: 25);
        Select(h, "colors.link")
            .Do(() =>
            {
                string screen = h.Screen();
                Assert.Contains("colors.link", screen);
                Assert.Contains("low 1.0", screen);
                Assert.Contains("on list", screen);
                Assert.Contains("Enter: picker, all pairs", screen);
            });
        Select(h, "cellPalette.green")
            .Do(() => Assert.Contains("F7: table, Keep cell use", h.Screen()))
            .Alt('X').Run();
    }

    [Fact]
    public void The_selection_survives_edit_reset_undo_and_redo_outside_a_search()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        const string key = "colors.buttonText";
        int group = ThemeProperties.Groups.ToList().IndexOf("Buttons");
        int row = ThemeProperties.Rows.Where(r => r.IsIn("Buttons")).ToList().FindIndex(r => r.Key == key);
        h.Alt('G').Key(Keys.kbDown, group).Key(Keys.kbEnter).Key(Keys.kbDown, row)
            .Do(() => Assert.Equal(key, h.Editor.Current!.Key))
            .Key(Keys.kbEnter).Type("#101010").Key(Keys.kbEnter).Do(Stays)
            .Key(Keys.kbF4).Do(Stays)
            .Key(Keys.kbCtrlZ).Do(Stays)
            .Key(Keys.kbCtrlY).Do(Stays)
            .Key(Keys.kbCtrlZ).Key(Keys.kbCtrlZ).Do(Stays)
            .Alt('X').Run();

        void Stays()
        {
            Assert.Equal(key, h.Editor.Current!.Key);
            Assert.True(h.Editor.Rows.All(r => r.IsIn("Buttons")));
        }
    }

    [Fact]
    public void A_search_that_finds_nothing_gives_the_selection_back()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        Select(h, "colors.link")
            .Key(Keys.kbCtrlF).Type("zzz")
            .Do(() => Assert.Null(h.Editor.Current))
            .Key(Keys.kbBack, 3)
            .Do(() => Assert.Equal("colors.link", h.Editor.Current!.Key))
            .Alt('X').Run();
    }

    [Fact]
    public void Walking_the_groups_keeps_the_focus_in_them_while_the_pairs_come_and_go()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        h.Alt('G');
        foreach (string _ in ThemeProperties.Groups)
            h.Do(() => Assert.Same(h.Editor.Groups, h.Editor.current)).Key(Keys.kbDown);
        h.Alt('X').Run();
    }

    // ── Pairs in the editor ──────────────────────────────────────────────────

    [Theory]
    [InlineData(120, 37)]
    [InlineData(96, 30)]
    public void The_pairs_panel_shows_the_documents_ratios_and_leads_to_the_other_colour(ushort columns, ushort rows)
    {
        using var work = new Workspace();
        using var h = Opened(work, out _, """ "colors": { "link": "#FFFFF0" } """, columns, rows);
        Select(h, "colors.link")
            .Do(() =>
            {
                StyledThemeContrast pair = h.Editor.Session.Document.GetContrast()!.Single(p => p.ForegroundKey == "colors.link");
                Assert.NotEqual(0, h.Editor.Pairs.state & Tv.sfVisible);
                Assert.Contains(ContrastReport.Number(pair.Ratio), h.Editor.Pairs.GetText(0, 80));
                Assert.Contains("on list", h.Editor.Pairs.GetText(0, 80));
                Assert.Contains("needs 4.5: help link", h.Screen());
            })
            .Alt('T').Key(Keys.kbEnter)
            .Do(() =>
            {
                Assert.Equal("colors.list", h.Editor.Current!.Key);
                Assert.Contains("link / list", h.Editor.StatusText);
            })
            .Key(Keys.kbEnter)
            .Do(() => Assert.Contains("List", Picker(h).GetTitle(80)))
            .Key(Keys.kbEsc).Alt('X').Run();
    }

    [Fact]
    public void The_pairs_follow_the_threshold_of_each_role()
    {
        EditSession session = new(StyledThemeDocument.Create("x", "X", "", "modern-light", null), false);
        IReadOnlyList<StyledThemeContrast> pairs = session.Document.GetContrast()!;
        Assert.Equal(1.5, ContrastReport.Of(pairs, "colors.textDisabled").Min(pair => pair.Minimum));
        Assert.Equal(3, Assert.Single(ContrastReport.Of(pairs, "colors.focusRing")).Minimum);
        Assert.Equal("note", ContrastReport.Verdict(ContrastReport.Of(pairs, "colors.focusRing")[0]));
    }

    [Theory]
    [InlineData(80, 25)]
    [InlineData(96, 30)]
    [InlineData(100, 30)]
    [InlineData(120, 37)]
    [InlineData(200, 60)]
    public void The_editor_stays_laid_out_with_any_colour(ushort columns, ushort rows)
    {
        using var work = new Workspace();
        using var h = Opened(work, out _, columns: columns, rows: rows);
        foreach (string key in new[] { "colors.hotkeyOnAccent", "colors.desktop", "colors.separator", "cellPalette.lightMagenta" })
            Select(h, key).Do(() => AssertLayout(h.Editor), key);
        h.Resize(80, 25).Do(() => AssertLayout(h.Editor))
            .Resize(120, 37).Do(() => AssertLayout(h.Editor))
            .Alt('X').Run();
    }

    // ── A candidate changes nothing ──────────────────────────────────────────

    [Fact]
    public void Trying_a_value_changes_no_key_no_history_and_no_redo()
    {
        EditSession session = new(StyledThemeDocument.Create("x", "X", "", "modern-light", null), false);
        ThemeProperty first = ThemeProperties.Rows.First(row => row.IsColour);
        Assert.True(session.Commit(first, new ColourCandidate("#101010")));
        session.Undo();
        Assert.True(session.CanRedo);
        string?[] before = [.. StyledThemeDocument.ColorKeys.Select(session.Document.GetColor)];

        foreach (ThemeProperty row in ThemeProperties.Rows.Where(r => r.IsColour))
        {
            Assert.True(session.Try(row, new ColourCandidate("#123456")).IsValid, row.Key);
            Assert.Equal(!row.IsCell, session.Try(row, new ColourCandidate("#12345680")).IsValid); // the schema's rule
            Assert.True(session.Try(row, new ColourCandidate(null, Inherit: true)).IsValid);
            Assert.False(session.Try(row, new ColourCandidate("#12")).IsValid);
        }

        Assert.Equal(before, StyledThemeDocument.ColorKeys.Select(session.Document.GetColor));
        Assert.True(session.CanRedo);
        Assert.False(session.CanUndo);
        Assert.Equal(["colors.desktop"], session.Redo());
    }

    [Fact]
    public void A_trial_measures_what_OK_then_gives()
    {
        EditSession session = new(StyledThemeDocument.Create("x", "X", "", "modern-dark", null), false);
        ThemeProperty link = ThemeProperties.Rows.Single(row => row.Key == "colors.link");
        ColourTrial trial = session.Try(link, new ColourCandidate("#33445580"));
        Assert.True(session.Commit(link, new ColourCandidate("#33445580")));
        Assert.Equal(trial.Pairs!.Select(p => p.Ratio), session.Document.GetContrast()!.Select(p => p.Ratio));
    }

    // ── The table of 16 ──────────────────────────────────────────────────────

    [Theory]
    [InlineData(80, 25)]
    [InlineData(80, 23)]
    [InlineData(120, 37)]
    public void The_table_shows_all_16_names_indices_and_values_together(ushort columns, ushort rows)
    {
        using var work = new Workspace();
        using var h = Opened(work, out _, columns: columns, rows: rows);
        h.Key(Keys.kbF7)
            .Do(() =>
            {
                AssertLayout(Table(h));
                string text = ModalText(h);
                ThemeProperty[] cells = [.. ThemeProperties.Rows.Where(row => row.IsCell)];
                Assert.Equal(16, cells.Length);
                for (int i = 0; i < cells.Length; i++)
                {
                    Assert.Contains($"{i,2} {cells[i].Key["cellPalette.".Length..]}", text);
                    Assert.Contains(Colour(h, cells[i].Key)!, text);
                    TPoint at = Table(h).Grid.MakeGlobal(Table(h).Grid.SwatchOf(i));
                    Assert.Equal(Colours.Shown(Colour(h, cells[i].Key), null), TScreen.ScreenBuffer!.GetChar((uint)at.x, (uint)at.y).BackgroundRgb);
                }
                Assert.Contains("One index colors many classic attributes", text);
            })
            .Key(Keys.kbEsc)
            .Do(() => Assert.False(h.Editor.Session.IsDirty))
            .Alt('X').Run();
    }

    [Fact]
    public void Arrows_move_in_rows_and_columns_and_stop_at_the_edges()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        h.Key(Keys.kbF7);
        Step(Keys.kbLeft, 0);
        Step(Keys.kbUp, 0);
        Step(Keys.kbRight, 1);
        Step(Keys.kbDown, 5);
        Step(Keys.kbDown, 9);
        Step(Keys.kbDown, 13);
        Step(Keys.kbDown, 13);
        Step(Keys.kbEnd, 15);
        Step(Keys.kbRight, 15);
        Step(Keys.kbUp, 11);
        Step(Keys.kbLeft, 10);
        Step(Keys.kbHome, 0);
        h.Key(Keys.kbEsc).Alt('X').Run();

        void Step(ushort key, int expected) => h.Key(key).Do(() => Assert.Equal(expected, Table(h).Grid.Focused));
    }

    [Fact]
    public void Enter_in_the_table_edits_that_colour_and_leaves_it_selected()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        h.Key(Keys.kbF7).Key(Keys.kbDown).Key(Keys.kbRight, 2).Key(Keys.kbEnter)
            .Do(() =>
            {
                Assert.Contains("Brown", Picker(h).GetTitle(80));
                Assert.Empty(DesignerHarness.Find<PaletteDialog>(h.App.DeskTop!)); // not one over the other
            })
            .Type("#705000").Key(Keys.kbEnter)
            .Do(() =>
            {
                Assert.Equal("cellPalette.brown", h.Editor.Current!.Key);
                Assert.Equal("#705000", Colour(h, "cellPalette.brown"));
            })
            .Key(Keys.kbF7)
            .Do(() =>
            {
                Assert.Equal(6, Table(h).Grid.Focused); // where the selection is
                Assert.Contains("#705000•*", ModalText(h));
            })
            .Key(Keys.kbEsc).Alt('X').Type("d").Run();
    }

    [Fact]
    public void The_table_works_by_mouse()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        h.Key(Keys.kbF7)
            .Click(() => Table(h).Grid.MakeGlobal(Table(h).Grid.SwatchOf(14)))
            .Do(() => Assert.Equal(14, Table(h).Grid.Focused)) // one click only marks
            .Click(() => Table(h).Grid.MakeGlobal(Table(h).Grid.SwatchOf(14)))
            .Do(() => Assert.Contains("Yellow", Picker(h).GetTitle(80)))
            .Key(Keys.kbEsc).Key(Keys.kbF7)
            .Click(() => Table(h).Grid.MakeGlobal(Table(h).Grid.SwatchOf(3)))
            .ClickButton("Show in list")
            .Do(() =>
            {
                Assert.Null(h.Modal());
                Assert.Equal("cellPalette.cyan", h.Editor.Current!.Key);
            })
            .Alt('X').Run();
    }

    [Fact]
    public void A_pair_of_the_table_marks_its_ink_and_then_its_background()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        h.Key(Keys.kbF7).Alt('R').Key(Keys.kbCtrlPgUp).Key(Keys.kbEnter)
            .Do(() => Assert.Equal(0xE, Table(h).Grid.Focused)) // 0x1E
            .Key(Keys.kbEnter)
            .Do(() =>
            {
                Assert.Equal(0x1, Table(h).Grid.Focused);
                Assert.StartsWith(">1E", Table(h).PairList.GetText(0, 80));
            })
            .Alt('E')
            .Do(() => Assert.Contains("Blue", Picker(h).GetTitle(80)))
            .Key(Keys.kbEsc).Alt('X').Run();
    }

    [Fact]
    public void The_table_lists_exactly_the_indexed_pairs_the_driver_checks()
    {
        IReadOnlyList<StyledThemeContrast> pairs = StyledThemeDocument.Create("x", "X", "", "modern-light", null).GetContrast()!;
        StyledThemeContrast[] cells = [.. pairs.Where(pair => ThemeProperties.CellIndex(pair.ForegroundKey) >= 0)];
        Assert.Equal(CellPairs.All.Count, cells.Length);
        Assert.Equal(cells.Length, CellPairs.All.Select(pair => pair.Attribute).Distinct().Count());
        Assert.All(cells, pair => Assert.NotNull(CellPairs.Find(pair.ForegroundKey, pair.BackgroundKey)));
    }

    // ── Help ─────────────────────────────────────────────────────────────────

    [Fact]
    public void The_keys_help_scrolls_to_its_end_at_80x25()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _, columns: 80, rows: 25);
        h.Command(Cmd.Shortcuts)
            .Do(() =>
            {
                string text = h.Screen();
                Assert.Contains("Ctrl+Enter", text);
                Assert.Contains("F7", text);
            })
            .Key(Keys.kbCtrlPgDn)
            .Do(() =>
            {
                string text = h.Screen();
                Assert.Contains("F6", text);
                Assert.Contains("Alt+S", text); // the last key
            })
            .Key(Keys.kbEsc).Alt('X').Run();
    }

    [Theory]
    [InlineData("cellPalette.blue")]
    [InlineData("cellPalette.white")]
    [InlineData("cellPalette.black")]
    public void Explain_fits_a_cell_colours_effect_and_all_its_pairs_at_80x25(string key)
    {
        using var work = new Workspace();
        using var h = Opened(work, out _, columns: 80, rows: 25);
        Select(h, key).Key(Keys.kbShiftF1)
            .Do(() =>
            {
                string text = h.Screen();
                Assert.Contains("F7 shows them", text);
                Assert.Contains(h.Editor.Session.DescribeContrast(key).Split('\n')[^1], text);
            })
            .Key(Keys.kbEsc).Alt('X').Run();
    }

    // ── Integrity ────────────────────────────────────────────────────────────

    [Fact]
    public void Save_changes_only_the_picked_keys()
    {
        using var work = new Workspace();
        using var h = Opened(work, out string file, """
            "appearance": "light",
            "colors": { "panel": "#f0f0f0", "link": "#1040a0", "focusRing": "#2f6fe480" },
            "cellPalette": { "blue": "#102060" },
            "metrics": { "controlRadius": 5.50 },
            "decoration": { "buttons": "bevel" }
            """);
        string before = File.ReadAllText(file);
        Pick(h, "colors.link").Type("#0000FF").Key(Keys.kbEnter);
        Pick(h, "cellPalette.red").Type("#AA0000").Key(Keys.kbEnter)
            .Key(Keys.kbF2).ClickButton("OK")
            .Alt('X').Run();

        using JsonDocument old = JsonDocument.Parse(before), now = JsonDocument.Parse(File.ReadAllText(file));
        var expected = Flat(old.RootElement);
        expected["colors.link"] = "\"#0000FF\"";
        expected["cellPalette.red"] = "\"#AA0000\"";
        Assert.Equal(expected, Flat(now.RootElement));

        // Raw spelling, so 5.50 and lower case count.
        static SortedDictionary<string, string> Flat(JsonElement root)
        {
            var all = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (JsonProperty section in root.EnumerateObject())
            {
                if (section.Value.ValueKind != JsonValueKind.Object) all[section.Name] = section.Value.GetRawText();
                else foreach (JsonProperty value in section.Value.EnumerateObject()) all[$"{section.Name}.{value.Name}"] = value.Value.GetRawText();
            }
            return all;
        }
    }
}
