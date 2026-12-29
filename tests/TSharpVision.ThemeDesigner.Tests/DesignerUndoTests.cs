using TSharpVision.Constants;
using TSharpVision.ThemeDesigner.Dialogs;
using TSharpVision.ThemeDesigner.Editing;
using Tv = TSharpVision.Constants.Views;

namespace TSharpVision.ThemeDesigner.Tests;

/// <summary>
/// TV20e-8b-3: Undo and Redo through the application's own loops: keys, menu, status line, preview in front, save,
/// discard, close. No test calls a command handler.
/// </summary>
public sealed class DesignerUndoTests
{
    private const string Accent = "colors.accent";
    private const string Panel = "colors.panel";

    private static DesignerHarness Opened(Workspace work, out string file, ushort columns = 120, ushort rows = 37,
        RecordingService? service = null, string extra = "")
    {
        file = work.Theme("brand", extra, name: "Brand");
        return new DesignerHarness(work.Root, service == null ? null : () => service, file, columns, rows);
    }

    private static DesignerHarness Select(DesignerHarness h, string key) =>
        h.Key(Keys.kbCtrlF).Type(key).Key(Keys.kbEnter).Key(Keys.kbCtrlPgUp)
            .Do(() => Assert.Equal(key, h.Editor.Current!.Key), $"select {key}");

    // One key per pass, as a person types.
    private static DesignerHarness Typed(DesignerHarness h, string key, string text)
    {
        Select(h, key).Alt('V'); // TV20e-8b-4: Enter on a colour opens the picker
        foreach (char c in text) h.Type(c.ToString());
        return h;
    }

    private static string? Colour(DesignerHarness h, string key) => h.Editor.Session.Document.GetColor(key);

    private static bool Own(DesignerHarness h, string key) => h.Editor.Session.Document.IsOverridden(key);

    private static DesignerHarness ShiftCtrlZ(DesignerHarness h) => h.Do(() =>
    {
        TEvent key = default;
        key.What = Events.evKeyDown;
        key.keyDown.keyCode = Keys.kbCtrlZ;
        key.keyDown.charScan = new CharScanType(Keys.kbCtrlZ);
        key.keyDown.controlKeyState = Keys.kbShift | Keys.kbCtrlShift; // as the SDL driver reports it
        TEventQueue.Enqueue(key);
    }, "Ctrl+Shift+Z");

    private static DesignerHarness Burst(DesignerHarness h, string text, ushort then) => h.Do(() =>
    {
        foreach (char c in text)
        {
            TEvent key = default;
            key.What = Events.evKeyDown;
            key.keyDown.keyCode = c;
            key.keyDown.charScan = new CharScanType((byte)c, 0);
            key.keyDown.text = c.ToString();
            TEventQueue.Enqueue(key);
        }
        TEvent last = default;
        last.What = Events.evKeyDown;
        last.keyDown.keyCode = then;
        last.keyDown.charScan = new CharScanType(then);
        TEventQueue.Enqueue(last);
    }, "type, and a key before the next idle pass");

    [Theory]
    [InlineData(80, 25)]
    [InlineData(120, 37)]
    public void Typing_is_one_step_and_two_properties_are_two(int columns, int rows)
    {
        using var work = new Workspace();
        using var h = Opened(work, out string file, (ushort)columns, (ushort)rows);
        string before = File.ReadAllText(file);
        Typed(h, Accent, "#123456").Key(Keys.kbEnter);
        Typed(h, Panel, "#EEEEEE")
            .Key(Keys.kbCtrlZ) // still in the field: the step ends here
            .Do(() =>
            {
                Assert.False(Own(h, Panel));
                Assert.Equal("#123456", Colour(h, Accent));
                Assert.Equal(Colour(h, Panel), h.Editor.Value.Data);
                Assert.StartsWith("Undo: Panel", h.Editor.StatusText, StringComparison.Ordinal);
            })
            .Key(Keys.kbCtrlZ)
            .Do(() =>
            {
                Assert.False(Own(h, Accent));                   // the whole word, not its last character
                Assert.Equal(Accent, h.Editor.Current!.Key);    // what changed is selected
                Assert.False(h.Editor.Session.IsDirty);
                Assert.DoesNotContain("*", h.Editor.GetTitle(80));
                Assert.False(TView.CommandEnabled(Cmd.Undo));
                Assert.True(TView.CommandEnabled(Cmd.Redo));
            })
            .Key(Keys.kbCtrlY)
            .Do(() => Assert.Equal("#123456", Colour(h, Accent)));
        ShiftCtrlZ(h)
            .Do(() =>
            {
                Assert.Equal("#EEEEEE", Colour(h, Panel));
                Assert.EndsWith("*", h.Editor.GetTitle(80));
                Assert.False(TView.CommandEnabled(Cmd.Redo));
            })
            .Alt('X').Type("d");
        h.Run();
        Assert.Equal(before, File.ReadAllText(file));
    }

