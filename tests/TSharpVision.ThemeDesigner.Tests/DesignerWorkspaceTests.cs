using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.ThemeDesigner.Dialogs;
using TSharpVision.ThemeDesigner.Editing;
using TSharpVision.ThemeDesigner.Views;
using static TSharpVision.ThemeDesigner.Tests.ColourScript;
using Tv = TSharpVision.Constants.Views;

namespace TSharpVision.ThemeDesigner.Tests;

/// <summary>TV20e-8d-1: the workspace (layout, table, whole values, status line) and F6, in the real event loops.</summary>
public sealed class DesignerWorkspaceTests
{
    private const string LongName = "A theme with a name that goes on for nearly all of sixty-four";

    private static DesignerHarness Opened(Workspace work, string extra = "", ushort columns = 120, ushort rows = 37,
        string? name = null) =>
        new(work.Root, () => new RecordingService(Path.Combine(work.Root, "staging")), work.Theme("brand", extra, name: name), columns, rows);

    private static string Line(DesignerHarness h, TView view, int line = 0)
    {
        TPoint at = view.MakeGlobal(new TPoint(0, line));
        return h.Screen().Split('\n')[at.y].Substring(at.x, view.size.x);
    }

    private static string RowOf(DesignerHarness h, string key) =>
        Line(h, h.Editor.Properties, h.Editor.Rows.ToList().FindIndex(row => row.Key == key) - h.Editor.Properties.topItem);

    private static string Cell(string row, TableColumn column) =>
        row.Substring(1 + column.Start, Math.Min(column.Width, row.Length - 1 - column.Start)).TrimEnd();

    private static string[] Lines(DesignerHarness h) => h.Screen().Split('\n');

    private static int RowWith(DesignerHarness h, string text) =>
        Array.FindIndex(Lines(h), line => line.Contains(text, StringComparison.Ordinal));

    // ── Layout ───────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(120, 37)]
    [InlineData(160, 50)]
    [InlineData(240, 70)]
    [InlineData(100, 31)]
    public void Groups_table_editor_validation_and_theme_are_stacked_as_agreed(ushort columns, ushort rows)
    {
        using var work = new Workspace();
        using var h = Opened(work, columns: columns, rows: rows);
        h.Do(() =>
            {
                EditorWindow e = h.Editor;
                TRect groups = e.Groups.GetBounds(), table = e.Properties.GetBounds();
                TRect value = e.Value.GetBounds(), problems = e.ProblemList.GetBounds(), find = e.Find.GetBounds();

                Assert.True(groups.b.x < table.a.x, "groups are left of the table");
                Assert.True(table.b.x - table.a.x >= 3 * (groups.b.x - groups.a.x), "the table is the wide one");
                Assert.True(table.b.x >= e.size.x - 3, "nothing is right of the table");
                Assert.True(value.a.y >= table.b.y, "the editor is below the table");
                Assert.True(value.b.x < e.size.x * 2 / 3, "the value is at the left of the editor");
                Assert.True(problems.a.y > value.b.y, "Validation is below the editor");
                Assert.Equal(1, find.a.y);
                Assert.Equal(e.size.x - 2, find.b.x);
                Assert.Equal(2, groups.a.y);        // level with the table's title row
                Assert.Equal(3, table.a.y);
                Assert.True(problems.a.y - groups.b.y == 1, "one title row between");

                string[] screen = Lines(h);
                int top = e.MakeGlobal(new TPoint(0, 0)).y;
                Assert.Contains("Groups", screen[top + 1]);
                Assert.Contains("Properties", screen[top + 1]);
                Assert.Contains("Find", screen[top + 1]);
                Assert.Contains("brand extends modern-light", screen[top + problems.b.y]);
                Assert.Contains("Errors 0, warnings 0", screen[top + problems.b.y]);
                Assert.Contains("theme.json", screen[top + problems.b.y]);
                Assert.DoesNotContain("theme.json", string.Join('\n', screen[top..(top + problems.a.y)]));
            })
            .Alt('X').Run();
    }

    [Theory]
    [InlineData(120, 37, 3)] // 6 before
    [InlineData(160, 50, 3)] // 6 before
    [InlineData(160, 60, 4)]
    [InlineData(100, 30, 2)] // 3 before
    public void Validation_has_half_its_height_and_scrolls(ushort columns, ushort rows, int expected)
    {
        using var work = new Workspace();
        using var h = Opened(work,
            """ "colors": { "link": "#FFFFF0", "text": "#F0F0F0", "barText": "#EEEEEE", "fieldText": "#FAFAFA", "titleText": "#F6F7F9" } """,
            columns, rows);
        h.Do(() =>
            {
                Assert.Equal(expected, h.Editor.ProblemList.size.y);
                Assert.True(h.Editor.Session.Problems.Count > expected, "more findings than rows");
            })
            .Alt('O').Key(Keys.kbCtrlPgDn)
            .Do(() =>
            {
                RowList list = h.Editor.ProblemList;
                Assert.Equal(h.Editor.Session.Problems.Count - 1, list.focused);
                Assert.Equal(list.range - expected, list.topItem);
            })
            .Key(Keys.kbEnter)
            .Do(() => Assert.Contains(h.Editor.Current!.Key, h.Editor.Session.Problems[^1].Keys!))
            .Alt('X').Run();
    }

