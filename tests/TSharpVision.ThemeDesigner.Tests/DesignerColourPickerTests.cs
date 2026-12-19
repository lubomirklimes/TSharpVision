using TSharpVision.Constants;
using TSharpVision.ThemeDesigner.Dialogs;
using TSharpVision.ThemeDesigner.Editing;
using TSharpVision.ThemeDesigner.Views;
using static TSharpVision.ThemeDesigner.Tests.ColourScript;

namespace TSharpVision.ThemeDesigner.Tests;

/// <summary>TV20e-8b-4: the colour picker through the application's own loops, keyboard and mouse.</summary>
public sealed class DesignerColourPickerTests
{
    private const string Cell = "cellPalette.blue";

    private static DesignerHarness Opened(Workspace work, out string file, string extra = "", ushort columns = 120, ushort rows = 37)
    {
        file = work.Theme("brand", extra, name: "Brand");
        return new DesignerHarness(work.Root, openPath: file, columns: columns, rows: rows);
    }

    // ── Open, OK, Cancel ─────────────────────────────────────────────────────

    [Theory]
    [InlineData(80, 25)]
    [InlineData(120, 37)]
    public void Enter_type_Enter_is_one_step_and_the_row_stays(ushort columns, ushort rows)
    {
        using var work = new Workspace();
        using var h = Opened(work, out string file, columns: columns, rows: rows);
        string saved = File.ReadAllText(file);
        Pick(h, Accent).Do(() => Assert.Same(Picker(h).Hex, Picker(h).current));
        foreach (char c in "#136A8A") h.Type(c.ToString());
        h.Do(() =>
            {
                Assert.False(h.Editor.Session.Document.IsDirty); // nothing until OK
                Assert.False(h.Editor.Session.Document.CanUndo);
            })
            .Key(Keys.kbEnter)
            .Do(() =>
            {
                Assert.Null(h.Modal());
                Assert.Equal("#136A8A", Colour(h));
                Assert.Equal(Accent, h.Editor.Current!.Key);
                Assert.Same(h.Editor.Properties, h.Editor.current);
                Assert.Equal("#136A8A", h.Editor.Value.Data);
                Assert.Contains("Not saved yet", h.Editor.StatusText);
                Assert.Equal(saved, File.ReadAllText(file));
            })
            .Key(Keys.kbCtrlZ)
            .Do(() =>
            {
                Assert.False(Own(h));
                Assert.False(h.Editor.Session.Document.CanUndo); // one step for seven keys
            })
            .Alt('X').Run();
    }

    [Theory]
    [InlineData("Esc")]
    [InlineData("Cancel")]
    [InlineData("close gadget")]
    public void Cancel_leaves_document_history_redo_and_file_as_they_were(string route)
    {
        using var work = new Workspace();
        using var h = Opened(work, out string file);
        string saved = File.ReadAllText(file);
        string? before = null;
        Pick(h, "colors.panel").Type("#EEEEEE").Key(Keys.kbEnter).Key(Keys.kbCtrlZ); // a redo that has to survive
        Pick(h, Accent).Do(() => before = Colour(h)).Type("#010203");
        Field(h, PickerField.Green).Key(Keys.kbTab).Key(Keys.kbEnd);
        if (route == "Esc") h.Key(Keys.kbEsc);
        else if (route == "Cancel") h.ClickButton("Cancel");
        else h.Click(() => h.Modal()!.MakeGlobal(new TPoint(3, 0)));
        h.Do(() =>
            {
                Assert.Null(h.Modal());
                Assert.Equal(before, Colour(h));
                Assert.False(Own(h));
                Assert.False(h.Editor.Session.IsDirty);
                Assert.False(h.Editor.Session.CanUndo);
                Assert.True(h.Editor.Session.CanRedo);
                Assert.Equal(saved, File.ReadAllText(file));
            })
            .Key(Keys.kbCtrlY)
            .Do(() => Assert.Equal("#EEEEEE", Colour(h, "colors.panel")))
            .Alt('X').Type("d").Run();
    }