    [Fact]
    public void Leaving_the_field_and_coming_back_is_a_second_step()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        Typed(h, Accent, "#111111").Key(Keys.kbTab).Key(Keys.kbShiftTab).Type("#222222")
            .Key(Keys.kbCtrlZ).Do(() => Assert.Equal("#111111", Colour(h, Accent)))
            .Key(Keys.kbCtrlZ).Do(() => Assert.False(Own(h, Accent)))
            .Alt('X').Run();
    }

    [Theory]
    [InlineData(80, 25)]
    [InlineData(120, 37)]
    public void Ctrl_Z_works_at_once_after_the_first_keystroke(int columns, int rows)
    {
        using var work = new Workspace();
        using var h = Opened(work, out _, (ushort)columns, (ushort)rows);
        Select(h, Accent).Alt('V');
        Burst(h, "#123456", Keys.kbCtrlZ) // before the menu has heard that Undo is possible
            .Do(() => Assert.False(Own(h, Accent)))
            .Alt('X').Run();
    }

    [Theory]
    [InlineData("colors.accent", "#12345G")]
    [InlineData("colors.accent", "#1234567")]
    [InlineData("metrics.controlRadius", "30")]
    [InlineData("name", "")]
    public void An_invalid_edit_makes_no_step_and_undo_drops_it(string key, string text)
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        string? shown = null;
        Select(h, key).Do(() => shown = h.Editor.Value.Data).Alt('V');
        if (text.Length == 0) h.Key(Keys.kbDel);
        foreach (char c in text) h.Type(c.ToString());
        h.Do(() =>
            {
                Assert.True(h.Editor.Session.HasErrors);
                Assert.False(h.Editor.Session.Document.CanUndo);
                Assert.False(h.Editor.Session.Document.IsDirty); // the value from before the typing
                Assert.True(TView.CommandEnabled(Cmd.Undo));
            })
            .Key(Keys.kbEnter).Key(Keys.kbCtrlZ)
            .Do(() =>
            {
                Assert.False(h.Editor.Session.HasErrors);
                Assert.False(h.Editor.Session.IsDirty);
                Assert.Equal(shown, h.Editor.Value.Data);
                Assert.False(TView.CommandEnabled(Cmd.Undo));
                Assert.False(TView.CommandEnabled(Cmd.Redo));
            })
            .Alt('X').Run();
    }

    [Fact]
    public void An_invalid_entry_waits_for_the_redo_it_would_hide()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        Typed(h, Accent, "#111111").Key(Keys.kbCtrlZ);
        Typed(h, Panel, "#EE")
            .Do(() => Assert.False(TView.CommandEnabled(Cmd.Redo)))
            .Key(Keys.kbEsc)
            .Key(Keys.kbCtrlY)
            .Do(() => Assert.Equal("#111111", Colour(h, Accent)))
            .Alt('X').Type("d").Run();
    }

    [Fact]
    public void The_menu_undoes_and_redoes()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        Typed(h, Accent, "#123456").Key(Keys.kbEnter)
            .Alt('E').Type("u").Do(() => Assert.False(Own(h, Accent)))
            .Alt('E').Type("d").Do(() => Assert.True(Own(h, Accent)))
            .Alt('X').Type("d").Run();
    }

    [Fact]
    public void The_status_line_undoes_by_mouse()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        Typed(h, Accent, "#123456").Key(Keys.kbEnter)
            .Click(() =>
            {
                int row = h.App.size.y - 1;
                int column = h.Screen().Split('\n')[row].IndexOf("Ctrl+Z Undo", StringComparison.Ordinal);
                Assert.True(column >= 0);
                return new TPoint(column + 2, row);
            })
            .Do(() => Assert.False(Own(h, Accent)))
            .Alt('X').Run();
    }

    [Fact]
    public void Only_hints_that_fit_are_shown_and_the_keys_work_anyway()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        h.Do(() => Assert.Contains("Ctrl+Y Redo", h.Screen()))
            .Resize(80, 25)
            .Do(() =>
            {
                string[] hints = DesignerHarness.Find<TStatusLine>(h.App).Single().Defs!.Items is { } first ? Texts(first) : [];
                // TV20e-8d-1: the owner's order fills 80 columns up to New, and Exit keeps its place.
                Assert.Contains("~Ctrl+N~ New", hints);
                Assert.Contains("~Alt+X~ Exit", hints);
                Assert.DoesNotContain("~Ctrl+Z~ Undo", hints);
                Assert.DoesNotContain("~Ctrl+Y~ Redo", hints);
            });
        Typed(h, Accent, "#123456").Key(Keys.kbCtrlZ).Key(Keys.kbCtrlY)
            .Do(() => Assert.True(Own(h, Accent)))
            .Resize(120, 37)
            .Do(() => Assert.Contains("Ctrl+Y Redo", h.Screen()))
            .Alt('X').Type("d");
        h.Run();

        static string[] Texts(TStatusItem first)
        {
            var texts = new List<string>();
            for (TStatusItem? item = first; item != null; item = item.Next)
                if (item.Text is { } text) texts.Add(text);
            return [.. texts];
        }
    }

    [Fact]
    public void Nothing_is_offered_without_a_theme_or_a_history()
    {
        using var work = new Workspace();
        using var h = new DesignerHarness(work.Root);
        h.Key(Keys.kbEsc)
            .Do(() => Assert.False(TView.CommandEnabled(Cmd.Undo) || TView.CommandEnabled(Cmd.Redo)))
            .Key(Keys.kbCtrlZ).Key(Keys.kbCtrlY)
            .Alt('X').Run();
    }

    [Fact]
    public void Choices_numbers_resets_names_and_parents_are_steps()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _, extra: """ "colors": { "accent": "#654321" } """);
        Select(h, "decoration.corners").Key(Keys.kbEnter).Key(Keys.kbDown).Key(Keys.kbEnter);
        Typed(h, "metrics.borderWidth", "2.5").Key(Keys.kbEnter);
        Select(h, Accent).Key(Keys.kbF4);
        Typed(h, "name", "Acme").Key(Keys.kbEnter)
            .Key(Keys.kbCtrlZ).Do(() => Assert.Equal("Brand", h.Editor.Session.Document.Name))
            .Key(Keys.kbCtrlZ).Do(() => Assert.Equal("#654321", Colour(h, Accent)))
            .Key(Keys.kbCtrlZ).Do(() => Assert.False(h.Editor.Session.Document.GetProperty("metrics.borderWidth").IsOverridden))
            .Key(Keys.kbCtrlZ)
            .Do(() =>
            {
                Assert.False(h.Editor.Session.Document.GetProperty("decoration.corners").IsOverridden);
                Assert.False(h.Editor.Session.IsDirty);
            })
            .Command(Cmd.ChangeParent).Key(Keys.kbDown).Key(Keys.kbEnter)
            .Do(() => Assert.Equal("modern-dark", h.Editor.Session.Document.BaseThemeId))
            .Key(Keys.kbCtrlZ)
            .Do(() =>
            {
                Assert.Equal("modern-light", h.Editor.Session.Document.BaseThemeId);
                Assert.False(h.Editor.Session.IsDirty);
            })
            .Alt('X').Run();
    }

    [Fact]
    public void A_cancelled_dialog_is_no_step()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        Select(h, "decoration.corners").Key(Keys.kbEnter).Key(Keys.kbDown).Key(Keys.kbEsc);
        Select(h, ThemeProperties.UiFontKey).Key(Keys.kbEnter).Type("system:tsv-none.ttf").Key(Keys.kbEsc)
            .Do(() => Assert.False(TView.CommandEnabled(Cmd.Undo)))
            .Alt('X').Run();
    }

    [Fact]
    public void A_dialog_in_front_keeps_the_undo_keys_from_the_document()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        Typed(h, Accent, "#123456").Key(Keys.kbEnter);
        Select(h, "decoration.corners").Key(Keys.kbEnter)
            .Key(Keys.kbCtrlZ)
            .Do(() =>
            {
                Assert.IsType<ChoiceDialog>(h.Modal());
                Assert.True(Own(h, Accent));
            })
            .Key(Keys.kbEsc).Alt('X').Type("d").Run();
    }

    [Fact]
    public void Save_is_the_clean_point_and_can_be_undone_past()
    {
        using var work = new Workspace();
        using var h = Opened(work, out string file);
        string saved = "";
        Typed(h, Accent, "#123456").Key(Keys.kbF2).ClickButton("OK")
            .Do(() =>
            {
                Assert.False(h.Editor.Session.IsDirty);
                saved = File.ReadAllText(file);
            })
            .Key(Keys.kbCtrlZ)
            .Do(() =>
            {
                Assert.True(h.Editor.Session.IsDirty);
                Assert.Equal(saved, File.ReadAllText(file)); // never written by undo
            })
            .Key(Keys.kbCtrlY)
            .Do(() =>
            {
                Assert.False(h.Editor.Session.IsDirty);
                Assert.Contains("As saved", h.Editor.StatusText);
            })
            .Key(Keys.kbCtrlZ)
            .Alt('X').Type("s");
        h.Run();
        Assert.DoesNotContain("#123456", File.ReadAllText(file));
    }

    [Fact]
    public void Closing_after_undoing_everything_asks_nothing()
    {
        using var work = new Workspace();
        using var h = Opened(work, out _);
        Typed(h, Accent, "#123456").Key(Keys.kbCtrlZ).Key(Keys.kbCtrlW)
            .Do(() =>
            {
                Assert.Null(h.Modal());
                Assert.Null(h.App.Editor);
                Assert.False(TView.CommandEnabled(Cmd.Redo));
            })
            .Alt('X').Run();
    }

    [Theory]
    [InlineData("revert")]
    [InlineData("open")]
    [InlineData("new")]
    public void Discard_starts_a_new_history(string route)
    {
        using var work = new Workspace();
        string other = work.Theme("other");
        using var h = Opened(work, out _);
        Typed(h, Accent, "#111111").Key(Keys.kbEnter);
        Typed(h, Panel, "#EEEEEE").Key(Keys.kbCtrlZ);
        if (route == "revert") h.Command(Cmd.Revert).ClickButton("OK");
        else if (route == "open") h.Key(Keys.kbF3).Type(other).Key(Keys.kbEnter).Type("d");
        else h.Key(Keys.kbCtrlN).Type("fresh").Key(Keys.kbEnter).Type("d");
        h.Do(() =>
            {
                Assert.False(h.Editor.Session.CanUndo || h.Editor.Session.CanRedo);
                Assert.False(TView.CommandEnabled(Cmd.Undo) || TView.CommandEnabled(Cmd.Redo));
            })
            .Alt('X');
        if (route == "new") h.Type("d"); // a new theme is unsaved by itself
        h.Run();
    }

    [Fact]
    public void Undo_from_inside_the_preview_works_on_the_editors_theme()
    {
        using var work = new Workspace();
        var service = new RecordingService(Path.Combine(work.Root, "staging"));
        using var h = Opened(work, out string file, service: service);
        string saved = "";
        Typed(h, Accent, "#123456").Key(Keys.kbF2).ClickButton("OK")
            .Do(() => saved = File.ReadAllText(file))
            .Key(Keys.kbShiftF9)
            .Do(() =>
            {
                Assert.Same(h.App.PreviewWindow, h.Window());
                service.Calls.Clear();
            })
            .Key(Keys.kbCtrlZ)
            .Do(() =>
            {
                Assert.False(Own(h, Accent));
                Assert.Same(h.Editor, h.Window());
                Assert.NotNull(h.App.PreviewWindow);
                Assert.Empty(service.Calls); // saved-only preview
                Assert.Equal(saved, File.ReadAllText(file));
            })
            .Key(Keys.kbF8)
            .Do(() => Assert.Equal("modern-light", service.ActiveThemeId))
            .Alt('X').Type("d");
        h.Run();
    }
}