    [Fact]
    public void No_findings_do_not_grow_validation()
    {
        using var work = new Workspace();
        using var h = Opened(work);
        h.Do(() => Assert.Equal(3, h.Editor.ProblemList.size.y)).Alt('X').Run();
    }

    [Fact]
    public void A_resize_keeps_group_row_search_and_what_is_in_sight()
    {
        using var work = new Workspace();
        using var h = Opened(work);
        int top = 0;
        string key = "";
        h.Key(Keys.kbDown, 40).Key(Keys.kbUp, 5)
            .Do(() => (top, key) = (h.Editor.Properties.topItem, h.Editor.Current!.Key))
            .Resize(160, 37)
            .Do(() => Assert.Equal((top, key), (h.Editor.Properties.topItem, h.Editor.Current!.Key)))
            .Resize(100, 24)
            .Do(() =>
            {
                RowList list = h.Editor.Properties;
                Assert.Equal(key, h.Editor.Current!.Key);
                Assert.InRange(list.focused, list.topItem, list.topItem + list.size.y - 1);
            })
            .Key(Keys.kbCtrlF).Type("button")
            .Resize(200, 60)
            .Do(() =>
            {
                Assert.Equal("button", h.Editor.Find.Data);
                Assert.Same(h.Editor.Find, h.Editor.current);
                Assert.All(h.Editor.Rows, row => Assert.True(row.Matches("button")));
            })
            .Alt('X').Run();
    }

    // ── The table ────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(120, "colors.accent")]
    [InlineData(120, "cellPalette.blue")]
    [InlineData(120, "metrics.windowRadius")]
    [InlineData(120, "decoration.corners")]
    [InlineData(120, "typography.uiFont")]
    [InlineData(120, "assets.logo.path")]
    [InlineData(120, "name")]
    [InlineData(80, "colors.accent")]
    [InlineData(80, "typography.uiFont")]
    public void The_five_titles_head_every_kind_of_row_and_are_no_row(ushort columns, string key)
    {
        using var work = new Workspace();
        using var h = Opened(work, columns: columns);
        Select(h, key)
            .Do(() =>
            {
                RowList list = h.Editor.Properties;
                TPoint at = list.MakeGlobal(new TPoint(1, -1));
                string titles = Lines(h)[at.y][at.x..];
                for (int i = 0; i < 5; i++)
                {
                    TableColumn column = h.Editor.Columns[i];
                    if (TableColumns.Titles[i] == "Parent" && columns < 90) // TV20-R2d: Name and Value have its room
                    {
                        Assert.Equal(0, column.Width);
                        Assert.DoesNotContain("Parent", titles);
                        continue;
                    }
                    Assert.Equal(TableColumns.Titles[i], titles.Substring(column.Start, TableColumns.Titles[i].Length));
                }
            })
            .Click(() => h.Editor.Properties.MakeGlobal(new TPoint(12, -1))) // a title
            .Do(() => Assert.Equal(key, h.Editor.Current!.Key))
            .Key(Keys.kbCtrlPgUp).Key(Keys.kbUp)
            .Do(() => Assert.Equal(0, h.Editor.Properties.focused))
            .Alt('X').Run();
    }