    [Fact]
    public void A_drag_and_every_field_in_one_picker_are_one_step()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        Pick(h, Accent).Type("#808080");
        Enter(h, PickerField.Red, "200");
        Field(h, PickerField.Green).Key(Keys.kbTab).Key(Keys.kbRight, 5).Key(Keys.kbPgUp);
        h.Do(() =>
        {
            ChannelBar bar = Picker(h).Bar(PickerField.Blue)!;
            Send(Events.evMouseDown, bar, 3);
            for (int x = 4; x < 12; x++) Send(Events.evMouseMove, bar, x);
            Send(Events.evMouseUp, bar, 12);
        }, "drag");
        string? dragged = null;
        h.Do(() => dragged = Picker(h).Candidate.Text)
            .ClickButton("OK")
            .Do(() =>
            {
                Assert.Equal(dragged, Colour(h));
                Assert.StartsWith("#C895", dragged); // 128 + 5 + 16 = 149
            })
            .Key(Keys.kbCtrlZ)
            .Do(() => Assert.False(h.Editor.Session.CanUndo || h.Editor.Session.IsDirty))
            .Key(Keys.kbCtrlY)
            .Do(() => Assert.Equal(dragged, Colour(h)))
            .Alt('X').Type("d").Run();

        static void Send(ushort what, TView view, int x)
        {
            TEvent mouse = default;
            mouse.What = what;
            mouse.mouse.where = view.MakeGlobal(new TPoint(x, 0));
            mouse.mouse.buttons = what == Events.evMouseUp ? (byte)0 : (byte)Events.mbLeftButton;
            TEventQueue.Enqueue(mouse);
        }
    }

    [Fact]
    public void An_unchanged_OK_keeps_the_files_spelling_and_makes_no_step()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _, """ "colors": { "accent": "#12ab34" } """);
        Pick(h, Accent).Key(Keys.kbEnter)
            .Do(() =>
            {
                Assert.True(Own(h));
                Assert.False(h.Editor.Session.IsDirty);
                Assert.False(h.Editor.Session.CanUndo);
                Assert.Contains("unchanged", h.Editor.StatusText);
            })
            .Alt('X').Run();
    }

    [Fact]
    public void Undo_and_redo_repeat_exactly()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        string[] values = ["#000000", "#FFFFFF", "#00000000"];
        foreach (string value in values) Pick(h, Accent).Type(value).Key(Keys.kbEnter);
        for (int round = 0; round < 5; round++)
        {
            h.Key(Keys.kbCtrlZ, values.Length).Do(() => Assert.False(h.Editor.Session.CanUndo || Own(h)));
            foreach (string value in values) h.Key(Keys.kbCtrlY).Do(() => Assert.Equal(value, Colour(h)));
        }
        h.Alt('X').Type("d").Run();
    }

    // ── Exact values ─────────────────────────────────────────────────────────

    [Theory]
    [InlineData("#000000", "#000000")]
    [InlineData("#FFFFFF", "#FFFFFF")]
    [InlineData("#000001", "#000001")]
    [InlineData("#0A0B0C", "#0A0B0C")]
    [InlineData("#abcdef", "#ABCDEF")]
    [InlineData("#00000000", "#00000000")]
    [InlineData("#11223301", "#11223301")]
    [InlineData("#11223380", "#11223380")]
    [InlineData("#112233FE", "#112233FE")]
    [InlineData("#112233FF", "#112233")]
    public void Boundary_colours_are_set_exactly(string typed, string expected)
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        Pick(h, Accent).Type(typed).Key(Keys.kbEnter)
            .Do(() => Assert.Equal(expected, Colour(h)))
            .Alt('X').Type("d").Run();
    }

    [Theory]
    [InlineData(nameof(PickerField.Red), "0", "#004060")]
    [InlineData(nameof(PickerField.Red), "255", "#FF4060")]
    [InlineData(nameof(PickerField.Green), "007", "#200760")]
    [InlineData(nameof(PickerField.Blue), "1", "#204001")]
    [InlineData(nameof(PickerField.Alpha), "0", "#20406000")]
    [InlineData(nameof(PickerField.Alpha), "128", "#20406080")]
    [InlineData(nameof(PickerField.Alpha), "255", "#204060")]
    [InlineData(nameof(PickerField.Brightness), "0", "#000000")]
    [InlineData(nameof(PickerField.Saturation), "0", "#606060")]
    [InlineData(nameof(PickerField.Hue), "0", "#602020")]
    [InlineData(nameof(PickerField.Hue), "360", "#602020")]
    public void A_channel_changes_only_what_it_says(string fieldName, string typed, string expected)
    {
        PickerField field = Enum.Parse<PickerField>(fieldName);
        using var work = new Workspace();
        using var h = Opened(work, out _);
        Pick(h, Accent).Type("#204060");
        Enter(h, field, typed)
            .Do(() => Assert.Equal(expected, Picker(h).Hex.Data))
            .Key(Keys.kbEnter)
            .Do(() => Assert.Equal(expected, Colour(h)))
            .Alt('X').Type("d").Run();
    }

    [Fact]
    public void Hue_and_saturation_survive_a_trip_through_black()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        Pick(h, Accent).Type("#FF8000");
        Field(h, PickerField.Brightness).Key(Keys.kbTab).Key(Keys.kbHome)
            .Do(() => Assert.Equal("#000000", Picker(h).Hex.Data))
            .Key(Keys.kbEnd)
            .Do(() => Assert.Equal("#FF8000", Picker(h).Hex.Data))
            .Key(Keys.kbEsc).Alt('X').Run();
    }

    [Fact]
    public void Every_sampled_colour_survives_the_HSV_conversion()
    {
        for (int r = 0; r < 256; r += 3)
            for (int g = 0; g < 256; g += 5)
                for (int b = 0; b < 256; b += 5)
                {
                    var colour = new TColorRGB((byte)r, (byte)g, (byte)b);
                    (double hue, double saturation, double brightness) = Colours.ToHsv(colour);
                    if (Colours.FromHsv(hue, saturation, brightness) != colour) Assert.Fail($"{r},{g},{b}");
                }
    }

    // ── Not a value ──────────────────────────────────────────────────────────

    [Theory]
    [InlineData(Accent, nameof(PickerField.Hex), "#12345G")]
    [InlineData(Accent, nameof(PickerField.Hex), "#1234567")]
    [InlineData(Accent, nameof(PickerField.Hex), "#1122334455")]
    [InlineData(Accent, nameof(PickerField.Hex), "112233")]
    [InlineData(Accent, nameof(PickerField.Hex), "#FFF")]
    [InlineData(Accent, nameof(PickerField.Hex), " #112233")]
    [InlineData(Accent, nameof(PickerField.Hex), "")]
    [InlineData(Cell, nameof(PickerField.Hex), "#11223380")]
    [InlineData(Cell, nameof(PickerField.Hex), "#112233FF")]
    [InlineData(Accent, nameof(PickerField.Red), "256")]
    [InlineData(Accent, nameof(PickerField.Red), "1000")]
    [InlineData(Accent, nameof(PickerField.Red), "-1")]
    [InlineData(Accent, nameof(PickerField.Red), "+1")]
    [InlineData(Accent, nameof(PickerField.Green), "2.5")]
    [InlineData(Accent, nameof(PickerField.Blue), "")]
    [InlineData(Accent, nameof(PickerField.Alpha), "99999999999")]
    [InlineData(Accent, nameof(PickerField.Hue), "361")]
    [InlineData(Accent, nameof(PickerField.Saturation), "101")]
    public void What_is_no_value_stays_as_typed_and_blocks_OK(string key, string fieldName, string typed)
    {
        PickerField field = Enum.Parse<PickerField>(fieldName);
        using var work = new Workspace();
        using var h = Opened(work, out _);
        Pick(h, key);
        Enter(h, field, typed).Key(Keys.kbEnter)
            .Do(() =>
            {
                ColourDialog picker = Picker(h); // still there, and no box over it
                Assert.Equal(typed, picker.Input(field)!.Data);
                Assert.Same(picker.Input(field), picker.current);
                Assert.Contains(picker.Error![..12], ModalText(h));
                Assert.Contains("OK is blocked", ModalText(h));
                Assert.False(h.Editor.Session.IsDirty);
            })
            .Key(Keys.kbEsc)
            .Do(() => Assert.False(h.Editor.Session.IsDirty || h.Editor.Session.CanUndo))
            .Alt('X').Run();
    }

    [Fact]
    public void A_cell_colour_has_no_alpha_controls_and_says_why_alpha_is_refused()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        Pick(h, Cell)
            .Do(() =>
            {
                Assert.Null(Picker(h).Input(PickerField.Alpha));
                Assert.Null(Picker(h).Bar(PickerField.Alpha));
                Assert.Contains("a cell color is opaque", ModalText(h));
                Assert.Contains("Every cell pair with this index changes", ModalText(h));
            })
            .Type("#11223380")
            .Do(() =>
            {
                Assert.Contains("no alpha", Picker(h).Error!);
                Assert.Equal("#11223380", Picker(h).Hex.Data); // not stripped
            })
            .Key(Keys.kbEsc).Alt('X').Run();
    }

    [Fact]
    public void Another_fields_edit_never_overwrites_an_invalid_one()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        Pick(h, Accent);
        Enter(h, PickerField.Red, "300");
        Enter(h, PickerField.Green, "10")
            .Do(() =>
            {
                Assert.Equal("300", Picker(h).Input(PickerField.Red)!.Data);
                Assert.NotNull(Picker(h).Error);
            });
        Enter(h, PickerField.Red, "30")
            .Do(() => Assert.Null(Picker(h).Error))
            .Key(Keys.kbEnter)
            .Do(() => Assert.StartsWith("#1E0A", Colour(h)))
            .Alt('X').Type("d").Run();
    }

    [Fact]
    public void An_entry_that_was_no_colour_yet_comes_along_and_cancel_keeps_it()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        Select(h, Accent).Alt('V').Type("#12G").Key(Keys.kbCtrlEnter)
            .Do(() =>
            {
                Assert.Equal("#12G", Picker(h).Hex.Data);
                Assert.NotNull(Picker(h).Error);
            })
            .Key(Keys.kbEsc)
            .Do(() =>
            {
                Assert.Equal("#12G", h.Editor.Value.Data);
                Assert.True(h.Editor.Session.HasErrors);
            })
            .Key(Keys.kbEnter).Type("#123456").Key(Keys.kbEnter)
            .Do(() =>
            {
                Assert.False(h.Editor.Session.HasErrors);
                Assert.Equal("#123456", Colour(h));
            })
            .Key(Keys.kbCtrlZ)
            .Do(() => Assert.False(h.Editor.Session.IsDirty))
            .Alt('X').Run();
    }

    // ── Clipboard ────────────────────────────────────────────────────────────

    [Fact]
    public void Ctrl_V_pastes_and_Ctrl_C_copies()
    {
        using var work = new Workspace();
        using var clipboard = new TestClipboard("#0A0B0C80\r\n"); // a line copied from an editor
        using var h = Opened(work, out _);
        Pick(h, Accent).Key(Keys.kbCtrlV)
            .Do(() =>
            {
                Assert.Equal("#0A0B0C80", Picker(h).Hex.Data);
                Assert.Equal("128", Picker(h).Input(PickerField.Alpha)!.Data);
            });
        Enter(h, PickerField.Alpha, "255");
        Field(h, PickerField.Hex).Key(Keys.kbCtrlC)
            .Do(() => Assert.Equal("#0A0B0C", clipboard.Text))
            .Key(Keys.kbEsc).Alt('X').Run();
    }

    [Theory]
    [InlineData(nameof(PickerField.Hex), "#112233445566778899AABBCC")]
    [InlineData(nameof(PickerField.Red), "1000000000000")]
    public void A_paste_that_is_too_long_is_never_cut_into_a_value(string fieldName, string text)
    {
        PickerField field = Enum.Parse<PickerField>(fieldName);
        using var work = new Workspace();
        using var clipboard = new TestClipboard(text);
        using var h = Opened(work, out _);
        Pick(h, Accent);
        Field(h, field).Key(Keys.kbCtrlV)
            .Do(() =>
            {
                Assert.Equal(text, Picker(h).Input(field)!.Data);
                Assert.NotNull(Picker(h).Error);
            })
            .Key(Keys.kbEsc).Alt('X').Run();
    }

    // ── Reset ────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("button")]
    [InlineData("Alt+E")]
    [InlineData("F4")]
    public void Reset_waits_for_OK_and_is_one_step(string route)
    {
        using var work = new Workspace();
        using var h = Opened(work, out _, """ "colors": { "accent": "#654321" } """);
        Pick(h, Accent);
        if (route == "button") h.ClickButton("Reset to parent");
        else if (route == "F4") h.Key(Keys.kbF4);
        else h.Alt('E');
        h.Do(() =>
            {
                Assert.True(Picker(h).Candidate.Inherit);
                Assert.Contains("own value removed", ModalText(h));
                Assert.Equal("#654321", Colour(h)); // not yet
                Assert.False(h.Editor.Session.IsDirty);
            })
            .Key(Keys.kbEnter)
            .Do(() => Assert.False(Own(h)))
            .Key(Keys.kbCtrlZ)
            .Do(() =>
            {
                Assert.Equal("#654321", Colour(h));
                Assert.False(h.Editor.Session.IsDirty || h.Editor.Session.CanUndo);
            })
            .Alt('X').Run();
    }

    [Fact]
    public void A_cancelled_reset_removes_nothing()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _, """ "colors": { "accent": "#654321" } """);
        Pick(h, Accent).ClickButton("Reset to parent").Key(Keys.kbEsc)
            .Do(() => Assert.True(Own(h) && !h.Editor.Session.IsDirty))
            .Alt('X').Run();
    }

    [Fact]
    public void An_own_value_equal_to_the_parent_is_named_and_kept_until_reset()
    {
        using var work = new Workspace();
        string parent = Drivers.SDL.Themes.StyledThemeDocument.Create("x", "X", "", "modern-light", null).GetColor(Accent)!;
        using var h = Opened(work, out _, $$""" "colors": { "accent": "{{parent}}" } """);
        Pick(h, Accent)
            .Do(() => Assert.Contains("Own value, equal to the parent", ModalText(h)))
            .Key(Keys.kbEnter)
            .Do(() => Assert.True(Own(h) && !h.Editor.Session.IsDirty));
        Pick(h, Accent).ClickButton("Reset to parent").Key(Keys.kbEnter)
            .Do(() => Assert.True(!Own(h) && h.Editor.Session.IsDirty)) // a change, though not of the colour
            .Alt('X').Type("d").Run();
    }

    [Fact]
    public void Typing_the_parents_value_says_that_it_will_be_inherited()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        string? parent = null;
        Pick(h, Accent).Do(() => parent = Colour(h)).Type("#111111").Key(Keys.kbEnter);
        Pick(h, Accent)
            .Do(() => Picker(h).Hex.SelectAll(true))
            .Do(() =>
            {
                foreach (char c in parent!)
                {
                    TEvent key = default;
                    key.What = Events.evKeyDown;
                    key.keyDown.keyCode = c;
                    key.keyDown.charScan = new CharScanType((byte)c, 0);
                    key.keyDown.text = c.ToString();
                    TEventQueue.Enqueue(key);
                }
            }, "type the parent's value")
            .Do(() => Assert.Contains("equal to the parent, so it is inherited", ModalText(h)))
            .Key(Keys.kbEnter)
            .Do(() => Assert.False(Own(h)))
            .Alt('X').Run();
    }

    // ── Ways in and on ───────────────────────────────────────────────────────

    [Theory]
    [InlineData("Ctrl+Enter")]
    [InlineData("Ctrl+Enter in the field")]
    [InlineData("Edit button")]
    [InlineData("swatch beside the row")]
    [InlineData("Pick swatch")]
    [InlineData("double click")]
    [InlineData("menu")]
    public void Every_way_opens_the_same_picker(string route)
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        Select(h, Accent);
        switch (route)
        {
            case "Ctrl+Enter": h.Key(Keys.kbCtrlEnter); break;
            case "Ctrl+Enter in the field": h.Alt('V').Key(Keys.kbCtrlEnter); break;
            case "Edit button": h.ClickButton("Edit..."); break;
            case "swatch beside the row":
                h.Click(() => h.Editor.SwatchOf(Accent)!.MakeGlobal(new TPoint(0, 0)));
                break;
            case "Pick swatch":
                h.Click(() => DesignerHarness.Find<Swatch>(h.Editor).Single(s => s.Clicked != null).MakeGlobal(new TPoint(1, 0)));
                break;
            case "double click":
                for (int i = 0; i < 2; i++) h.Click(() => h.Editor.Properties.MakeGlobal(new TPoint(3, 0)));
                break;
            default: h.Alt('E').Type("c"); break;
        }
        h.Do(() => Assert.Contains("Accent", Picker(h).GetTitle(80)))
            .Key(Keys.kbEsc)
            .Do(() => Assert.Equal(Accent, h.Editor.Current!.Key))
            .Alt('X').Run();
    }

    [Fact]
    public void A_swatch_of_another_row_selects_that_row_first()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        Select(h, Accent)
            .Click(() => h.Editor.SwatchOf("colors.accentHover")!.MakeGlobal(new TPoint(1, 0)))
            .Do(() => Assert.Contains("Accent, hover", Picker(h).GetTitle(80)))
            .Key(Keys.kbEsc)
            .Do(() => Assert.Equal("colors.accentHover", h.Editor.Current!.Key))
            .Alt('X').Run();
    }

    [Fact]
    public void OK_next_and_previous_are_a_step_each_and_never_nest()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        Pick(h, Accent)
            .Do(() => Assert.DoesNotContain("previous", ModalText(h))) // the first of the three found
            .Type("#111111").Alt('N')
            .Do(() =>
            {
                Assert.Equal("#111111", Colour(h));
                Assert.Contains("hover", Picker(h).GetTitle(80));
                Assert.Single(DesignerHarness.Find<ColourDialog>(h.App.DeskTop!));
            })
            .Type("#222222").Alt('N')
            .Do(() => Assert.DoesNotContain("OK, next", ModalText(h))) // the last
            .Type("#333333").Alt('P')
            .Type("#444444").Key(Keys.kbEsc) // only this one's entry is dropped
            .Do(() =>
            {
                Assert.Equal("#222222", Colour(h, "colors.accentHover"));
                Assert.Equal("#333333", Colour(h, "colors.accentPressed"));
                Assert.Equal("colors.accentHover", h.Editor.Current!.Key);
            })
            .Key(Keys.kbCtrlZ, 3)
            .Do(() => Assert.False(h.Editor.Session.IsDirty || h.Editor.Session.CanUndo))
            .Alt('X').Run();
    }

    [Fact]
    public void An_invalid_entry_also_blocks_OK_next()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        Pick(h, Accent).Type("#12").Alt('N')
            .Do(() => Assert.Equal("#12", Picker(h).Hex.Data))
            .Do(() => Picker(h).Hex.SelectAll(true))
            .Type("#121212").Key(Keys.kbEnter)
            .Do(() =>
            {
                Assert.Null(h.Modal()); // a plain OK afterwards stays
                Assert.Equal("#121212", Colour(h));
            })
            .Alt('X').Type("d").Run();
    }

    [Fact]
    public void Enter_on_a_pair_keeps_the_edit_and_opens_the_other_colour()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        Pick(h, "colors.link").Type("#FFFFF0")
            .Do(() =>
            {
                Assert.Contains("low", ModalText(h));
                Assert.Contains("link / list", ModalText(h));
                Assert.Equal(new TColorRGB(0xFFFFF0u), Picker(h).SampleAfter.Ink);
            })
            .Alt('T').Key(Keys.kbEnter)
            .Do(() =>
            {
                Assert.Equal("#FFFFF0", Colour(h, "colors.link"));
                Assert.Contains("List", Picker(h).GetTitle(80));
            })
            .Key(Keys.kbEsc)
            .Do(() => Assert.Equal("colors.list", h.Editor.Current!.Key))
            .Alt('X').Type("d").Run();
    }

    // ── Keyboard, focus, layout ──────────────────────────────────────────────

    [Theory]
    [InlineData(Accent, 18)]
    [InlineData(Cell, 16)]
    public void Tab_visits_every_control_in_reading_order_and_says_what_it_is(string key, int atLeast)
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        var seen = new List<TView>();
        var said = new List<string>();
        Pick(h, key);
        for (int i = 0; i < 26; i++)
        {
            h.Do(() =>
            {
                seen.Add(Picker(h).current!);
                said.Add(ModalText(h).Split('\n')[10].Trim());
            }).Key(Keys.kbTab);
        }
        h.Do(() =>
            {
                TView[] round = [.. seen.Distinct()];
                Assert.True(round.Length >= atLeast, $"{round.Length} controls");
                Assert.Same(seen[0], seen[round.Length]); // and round again
                for (int i = 1; i < round.Length; i++)
                    Assert.True(round[i].origin.y > round[i - 1].origin.y
                        || (round[i].origin.y == round[i - 1].origin.y && round[i].origin.x > round[i - 1].origin.x), $"control {i}");
                Assert.Equal(round.Length, said.Take(round.Length).Distinct().Count()); // each its own description
            })
            .Key(Keys.kbEsc).Alt('X').Run();
    }

    [Fact]
    public void A_letter_typed_on_a_bar_presses_no_button()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        Pick(h, Accent).Type("#123456");
        Field(h, PickerField.Red).Key(Keys.kbTab).Type("ocen")
            .Do(() => Assert.False(Picker(h).Candidate.Inherit))
            .Key(Keys.kbEsc).Alt('X').Run();
    }

    [Fact]
    public void The_applications_keys_do_not_reach_the_document_under_the_picker()
    {
        using var work = new Workspace();
        using var h = Opened(work, out string file);
        string saved = File.ReadAllText(file);
        Pick(h, "colors.panel").Type("#EEEEEE").Key(Keys.kbEnter);
        Pick(h, Accent).Key(Keys.kbCtrlZ).Key(Keys.kbF2).Key(Keys.kbShiftF9)
            .Do(() =>
            {
                Assert.NotNull(Picker(h));
                Assert.Equal("#EEEEEE", Colour(h, "colors.panel"));
                Assert.Equal(saved, File.ReadAllText(file));
            })
            .Key(Keys.kbEsc).Alt('X').Type("d").Run();
    }

    [Fact]
    public void Closing_the_application_over_the_picker_never_commits()
    {
        using var work = new Workspace();
        using var h = Opened(work, out string file);
        string saved = File.ReadAllText(file);
        Pick(h, Accent).Type("#123456").Command(Constants.Views.cmQuit);
        h.Run(); // nothing unsaved, so no question either
        Assert.Equal(saved, File.ReadAllText(file));
        Assert.False(h.App.Editor?.Session.IsDirty == true);
    }

    [Fact]
    public void A_sample_keeps_its_caption_readable_in_an_unreadable_pair()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        Pick(h, "colors.link").Type("#FFFFFF")
            .Do(() =>
            {
                TPoint at = Picker(h).SampleAfter.MakeGlobal(new TPoint(0, 0));
                TScreenChar caption = TScreen.ScreenBuffer!.GetChar((uint)at.x, (uint)at.y);
                Assert.Equal('A', caption.Character);
                Assert.Null(caption.ForegroundRgb);
                Assert.Null(caption.BackgroundRgb);
            })
            .Key(Keys.kbEsc).Alt('X').Run();
    }

    [Fact]
    public void A_bar_cell_is_the_colour_that_a_click_on_it_sets()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        TColorRGB? offered = null;
        Pick(h, Accent).Type("#FF8000");
        foreach (PickerField field in new[] { PickerField.Red, PickerField.Green, PickerField.Hue, PickerField.Saturation, PickerField.Brightness })
        {
            h.Do(() =>
                {
                    TPoint at = Picker(h).Bar(field)!.MakeGlobal(new TPoint(11, 0));
                    offered = TScreen.ScreenBuffer!.GetChar((uint)at.x, (uint)at.y).BackgroundRgb;
                })
                .Click(() => Picker(h).Bar(field)!.MakeGlobal(new TPoint(11, 0)))
                .Do(() => Assert.True(offered == Colours.Shown(Picker(h).Candidate.Text, null),
                    $"{field}: offered {offered}, set {Picker(h).Candidate.Text}"), field.ToString());
        }
        h.Key(Keys.kbEsc).Alt('X').Run();
    }

    [Theory]
    [InlineData(80, 25, Accent)]
    [InlineData(80, 25, Cell)]
    [InlineData(80, 23, Accent)]
    [InlineData(80, 23, Cell)]
    [InlineData(120, 37, "colors.hotkeyOnAccent")]
    [InlineData(200, 60, "colors.panel")]
    public void The_picker_fits_and_nothing_overlaps(ushort columns, ushort rows, string key)
    {
        using var work = new Workspace();
        using var h = Opened(work, out _, columns: columns, rows: rows);
        Pick(h, key)
            .Do(() =>
            {
                TRect bounds = Picker(h).GetBounds();
                TPoint desk = h.App.DeskTop!.size;
                Assert.True(bounds.a.x >= 0 && bounds.a.y >= 0 && bounds.b.x <= desk.x && bounds.b.y <= desk.y);
                AssertLayout(Picker(h));
                string text = ModalText(h);
                foreach (string part in new[] { "OK", "Cancel", "Reset to parent", "Now", "Parent", "On OK", "Contrast" })
                    Assert.Contains(part, text);
            })
            .Key(Keys.kbEsc).Alt('X').Run();
    }

    [Fact]
    public void The_picker_follows_a_resize_of_the_screen()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        Pick(h, Accent).Type("#123456").Resize(80, 25)
            .Do(() =>
            {
                TRect bounds = Picker(h).GetBounds();
                TPoint desk = h.App.DeskTop!.size;
                Assert.True(bounds.a.x >= 0 && bounds.b.x <= desk.x && bounds.b.y <= desk.y, $"{bounds.b.x},{bounds.b.y}");
                Assert.Equal("#123456", Picker(h).Hex.Data);
            })
            .Resize(120, 37)
            .Key(Keys.kbEnter)
            .Do(() => Assert.Equal("#123456", Colour(h)))
            .Alt('X').Type("d").Run();
    }
}