    [Fact]
    public void Value_parent_and_source_are_the_documents()
    {
        using var work = new Workspace();
        using var h = Opened(work, """ "colors": { "accent": "#123456" }, "metrics": { "controlRadius": 5 } """);
        Select(h, Accent).Do(() =>
        {
            TableColumns c = h.Editor.Columns;
            string own = RowOf(h, Accent), other = RowOf(h, "colors.accentHover");
            var document = h.Editor.Session.Document;
            Assert.Equal("[   ]#123456", Cell(own, c.Value));
            Assert.Equal("[   ]" + document.GetInheritedColor(Accent), Cell(own, c.Parent));
            Assert.Equal("Own", Cell(own, c.Source));
            Assert.Equal(" •", Cell(own, c.Status));
            Assert.Equal("Inherited", Cell(other, c.Source));
            Assert.Equal("", Cell(other, c.Status));
        });
        Select(h, "metrics.windowRadius").Do(() =>
        {
            string row = RowOf(h, "metrics.windowRadius");
            Assert.Equal("Auto (formula)", Cell(row, h.Editor.Columns.Value));
            Assert.Equal("Auto (formula)", Cell(row, h.Editor.Columns.Parent));
            Assert.Equal("Inherited", Cell(row, h.Editor.Columns.Source));
        });
        Select(h, "metrics.controlRadius")
            .Do(() => Assert.Equal("Own = parent", Cell(RowOf(h, "metrics.controlRadius"), h.Editor.Columns.Source)));
        Select(h, "assets.logo.path").Do(() =>
        {
            string row = RowOf(h, "assets.logo.path");
            Assert.Equal("No logo", Cell(row, h.Editor.Columns.Value));
            Assert.Equal("—", Cell(row, h.Editor.Columns.Parent)); // none, and none made up
        });
        Select(h, "id").Do(() =>
        {
            string row = RowOf(h, "id");
            Assert.Equal("—", Cell(row, h.Editor.Columns.Parent));
            Assert.Equal("This theme", Cell(row, h.Editor.Columns.Source));
        });
        h.Alt('X').Run();
    }

    [Fact]
    public void Parent_and_source_are_not_repeated_in_the_lower_editor()
    {
        using var work = new Workspace();
        using var h = Opened(work, """ "colors": { "accent": "#123456" } """);
        Select(h, Accent)
            .Do(() =>
            {
                string[] screen = Lines(h);
                int from = h.Editor.Value.MakeGlobal(new TPoint(0, 0)).y, to = RowWith(h, "Validation");
                string editor = string.Join('\n', screen[from..to]);
                Assert.DoesNotContain("Source", editor);
                Assert.DoesNotContain("Parent  ", editor); // only the button has the word
                Assert.DoesNotContain(h.Editor.Session.Document.GetInheritedColor(Accent)!, editor);
                Assert.Contains(Accent, screen[from - 2]); // the heading, a blank row above the value
                Assert.Equal(" •", SelectedRow.Status(h));
            })
            .Alt('X').Run();
    }

    [Fact]
    public void The_states_stay_visible_in_the_row_and_the_editor()
    {
        using var work = new Workspace();
        using var h = Opened(work);
        Select(h, Accent).Alt('V').Type("#12G")
            .Do(() =>
            {
                Assert.Contains("Invalid: ", h.Screen());
                Assert.StartsWith("!", Cell(RowOf(h, Accent), h.Editor.Columns.Status));
                Assert.Contains("#12G", RowOf(h, Accent));
                Assert.Contains("Esc drops the entry", h.Screen());
                Assert.Contains("Errors 1", h.Screen());
            })
            .Key(Keys.kbEsc).Alt('X').Run();
    }

    [Theory]
    [InlineData(120)]
    [InlineData(80)]
    public void Swatches_follow_the_rows_while_the_table_scrolls(ushort columns)
    {
        using var work = new Workspace();
        using var h = Opened(work, columns: columns);
        h.Do(Check).Key(Keys.kbDown, 30).Do(Check).Key(Keys.kbPgDn).Do(Check).Key(Keys.kbCtrlPgDn).Do(Check)
            .Key(Keys.kbCtrlPgUp).Do(Check)
            .Key(Keys.kbCtrlF).Type("zzz").Do(Check)
            .Alt('X').Run();

        void Check()
        {
            EditorWindow e = h.Editor;
            RowList list = e.Properties;
            var expected = new List<(int X, int Y, TColorRGB Colour)>();
            int width = e.Columns.SwatchWidth;
            for (int line = 0; line < list.size.y && list.topItem + line < e.Rows.Count; line++)
            {
                ThemeProperty row = e.Rows[list.topItem + line];
                if (!row.IsColour) continue;
                var document = e.Session.Document;
                foreach ((TableColumn column, string? text) in new[]
                         {
                             (e.Columns.Value, document.GetColor(row.Key)), (e.Columns.Parent, document.GetInheritedColor(row.Key)),
                         })
                {
                    if (column.Width == 0) continue; // no Parent column in a narrow table
                    if (!Colours.TryParse(text, out _, out byte alpha) || (alpha < 255 && width < 3)) continue;
                    expected.Add((1 + column.Start + width, line, Colours.Shown(text, e.Session.Backdrop(row.Key))!.Value));
                }
            }
            foreach ((int x, int y, TColorRGB colour) in expected)
            {
                TPoint at = list.MakeGlobal(new TPoint(x, y));
                Assert.Equal(colour, TScreen.ScreenBuffer!.GetChar((uint)at.x, (uint)at.y).BackgroundRgb);
            }
            int colours = e.Rows.Skip(list.topItem).Take(list.size.y).Count(row => row.IsColour);
            Assert.Equal((e.Columns.HasParent ? 2 : 1) * colours, DesignerHarness.Find<RowSwatch>(e).Count(s => (s.state & Tv.sfVisible) != 0));
        }
    }

    [Fact]
    public void A_translucent_swatch_is_over_the_checker_and_the_surface()
    {
        using var work = new Workspace();
        using var h = Opened(work, """ "colors": { "focusRing": "#FF000080" } """);
        Select(h, "colors.focusRing")
            .Do(() =>
            {
                RowSwatch swatch = h.Editor.SwatchOf("colors.focusRing")!;
                var seen = Enumerable.Range(0, 3).Select(x =>
                {
                    TPoint at = swatch.MakeGlobal(new TPoint(x, 0));
                    return TScreen.ScreenBuffer!.GetChar((uint)at.x, (uint)at.y).BackgroundRgb!.Value;
                }).ToArray();
                Assert.Equal(Colours.Over("#FF000080", new TColorRGB(255, 255, 255)), seen[0]);
                Assert.Equal(Colours.Over("#FF000080", new TColorRGB(176, 176, 176)), seen[1]);
                Assert.Equal(Colours.Shown("#FF000080", h.Editor.Session.Backdrop("colors.focusRing")), seen[2]);
            })
            .Alt('X').Run();
    }

    [Fact]
    public void The_parents_swatch_selects_and_does_not_edit()
    {
        using var work = new Workspace();
        using var h = Opened(work);
        Select(h, Accent)
            .Click(() => h.Editor.SwatchOf("colors.accentHover", ofParent: true)!.MakeGlobal(new TPoint(0, 0)))
            .Do(() =>
            {
                Assert.Null(h.Modal());
                Assert.Equal("colors.accentHover", h.Editor.Current!.Key);
                Assert.Same(h.Editor.Properties, h.Editor.current);
            })
            .Alt('X').Run();
    }

    [Fact]
    public void The_wheel_scrolls_over_a_swatch()
    {
        using var work = new Workspace();
        using var h = Opened(work);
        h.Key(Keys.kbCtrlF).Key(Keys.kbEnter).Key(Keys.kbDown, 8)
            .Do(() =>
            {
                TEvent wheel = default;
                wheel.What = Events.evMouseWheel;
                wheel.mouse.where = h.Editor.SwatchOf(h.Editor.Current!.Key)!.MakeGlobal(new TPoint(0, 0));
                wheel.mouse.eventFlags = (ushort)Events.meWheelDown;
                TEventQueue.Enqueue(wheel);
            })
            .Do(() => Assert.True(h.Editor.Properties.focused > 8))
            .Alt('X').Run();
    }

    [Theory]
    [InlineData("plain text that is much too long", 10, "plain tex…")]
    [InlineData("short", 10, "short")]
    [InlineData("ab", 1, "…")]
    [InlineData("ab", 0, "")]
    public void Display_text_is_cut_with_an_ellipsis_at_the_end(string text, int width, string expected) =>
        Assert.Equal(expected, Cells.Cut(text, width));

    [Theory]
    [InlineData("ab日本語の名前", 6)]
    [InlineData("🙂🙂🙂🙂🙂", 5)]
    [InlineData("ééééé", 4)]
    public void A_cut_never_splits_a_character_or_overflows(string text, int width)
    {
        string cut = Cells.Cut(text, width);
        Assert.True(Cells.Width(cut) <= width, cut);
        Assert.False(cut.Length > 1 && char.IsHighSurrogate(cut[^2]), "half a surrogate pair");
        Assert.Equal(width, Cells.Width(Cells.Column(text, width)));
    }

    [Fact]
    public void Every_column_layout_fits_its_width()
    {
        for (int width = 54; width <= 300; width++)
        {
            TableColumns c = TableColumns.For(width);
            Assert.Equal(width, c.Source.Start + c.Source.Width);
            Assert.Equal(width >= 66, c.HasParent);
            for (int i = 0; i < 5; i++)
            {
                if (i == 3 && !c.HasParent) Assert.Equal(0, c.Parent.Width);
                else Assert.True(c[i].Width >= TableColumns.Titles[i].Length + (i < 4 ? 1 : 0), $"{width}: column {i}");
            }
            Assert.True(c.Value.Width >= 12 && (!c.HasParent || c.Parent.Width >= 12), $"{width}: no room for a swatch and a HEX");
            Assert.True(c.Name.Width >= 20, $"{width}: Name has {c.Name.Width}"); // TV20-R2d: it had 11 beside a preview
        }
    }

    // ── Whole values ─────────────────────────────────────────────────────────

    [Fact]
    public void A_long_font_list_keeps_its_count_and_is_shown_and_edited_whole()
    {
        const string first = "system:a-font-family-with-a-name-that-is-far-too-long-for-a-column.ttf";
        using var work = new Workspace();
        using var clipboard = new TestClipboard();
        using var h = Opened(work, $$""" "typography": { "uiFont": ["{{first}}", "system:arial.ttf"] } """);
        Select(h, ThemeProperties.UiFontKey)
            .Do(() =>
            {
                string value = Cell(RowOf(h, ThemeProperties.UiFontKey), h.Editor.Columns.Value);
                Assert.EndsWith("… +1", value);
                Assert.DoesNotContain("too-long-for-a-column", value);
            })
            .Command(Cmd.WholeValue)
            .Do(() => Assert.Equal($"{first}, system:arial.ttf", Assert.IsType<ValueDialog>(h.Modal()).Input.Data))
            .ClickButton("Copy value")
            .Do(() => Assert.Equal($"{first}, system:arial.ttf", clipboard.Text))
            .Key(Keys.kbEsc)
            .Key(Keys.kbEnter)
            .Do(() => Assert.Equal(first, Assert.IsType<FontDialog>(h.Modal()).Slots[0].Data))
            .Key(Keys.kbEsc)
            .Do(() => Assert.False(h.Editor.Session.IsDirty))
            .Alt('X').Run();
    }

    [Fact]
    public void The_parents_whole_value_can_be_read_and_copied_and_not_changed()
    {
        const string font = "system:the-parents-font-with-a-very-long-file-name-indeed-regular.ttf";
        using var work = new Workspace();
        using var clipboard = new TestClipboard();
        work.Theme("parent", $$""" "typography": { "uiFont": "{{font}}" } """);
        using var h = new DesignerHarness(work.Root, openPath: work.Theme("child", baseTheme: "parent"));
        Select(h, ThemeProperties.UiFontKey)
            .Do(() => Assert.EndsWith("…", Cell(RowOf(h, ThemeProperties.UiFontKey), h.Editor.Columns.Parent)))
            .Alt('E').Type("w")
            .Do(() => Assert.Equal(font, Assert.IsType<ValueDialog>(h.Modal()).ParentInput!.Data))
            .Type("zzz").Key(Keys.kbBack).Key(Keys.kbDel)
            .Do(() => Assert.Equal(font, Assert.IsType<ValueDialog>(h.Modal()).Input.Data))
            .ClickButton("Copy parent")
            .Do(() => Assert.Equal(font, clipboard.Text))
            .Key(Keys.kbEsc)
            .Do(() => Assert.False(h.Editor.Session.IsDirty))
            .Alt('X').Run();
    }

    [Theory]
    [InlineData("Enter")]
    [InlineData("double click")]
    [InlineData("Edit button")]
    [InlineData("Ctrl+Enter")]
    public void A_long_text_opens_whole_in_its_dialog(string route)
    {
        using var work = new Workspace();
        using var h = Opened(work, name: LongName);
        Select(h, "name")
            .Do(() => Assert.EndsWith("…", Cell(RowOf(h, "name"), h.Editor.Columns.Value)));
        switch (route)
        {
            case "Enter": h.Key(Keys.kbEnter); break;
            case "Edit button": h.ClickButton("Edit..."); break;
            case "Ctrl+Enter": h.Key(Keys.kbCtrlEnter); break;
            default:
                for (int i = 0; i < 2; i++)
                    h.Click(() => h.Editor.Properties.MakeGlobal(new TPoint(9, h.Editor.Properties.focused - h.Editor.Properties.topItem)));
                break;
        }
        h.Do(() =>
            {
                Assert.Equal(LongName, Assert.IsType<ValueDialog>(h.Modal()).Input.Data);
                Assert.False(h.Editor.Session.IsDirty);
            })
            .Key(Keys.kbEsc)
            .Do(() =>
            {
                Assert.Equal(LongName, h.Editor.Session.Document.Name);
                Assert.False(h.Editor.Session.IsDirty);
                Assert.False(h.Editor.Session.CanUndo);
            })
            .Alt('X').Run();
    }

    [Fact]
    public void OK_sets_a_whole_text_as_one_step_and_refuses_a_bad_one()
    {
        using var work = new Workspace();
        using var h = Opened(work, name: LongName);
        Select(h, "name").Key(Keys.kbEnter)
            .Key(Keys.kbDel) // all was selected
            .Key(Keys.kbEnter)
            .Do(() =>
            {
                Assert.IsNotType<ValueDialog>(h.Modal()); // the reason, over the dialog
                Assert.Equal(LongName, h.Editor.Session.Document.Name);
            })
            .Key(Keys.kbEnter)
            .Do(() => Assert.IsType<ValueDialog>(h.Modal()))
            .Type("Short name").Key(Keys.kbEnter)
            .Do(() =>
            {
                Assert.Null(h.Modal());
                Assert.Equal("Short name", h.Editor.Session.Document.Name);
                Assert.True(h.Editor.Session.IsDirty);
            })
            .Key(Keys.kbCtrlZ)
            .Do(() =>
            {
                Assert.Equal(LongName, h.Editor.Session.Document.Name);
                Assert.False(h.Editor.Session.CanUndo); // it was one
            })
            .Alt('X').Run();
    }

    [Fact]
    public void A_512_character_description_is_never_shortened_in_the_document()
    {
        string text = string.Concat(Enumerable.Range(0, 64).Select(i => $"word{i:00}x "))[..511] + ".";
        using var work = new Workspace();
        using var h = Opened(work, $$""" "description": "{{text}}" """);
        Select(h, "description").Key(Keys.kbEnter)
            .Do(() => Assert.Equal(text, Assert.IsType<ValueDialog>(h.Modal()).Input.Data))
            .Key(Keys.kbEnter) // OK without a change
            .Do(() =>
            {
                Assert.Equal(text, h.Editor.Session.Document.Description);
                Assert.False(h.Editor.Session.IsDirty);
            })
            .Alt('X').Run();
    }

    [Fact]
    public void A_fixed_id_is_shown_whole_by_the_Edit_button()
    {
        using var work = new Workspace();
        using var h = Opened(work);
        Select(h, "id").ClickButton("Edit...")
            .Do(() => Assert.Equal("brand", Assert.IsType<ValueDialog>(h.Modal()).Input.Data))
            .Key(Keys.kbEsc)
            .Do(() => Assert.False(h.Editor.Session.IsDirty))
            .Alt('X').Run();
    }

    [Fact]
    public void A_double_click_on_a_number_edits_below_and_changes_nothing()
    {
        using var work = new Workspace();
        using var h = Opened(work);
        Select(h, "metrics.borderWidth");
        for (int i = 0; i < 2; i++) h.Click(() => h.Editor.Properties.MakeGlobal(new TPoint(9, 0)));
        h.Do(() =>
            {
                Assert.Null(h.Modal());
                Assert.Same(h.Editor.Value, h.Editor.current);
                Assert.False(h.Editor.Session.IsDirty);
            })
            .Alt('X').Run();
    }

    [Theory]
    [InlineData("menu")]
    [InlineData("click")]
    public void The_whole_path_can_be_copied(string route)
    {
        using var work = new Workspace();
        using var clipboard = new TestClipboard();
        using var h = Opened(work);
        if (route == "menu") h.Alt('F').Type("t");
        else
            h.Click(() =>
            {
                int y = RowWith(h, "File: ");
                return new TPoint(Lines(h)[y].IndexOf("File: ", StringComparison.Ordinal) + 2, y);
            });
        h.Do(() => Assert.Equal(h.Editor.Session.Document.FilePath, Assert.IsType<ValueDialog>(h.Modal()).Input.Data))
            .ClickButton("Copy value")
            .Do(() => Assert.Equal(h.Editor.Session.Document.FilePath, clipboard.Text))
            .Key(Keys.kbEsc).Alt('X').Run();
    }

    // ── The status line ──────────────────────────────────────────────────────

    private static readonly string[] s_status =
    [
        "F2 Save", "F3 Open", "F4 Reset", "F6 Switch", "F9 Preview", "Ctrl+N New", "Ctrl+Z Undo", "Ctrl+Y Redo", "Alt+X Exit",
    ];

    [Theory]
    [InlineData(80, 6)]
    [InlineData(99, 7)]
    [InlineData(100, 7)]
    [InlineData(101, 8)]
    [InlineData(102, 8)]
    [InlineData(103, 8)]
    [InlineData(120, 8)]
    [InlineData(200, 8)]
    public void The_status_line_has_the_owners_order_and_Exit_at_the_right(ushort columns, int shown)
    {
        using var work = new Workspace();
        using var h = Opened(work, columns: columns);
        h.Do(() =>
            {
                string line = Lines(h)[h.App.size.y - 1];
                int at = -1;
                foreach (string label in s_status.Take(shown).Append(s_status[^1]))
                {
                    int next = line.IndexOf(label, StringComparison.Ordinal);
                    Assert.True(next > at, $"{label} is not in its place: '{line}'");
                    at = next;
                }
                Assert.Equal(columns - 1, at + s_status[^1].Length); // one blank, as after every item
                foreach (string label in s_status.Skip(shown).SkipLast(1)) Assert.DoesNotContain(label, line);
            })
            .Alt('X').Run();
    }

    [Fact]
    public void The_spacer_does_nothing_and_undo_and_redo_follow_the_history()
    {
        using var work = new Workspace();
        using var h = Opened(work);
        h.Do(() =>
            {
                Assert.False(TView.CommandEnabled(Cmd.Spacer));
                Assert.False(TView.CommandEnabled(Cmd.Undo));
                Assert.False(TView.CommandEnabled(Cmd.Redo));
            })
            .Click(() => new TPoint(104, h.App.size.y - 1)) // the blank before Exit
            .Do(() =>
            {
                Assert.NotNull(h.App.Editor);
                Assert.Null(h.Modal());
            });
        Select(h, Accent).Key(Keys.kbEnter).Type("#123456").Key(Keys.kbEnter)
            .Do(() =>
            {
                Assert.True(TView.CommandEnabled(Cmd.Undo));
                Assert.False(TView.CommandEnabled(Cmd.Spacer)); // also after a modal dialog
            })
            .Key(Keys.kbCtrlZ)
            .Do(() => Assert.True(TView.CommandEnabled(Cmd.Redo)))
            .Alt('X').Run();
    }

    // ── F6 ───────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(120, 37)] // beside
    [InlineData(160, 50)]
    [InlineData(100, 31)] // over
    [InlineData(80, 25)]
    public void F6_goes_to_the_other_window_and_back_and_resets_nothing(ushort columns, ushort rows)
    {
        using var work = new Workspace();
        using var h = Opened(work, columns: columns, rows: rows);
        object? window = null, view = null, theme = null;
        (int Top, int Row, string Key, int Cursor, int First, int Start, int End, string Find) before = default;
        h.Key(Keys.kbCtrlF).Type("o").Key(Keys.kbEnter).Key(Keys.kbDown, 30).Key(Keys.kbUp, 2)
            .Key(Keys.kbF9);
        if (columns < 120) h.Key(Keys.kbF6); // it opened in front
        h.Alt('V').Key(Keys.kbHome).Key(Keys.kbRight, 2)
            .Do(() =>
            {
                (window, view, theme) = (h.App.Live.Window, h.App.Live.Window!.View, h.App.Live.Window.View.Theme);
                before = State();
            });
        for (int i = 0; i < 4; i++)
        {
            h.Key(Keys.kbF6)
                .Do(() =>
                {
                    Assert.Same(window, h.Window());
                    Assert.Same(window, h.App.DeskTop!.First()); // in front
                    Assert.Same(view, h.App.Live.Window!.View);
                    Assert.Null(h.App.Live.Window.current); // TV20-R3a.0: a picture, so it never takes the focus
                })
                .Key(Keys.kbF6)
                .Do(() =>
                {
                    Assert.Same(h.Editor, h.Window());
                    Assert.Same(h.Editor, h.App.DeskTop!.First());
                    Assert.Same(h.Editor.Value, h.Editor.current);
                    Assert.Equal(before, State());
                    Assert.Same(window, h.App.Live.Window);
                    Assert.Same(theme, h.App.Live.Window!.View.Theme);
                    Assert.False(h.Editor.Session.IsDirty);
                });
        }
        h.Alt('X').Run();

        (int, int, string, int, int, int, int, string) State()
        {
            EditorWindow e = h.Editor;
            return (e.Properties.topItem, e.Properties.focused, e.Current!.Key, e.Value.CurPos, e.Value.FirstPos, e.Value.SelStart,
                e.Value.SelEnd, e.Find.Data);
        }
    }

    [Fact]
    public void F6_keeps_an_entry_that_is_no_value_yet()
    {
        using var work = new Workspace();
        using var h = Opened(work);
        h.Key(Keys.kbF9);
        Select(h, Accent).Alt('V').Type("#12G")
            .Key(Keys.kbF6).Key(Keys.kbF6)
            .Do(() =>
            {
                Assert.Equal("#12G", h.Editor.Value.Data);
                Assert.Equal(4, h.Editor.Value.CurPos);
                Assert.True(h.Editor.Session.IsInvalid(Accent));
            })
            .Type("5")
            .Do(() => Assert.Equal("#12G5", h.Editor.Value.Data)) // typed on, not over
            .Key(Keys.kbEsc).Alt('X').Run();
    }

    [Fact]
    public void Typing_before_F6_stays_one_undo_step()
    {
        using var work = new Workspace();
        using var h = Opened(work);
        h.Key(Keys.kbF9);
        Select(h, Accent).Alt('V').Type("#123456")
            .Key(Keys.kbF6)
            .Do(() => Assert.Equal("#123456", Colour(h)))
            .Key(Keys.kbF6).Key(Keys.kbCtrlZ)
            .Do(() =>
            {
                Assert.False(Own(h));
                Assert.False(h.Editor.Session.CanUndo);
            })
            .Alt('X').Run();
    }

    [Fact]
    public void F6_without_a_preview_only_says_so()
    {
        using var work = new Workspace();
        using var h = Opened(work);
        Select(h, Accent).Key(Keys.kbF6)
            .Do(() =>
            {
                Assert.Null(h.App.Live.Window);
                Assert.Null(h.App.PreviewWindow);
                Assert.Null(h.Modal());
                Assert.Same(h.Editor, h.Window());
                Assert.Equal(Accent, h.Editor.Current!.Key);
                Assert.False(h.Editor.Session.IsDirty);
                Assert.Contains("F9 opens", h.Editor.StatusText);
            })
            .Alt('X').Run();
    }

    [Fact]
    public void F6_leaves_the_saved_preview_alone()
    {
        using var work = new Workspace();
        using var h = Opened(work);
        TWindow? saved = null;
        h.Key(Keys.kbShiftF9)
            .Do(() => saved = h.App.PreviewWindow)
            .Key(Keys.kbF6)
            .Do(() =>
            {
                Assert.NotNull(saved);
                Assert.Same(saved, h.App.PreviewWindow);
                Assert.Null(h.App.Live.Window);
            })
            .Key(Keys.kbF8)
            .Do(() => Assert.Null(h.App.PreviewWindow))
            .Alt('X').Run();
    }

    [Theory]
    [InlineData("picker")]
    [InlineData("choice")]
    [InlineData("font")]
    [InlineData("text")]
    public void F6_is_ignored_in_a_modal_dialog_and_loses_no_candidate(string dialog)
    {
        using var work = new Workspace();
        using var h = Opened(work, name: LongName);
        h.Key(Keys.kbF9);
        string key = dialog switch
        {
            "picker" => Accent,
            "choice" => "decoration.buttons",
            "font" => ThemeProperties.UiFontKey,
            _ => "name",
        };
        Select(h, key).Key(Keys.kbEnter);
        if (dialog == "choice") h.Key(Keys.kbDown);
        else h.Type(dialog == "picker" ? "#445566" : "candidate");
        TWindow? modal = null;
        object? shown = null;
        h.Do(() =>
            {
                modal = h.Modal();
                shown = h.App.Live.Window!.View.Theme;
            })
            .Key(Keys.kbF6)
            .Do(() =>
            {
                Assert.Same(modal, h.Modal());
                Assert.Same(modal, h.Window());
                Assert.False(h.Editor.Session.IsDirty);
                Assert.Same(shown, h.App.Live.Window!.View.Theme);
                switch (modal)
                {
                    case ColourDialog picker: Assert.Equal("#445566", picker.Input(PickerField.Hex)!.Data); break;
                    case ChoiceDialog choice: Assert.Equal(1, choice.List.focused); break;
                    case FontDialog font: Assert.Equal("candidate", font.Slots[0].Data); break;
                    default: Assert.Equal("candidate", Assert.IsType<ValueDialog>(modal).Input.Data); break;
                }
            })
            .Key(Keys.kbEsc)
            .Do(() => Assert.Same(h.Editor, h.Window())) // and no switch was saved up
            .Alt('X').Run();
    }

    [Fact]
    public void F6_works_from_the_designers_open_menu()
    {
        using var work = new Workspace();
        using var h = Opened(work);
        h.Key(Keys.kbF9).Alt('E').Key(Keys.kbF6).Do(() => { })
            .Do(() => Assert.Same(h.App.Live.Window, h.Window()))
            .Alt('X').Run();
    }

    [Theory]
    [InlineData(120, 37)]
    [InlineData(100, 31)]
    public void F6_works_from_the_samples_open_menu_and_the_sample_keeps_its_state(ushort columns, ushort rows)
    {
        using var work = new Workspace();
        using var h = Opened(work, columns: columns, rows: rows);
        object? window = null;
        h.Key(Keys.kbF9);
        if (columns >= 120) h.Key(Keys.kbF6);
        h.Do(() => window = h.App.Live.Window)
            .Alt('M').Key(Keys.kbF6).Do(() => { })
            .Do(() => Assert.Same(h.Editor, h.Window()))
            .Key(Keys.kbF6)
            .Do(() =>
            {
                Assert.Same(window, h.Window());
                Assert.Same(window, h.App.Live.Window);
            })
            .Alt('X').Run();
    }

    [Fact]
    public void F9_activates_and_never_closes_or_reopens()
    {
        using var work = new Workspace();
        using var h = Opened(work);
        object? window = null;
        h.Key(Keys.kbF9)
            .Do(() =>
            {
                window = h.App.Live.Window;
                Assert.Same(h.Editor, h.Window()); // beside it, as in 8c
            })
            .Key(Keys.kbF9).Do(() => Assert.Same(window, h.Window()))
            .Key(Keys.kbF9).Do(() => Assert.Same(window, h.Window()))
            .Key(Keys.kbF8)
            .Do(() =>
            {
                Assert.Null(h.App.Live.Window);
                Assert.Same(h.Editor, h.Window());
            })
            .Alt('X').Run();
    }
}
