using TSharpVision.Constants;
using TSharpVision.ThemeDesigner.Dialogs;
using TSharpVision.ThemeDesigner.Editing;
using TSharpVision.ThemeDesigner.HelpSystem;
using TSharpVision.ThemeDesigner.Views;
using static TSharpVision.ThemeDesigner.Tests.ColourScript;
using Tv = TSharpVision.Constants.Views;

namespace TSharpVision.ThemeDesigner.Tests;

/// <summary>TV20e-8d-2: the integrated help through real events in the Designer's own loops.</summary>
public sealed class DesignerHelpTests
{
    private const string LongName = "A theme with a name that goes on for nearly all of sixty-four";

    private static DesignerHarness Opened(Workspace work, string extra = "", ushort columns = 120, ushort rows = 37,
        RecordingService? service = null, string? name = null)
    {
        service ??= new RecordingService(Path.Combine(work.Root, "staging"));
        return new DesignerHarness(work.Root, () => service, work.Theme("brand", extra, name: name), columns, rows);
    }

    private static THelpViewer Viewer(DesignerHarness h) => Assert.IsType<DesignerHelpWindow>(h.Modal()).Viewer!;

    private static string Text(THelpTopic topic)
    {
        string text = "";
        for (TParagraph? p = topic.paragraphs; p != null; p = p.next) text += p.Text;
        return text.Replace('ÿ', ' ');
    }

    private static string Title(DesignerHarness h) => Text(Viewer(h).topic).Split('\n')[0].Trim();

    private static string LinkText(THelpViewer viewer)
    {
        TCrossRef link = viewer.topic.crossRefs![viewer.selected - 1]!;
        return Text(viewer.topic).Substring(link.offset, link.length);
    }

    private static string LastLine(DesignerHarness h) => h.Screen().Split('\n')[h.App.size.y - 1];

    // Everything a help window must leave as it found it: focus, fields with cursor and selection, lists, document.
    private static string State(DesignerHarness h)
    {
        var parts = new List<string>();
        for (TView? view = h.App.DeskTop; view != null; view = (view as TGroup)?.current)
            parts.Add($"{view.GetType().Name}#{view.GetHashCode()}:{view.state & (Tv.sfSelected | Tv.sfFocused | Tv.sfActive)}");
        foreach (TInputLine input in DesignerHarness.Find<TInputLine>(h.App.DeskTop!))
            parts.Add($"field#{input.GetHashCode()}='{input.Data}' {input.CurPos} {input.FirstPos} {input.SelStart} {input.SelEnd}");
        foreach (TListViewer list in DesignerHarness.Find<TListViewer>(h.App.DeskTop!))
            parts.Add($"list#{list.GetHashCode()} {list.focused} {list.topItem} {list.range}");
        if (h.App.Editor is { } editor)
        {
            EditSession s = editor.Session;
            parts.Add($"document {s.IsDirty} {s.CanUndo} {s.CanRedo} {s.Document.Name} {s.Document.GetColor(Accent)} {s.Problems.Count}");
            parts.Add($"status {editor.StatusText} {editor.Current?.Key}");
        }
        if (h.App.Live.Window is { } live) parts.Add($"preview {live.View.Theme?.GetHashCode()} {live.StateText}");
        if (h.App.PreviewWindow is { } saved) parts.Add($"saved {saved.GetHashCode()}");
        return string.Join('\n', parts);
    }

    private static DesignerHarness HelpAndBack(DesignerHarness h, string expectedTitle)
    {
        string before = "";
        return h.Do(() => before = State(h))
            .Key(Keys.kbF1)
            .Do(() => Assert.Contains(expectedTitle, Title(h)), $"help shows {expectedTitle}")
            .Key(Keys.kbEsc)
            .Do(() =>
            {
                Assert.Null(h.App.Manual.Window);
                Assert.Equal(before, State(h));
            }, $"all as before {expectedTitle}");
    }

    // ── F1 ───────────────────────────────────────────────────────────────────

    public static IEnumerable<object[]> EveryKey() => ThemeProperties.Rows.Select(row => new object[] { row.Key });

    [Theory]
    [MemberData(nameof(EveryKey))]
    public void F1_opens_the_selected_propertys_own_topic(string key)
    {
        using var work = new Workspace();
        using var h = Opened(work);
        Select(h, key);
        HelpAndBack(h, $" - {key}").Do(() => Assert.False(h.Editor.Session.IsDirty)).Alt('X').Run();
    }

    [Theory]
    [InlineData("colors.accent", "colors.accent")]
    [InlineData("metrics.shadowOffset", "metrics.shadowOffset")]
    [InlineData("name", "name")]
    public void F1_from_the_value_field_is_the_propertys_too(string key, string expected)
    {
        using var work = new Workspace();
        using var h = Opened(work);
        Select(h, key).Alt('V').Key(Keys.kbEnd).Key(Keys.kbLeft);
        HelpAndBack(h, $" - {expected}").Alt('X').Run();
    }

    [Theory]
    [InlineData(1, "Theme files")]
    [InlineData(2, "Surfaces - colors")]
    [InlineData(5, "Accent, focus - colors")]
    [InlineData(13, "Cell palette")]
    [InlineData(14, "Metrics")]
    [InlineData(15, "Decoration")]
    [InlineData(16, "Frames")]
    [InlineData(19, "Typography and fonts")]
    [InlineData(20, "Assets and logo")]
    public void F1_on_a_group_is_that_sections(int down, string title)
    {
        using var work = new Workspace();
        using var h = Opened(work);
        h.Alt('G').Key(Keys.kbCtrlPgUp).Key(Keys.kbDown, down);
        HelpAndBack(h, title).Alt('X').Run();
    }

    [Theory]
    [InlineData("find", "Groups and Find")]
    [InlineData("pairs", "Contrast")]
    [InlineData("finding", "Contrast")]
    [InlineData("error", " - metrics.borderWidth")]
    [InlineData("live", "Live preview")]
    [InlineData("saved", "Apply saved")]
    public void F1_in_another_area_is_the_most_specific_topic(string area, string title)
    {
        using var work = new Workspace();
        using var h = Opened(work, """ "colors": { "link": "#FFFFF0" } """);
        switch (area)
        {
            case "find": h.Key(Keys.kbCtrlF).Type("accent"); break;
            case "pairs": Select(h, "colors.link").Alt('T'); break;
            case "finding": h.Alt('O'); break;
            case "error":
                Select(h, "metrics.borderWidth").Alt('V').Type("99").Alt('O').Key(Keys.kbCtrlPgUp);
                break;
            case "live": h.Key(Keys.kbF9).Key(Keys.kbF6); break;
            default: h.Key(Keys.kbShiftF9); break;
        }
        HelpAndBack(h, title);
        if (area == "error") h.Alt('R').Key(Keys.kbEsc);
        h.Alt('X').Run();
    }

    [Theory]
    [InlineData("picker", "Color picker")]
    [InlineData("picker pairs", "Contrast")]
    [InlineData("choice", " - decoration.buttons")]
    [InlineData("font", "Font list")]
    [InlineData("font import", "Import a font")]
    [InlineData("logo", "Import a logo")]
    [InlineData("logo import", "Import a logo")]
    [InlineData("text", " - name")]
    [InlineData("whole", "Whole values")]
    [InlineData("path", "Theme files")]
    [InlineData("palette", "Cell palette table")]
    [InlineData("palette pairs", "Classic cell attributes")]
    [InlineData("new", "New theme")]
    [InlineData("folder", "Theme files")]
    [InlineData("open", "Open a theme")]
    [InlineData("save as", "Save and Save As")]
    [InlineData("parent", "Change the parent")]
    [InlineData("about", " - colors.accent")]
    public void F1_works_over_every_dialog_and_keeps_its_candidate(string dialog, string title)
    {
        using var work = new Workspace();
        using var h = Opened(work, name: LongName);
        h.Key(Keys.kbF9);
        int escapes = 1;
        switch (dialog)
        {
            case "picker": Pick(h, Accent).Type("#445566").Key(Keys.kbLeft, 2); break;
            case "picker pairs": Pick(h, Accent).Type("#445566").Alt('T').Key(Keys.kbDown); break;
            case "choice": Select(h, "decoration.buttons").Key(Keys.kbEnter).Key(Keys.kbDown); break;
            case "font": Select(h, ThemeProperties.UiFontKey).Key(Keys.kbEnter).Type("system:candidate.ttf").Key(Keys.kbLeft); break;
            case "font import":
                Select(h, ThemeProperties.UiFontKey).Key(Keys.kbEnter).Type("system:kept.ttf").Alt('I').Type("half-typed");
                escapes = 2;
                break;
            case "logo": Select(h, ThemeProperties.LogoPathKey).Key(Keys.kbEnter).Type("mark.png"); break;
            case "logo import":
                Select(h, ThemeProperties.LogoPathKey).Key(Keys.kbEnter).Alt('I').Type("half-typed");
                escapes = 2;
                break;
            case "text": Select(h, "name").Key(Keys.kbEnter).Type("candidate").Key(Keys.kbLeft); break;
            case "whole": Select(h, Accent).Command(Cmd.WholeValue); break;
            case "path": h.Command(Cmd.ThemePath); break;
            case "palette": h.Key(Keys.kbF7).Key(Keys.kbRight, 2); break;
            case "palette pairs": h.Key(Keys.kbF7).Alt('R').Key(Keys.kbDown); break;
            case "new": h.Key(Keys.kbCtrlN).Type("half"); break;
            case "folder":
                h.Key(Keys.kbCtrlN).Alt('B');
                escapes = 2;
                break;
            case "open": h.Key(Keys.kbF3).Type("half"); break;
            case "save as": h.Command(Cmd.SaveAs).Type("half"); break;
            case "parent": h.Command(Cmd.ChangeParent).Key(Keys.kbDown); break;
            default: Select(h, Accent).Key(Keys.kbShiftF1); break;
        }
        HelpAndBack(h, title)
            .Do(() => Assert.NotNull(h.Modal())) // the dialog is still there
            .Key(Keys.kbEsc, escapes)
            .Do(() =>
            {
                Assert.Null(h.Modal());
                Assert.False(h.Editor.Session.IsDirty); // help committed nothing
                Assert.False(h.Editor.Session.CanUndo);
            })
            .Alt('X').Run();
    }

    [Fact]
    public void F1_before_a_theme_is_open_is_getting_started_and_then_the_overview()
    {
        using var work = new Workspace();
        using var h = new DesignerHarness(work.Root);
        HelpAndBack(h, "Getting started").Key(Keys.kbEsc);
        HelpAndBack(h, "Theme Designer overview").Alt('X').Run();
    }

    [Fact]
    public void F1_in_the_unsaved_question_neither_saves_nor_discards()
    {
        using var work = new Workspace();
        using var h = Opened(work);
        Select(h, Accent).Key(Keys.kbEnter).Type("#123456").Key(Keys.kbEnter).Key(Keys.kbCtrlW);
        HelpAndBack(h, "Unsaved changes")
            .Do(() => Assert.IsType<UnsavedDialog>(h.Modal()))
            .Key(Keys.kbEsc)
            .Do(() => Assert.Equal("#123456", Colour(h)))
            .Alt('X').Type("d").Run();
    }

    [Fact]
    public void F1_in_the_choice_dialog_then_OK_still_takes_the_highlighted_value()
    {
        using var work = new Workspace();
        using var h = Opened(work);
        Select(h, "decoration.buttons").Key(Keys.kbEnter).Key(Keys.kbDown).Key(Keys.kbF1).Key(Keys.kbEsc).Key(Keys.kbEnter)
            .Do(() => Assert.Equal("bevel", h.Editor.Session.Document.GetProperty("decoration.buttons").Value!.ToString()))
            .Alt('X').Type("d").Run();
    }

    [Fact]
    public void F1_ends_no_typing_so_it_stays_one_undo_step()
    {
        using var work = new Workspace();
        using var h = Opened(work);
        Select(h, "metrics.controlRadius").Alt('V').Type("1")
            .Key(Keys.kbF1).Key(Keys.kbEsc)
            .Type("2")
            .Do(() => Assert.Equal("12", h.Editor.Value.Data))
            .Key(Keys.kbCtrlZ)
            .Do(() =>
            {
                Assert.False(h.Editor.Session.Document.GetProperty("metrics.controlRadius").IsOverridden);
                Assert.False(h.Editor.Session.CanUndo);
            })
            .Alt('X').Run();
    }

    [Fact]
    public void F1_keeps_an_entry_that_is_no_value_yet()
    {
        using var work = new Workspace();
        using var h = Opened(work);
        Select(h, Accent).Alt('V').Type("#12G");
        HelpAndBack(h, " - colors.accent")
            .Type("5")
            .Do(() => Assert.Equal("#12G5", h.Editor.Value.Data))
            .Key(Keys.kbEsc).Alt('X').Run();
    }

    [Fact]
    public void F1_on_a_menu_item_closes_the_menu_and_explains_the_item()
    {
        using var work = new Workspace();
        using var h = Opened(work);
        h.Alt('E').Key(Keys.kbF1).Do(() => { })
            .Do(() => Assert.Equal("Undo and redo", Title(h)))
            .Key(Keys.kbEsc)
            .Do(() => Assert.Same(h.Editor, h.Window()));
        HelpAndBack(h, " - id").Alt('X').Run(); // and the item is not remembered
    }

    [Fact]
    public void F1_from_the_samples_open_menu_is_the_live_previews()
    {
        using var work = new Workspace();
        using var h = Opened(work);
        h.Key(Keys.kbF9).Key(Keys.kbF6).Alt('M').Key(Keys.kbF1).Do(() => { })
            .Do(() => Assert.Equal("Live preview", Title(h)))
            .Key(Keys.kbEsc)
            .Do(() => Assert.Same(h.App.Live.Window, h.Window()))
            .Alt('X').Run();
    }

    [Fact]
    public void F1_inside_help_explains_help()
    {
        using var work = new Workspace();
        using var h = Opened(work);
        h.Key(Keys.kbF1).Key(Keys.kbF1)
            .Do(() => Assert.Equal("Using help", Title(h)))
            .Key(Keys.kbBack)
            .Do(() => Assert.EndsWith(" - id", Title(h)))
            .Key(Keys.kbEsc).Alt('X').Run();
    }

    // ── Contents, links, history ─────────────────────────────────────────────

    [Fact]
    public void The_Help_menu_opens_Contents_Index_and_the_shortcuts()
    {
        using var work = new Workspace();
        using var h = Opened(work);
        h.Alt('H').Type("c")
            .Do(() => Assert.Equal("Theme Designer Help - Contents", Title(h)))
            .Key(Keys.kbEsc)
            .Alt('H').Type("i")
            .Do(() => Assert.Equal("Index", Title(h)))
            .Key(Keys.kbEsc)
            .Alt('H').Type("k")
            .Do(() => Assert.Equal("Keyboard shortcuts", Title(h)))
            .Key(Keys.kbEsc).Alt('X').Run();
    }

    [Fact]
    public void Contents_has_the_thirteen_sections_of_the_manual()
    {
        using var work = new Workspace();
        using var h = Opened(work);
        h.Command(Cmd.HelpContents)
            .Do(() =>
            {
                string text = Text(Viewer(h).topic);
                foreach (string section in new[]
                         {
                             "Getting Started", "Theme Files and Inheritance", "Workspace and Navigation", "Colors and Cell Palette",
                             "Metrics", "Decoration", "Typography and Fonts", "Assets and Logos", "Contrast and Validation",
                             "Undo/Redo", "Live Preview", "Keyboard Shortcuts", "Troubleshooting",
                         })
                    Assert.Contains($" {section}\n", text);
            })
            .Key(Keys.kbEsc).Alt('X').Run();
    }

    [Theory]
    [InlineData("metrics.shadowOffset", "decoration.shadows", " - decoration.shadows")]
    [InlineData("decoration.shadows", "metrics.shadowOffset", " - metrics.shadowOffset")]
    [InlineData("typography.uiFont", "importing a font", "Import a font")]
    [InlineData("cellPalette.magenta", "classic cell attributes", "Classic cell attributes")]
    [InlineData("cellPalette.magenta", "Contrast", "Contrast")]
    public void A_cross_link_is_followed_by_keys_and_Backspace_returns_to_it(string key, string link, string title)
    {
        using var work = new Workspace();
        using var h = Opened(work);
        int times = 0;
        Select(h, key).Key(Keys.kbF1)
            .Do(() =>
            {
                THelpViewer viewer = Viewer(h);
                string text = Text(viewer.topic);
                times = viewer.topic.crossRefs!.ToList().FindIndex(r => text.Substring(r!.offset, r.length) == link);
                Assert.True(times >= 0, $"{key} has no link '{link}'");
                for (int i = 0; i < times; i++)
                {
                    TEvent tab = default;
                    tab.What = Events.evKeyDown;
                    tab.keyDown.keyCode = Keys.kbTab;
                    tab.keyDown.charScan = new CharScanType(Keys.kbTab);
                    TEventQueue.Enqueue(tab);
                }
            })
            .Do(() => Assert.Equal(link, LinkText(Viewer(h))))
            .Key(Keys.kbEnter)
            .Do(() => Assert.Contains(title, Title(h)))
            .Key(Keys.kbBack)
            .Do(() =>
            {
                Assert.EndsWith($" - {key}", Title(h));
                Assert.Equal(link, LinkText(Viewer(h))); // at the link it was left by
            })
            .Key(Keys.kbEsc).Alt('X').Run();
    }

    [Theory]
    [InlineData("Live preview (F9)")]
    [InlineData("Alpha and translucent colors")]
    public void A_click_follows_a_link(string entry)
    {
        using var work = new Workspace();
        using var h = Opened(work);
        h.Command(Cmd.HelpIndex).Type(entry)
            .Do(() => Assert.Equal(entry, LinkText(Viewer(h))))
            .Click(() =>
            {
                THelpViewer viewer = Viewer(h);
                TPoint at = default;
                viewer.topic.GetCrossRef(viewer.selected - 1, ref at, out _, out _);
                return viewer.MakeGlobal(new TPoint(at.x - viewer.delta.x + 1, at.y - 1 - viewer.delta.y));
            })
            .Do(() => Assert.NotEqual("Index", Title(h)))
            .Key(Keys.kbEsc).Alt('X').Run();
    }

    [Fact]
    public void Alt_C_and_the_status_line_go_to_Contents()
    {
        using var work = new Workspace();
        using var h = Opened(work);
        h.Key(Keys.kbF1).Key(Keys.kbAltC)
            .Do(() => Assert.Contains("Contents", Title(h)))
            .Key(Keys.kbBack)
            .Click(() => new TPoint(LastLine(h).IndexOf("Alt+C Contents", StringComparison.Ordinal) + 1, h.App.size.y - 1))
            .Do(() => Assert.Contains("Contents", Title(h)))
            .Key(Keys.kbEsc).Alt('X').Run();
    }

    // ── Index ────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("metrics.sha", "metrics.shadowOffset", " - metrics.shadowOffset")]
    [InlineData("UI FONT, SEMI", "UI font, semibold (typography.uiFontSemibold)", " - typography.uiFontSemibold")]
    [InlineData("magenta", "Magenta (cellPalette.magenta)", " - cellPalette.magenta")]
    [InlineData("undo", "Undo (Ctrl+Z)", "Undo and redo")]
    public void Typing_in_the_index_jumps_and_Enter_opens(string typed, string entry, string title)
    {
        using var work = new Workspace();
        using var h = Opened(work);
        h.Alt('H').Type("i").Type(typed)
            .Do(() =>
            {
                THelpViewer viewer = Viewer(h);
                Assert.Equal(entry, LinkText(viewer));
                TPoint at = default;
                viewer.topic.GetCrossRef(viewer.selected - 1, ref at, out _, out _);
                Assert.InRange(at.y, viewer.delta.y + 1, viewer.delta.y + viewer.size.y); // in sight
            })
            .Key(Keys.kbEnter)
            .Do(() => Assert.Contains(title, Title(h)))
            .Key(Keys.kbBack)
            .Do(() => Assert.Equal(entry, LinkText(Viewer(h))))
            .Key(Keys.kbEsc).Alt('X').Run();
    }

    [Fact]
    public void The_arrows_and_pages_walk_the_whole_index()
    {
        using var work = new Workspace();
        using var h = Opened(work);
        int last = 0;
        h.Command(Cmd.HelpIndex).Key(Keys.kbDown, 30)
            .Do(() =>
            {
                last = Viewer(h).selected;
                Assert.InRange(last, 25, 31); // a letter's heading can take a press
            })
            .Key(Keys.kbUp)
            .Do(() => Assert.Equal(last - 1, Viewer(h).selected))
            .Key(Keys.kbPgDn, 30)
            .Do(() => Assert.Equal(Viewer(h).topic.GetNumCrossRefs(), Viewer(h).selected))
            .Key(Keys.kbPgUp, 30)
            .Do(() => Assert.Equal(1, Viewer(h).selected))
            .Key(Keys.kbEsc).Alt('X').Run();
    }

    // ── Search ───────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("magenta cell", " - cellPalette.magenta")]
    [InlineData("lift shadow under a flat button", " - colors.buttonShadow")]
    public void Search_is_full_text_and_opens_the_chosen_topic(string words, string title)
    {
        using var work = new Workspace();
        using var h = Opened(work);
        h.Alt('H').Type("s")
            .Do(() => Assert.Equal("Search Help", h.ModalTitle()))
            .Type(words).Key(Keys.kbEnter)
            .Do(() => Assert.Equal("Help Topics Found", h.ModalTitle()))
            .Key(Keys.kbEnter)
            .Do(() => Assert.Contains(title, Title(h)))
            .Key(Keys.kbBack)
            .Do(() => Assert.Contains("Contents", Title(h)))
            .Key(Keys.kbEsc)
            .Do(() => Assert.Same(h.Editor, h.Window()))
            .Alt('X').Run();
    }

    [Fact]
    public void The_result_the_user_selects_is_the_one_that_opens()
    {
        using var work = new Workspace();
        using var h = Opened(work);
        string chosen = "";
        h.Key(Keys.kbF1).Key(Keys.kbAltS).Type("shadow").Key(Keys.kbEnter).Key(Keys.kbDown, 2)
            .Do(() =>
            {
                TListBox list = DesignerHarness.Find<TListBox>(h.Modal()!).Single();
                string row = list.GetText(list.focused, 200);
                chosen = row[..row.IndexOf("  [", StringComparison.Ordinal)];
            })
            .Key(Keys.kbEnter)
            .Do(() => Assert.Equal(chosen, Title(h)))
            .Key(Keys.kbEsc).Alt('X').Run();
    }

    [Fact]
    public void Search_without_a_match_says_so_and_Cancel_changes_nothing()
    {
        using var work = new Workspace();
        using var h = Opened(work);
        h.Key(Keys.kbF1).Key(Keys.kbAltS).Type("zeppelin").Key(Keys.kbEnter)
            .Do(() => Assert.Contains("No help topics contain", ModalText(h)))
            .Key(Keys.kbEsc)
            .Do(() => Assert.EndsWith(" - id", Title(h)))
            .Key(Keys.kbAltS).Key(Keys.kbEsc)
            .Do(() => Assert.EndsWith(" - id", Title(h)))
            .Key(Keys.kbEsc).Alt('X').Run();
    }

    // ── Keys, status line, preview ───────────────────────────────────────────

    [Fact]
    public void Help_has_a_status_line_of_its_own_and_the_nine_return()
    {
        using var work = new Workspace();
        using var h = Opened(work);
        string before = "";
        h.Do(() => before = LastLine(h))
            .Key(Keys.kbF1).Do(() => { })
            .Do(() =>
            {
                string line = LastLine(h);
                foreach (string hint in new[] { "Esc Close", "Backspace Back", "Alt+C Contents", "Alt+I Index", "Alt+S Search" })
                    Assert.Contains(hint, line);
                Assert.DoesNotContain("F2 Save", line);
            })
            .Key(Keys.kbEsc).Do(() => { })
            .Do(() =>
            {
                Assert.Equal(before, LastLine(h));
                int at = -1;
                foreach (string label in new[]
                         {
                             "F2 Save", "F3 Open", "F4 Reset", "F6 Switch", "F9 Preview", "Ctrl+N New", "Ctrl+Z Undo", "Ctrl+Y Redo", "Alt+X Exit",
                         })
                {
                    int next = before.IndexOf(label, StringComparison.Ordinal);
                    Assert.True(next > at, label);
                    at = next;
                }
            })
            .Alt('X').Run();
    }

    [Fact]
    public void The_Designers_keys_wait_while_help_is_open()
    {
        using var work = new Workspace();
        var service = new RecordingService(Path.Combine(work.Root, "staging"));
        using var h = Opened(work, service: service);
        string saved = "", state = "";
        Select(h, Accent).Key(Keys.kbEnter).Type("#123456").Key(Keys.kbEnter).Key(Keys.kbF9)
            .Do(() =>
            {
                saved = File.ReadAllText(h.Editor.Session.Document.FilePath!);
                state = State(h);
            })
            .Key(Keys.kbF1)
            .Key(Keys.kbF2).Key(Keys.kbF4).Key(Keys.kbCtrlZ).Key(Keys.kbF6).Key(Keys.kbF9).Key(Keys.kbShiftF9).Key(Keys.kbF8)
            .Do(() => Assert.EndsWith(" - colors.accent", Title(h)))
            .Key(Keys.kbEsc)
            .Do(() =>
            {
                Assert.Equal(state, State(h));
                Assert.Equal(saved, File.ReadAllText(h.Editor.Session.Document.FilePath!));
                Assert.Empty(service.Calls);
            })
            .Key(Keys.kbF6)
            .Do(() => Assert.Same(h.App.Live.Window, h.Window()))
            .Alt('X').Type("d").Run();
    }

    [Theory]
    [InlineData("help")]
    [InlineData("search")]
    [InlineData("over a dialog")]
    public void Exit_from_inside_help_ends_the_application(string where)
    {
        using var work = new Workspace();
        using var h = Opened(work);
        if (where == "over a dialog") h.Key(Keys.kbF7);
        h.Key(Keys.kbF1);
        if (where == "search") h.Key(Keys.kbAltS);
        h.Alt('X').Run();
    }

    [Fact]
    public void Exit_from_inside_help_still_asks_about_unsaved_changes()
    {
        using var work = new Workspace();
        using var h = Opened(work);
        Select(h, Accent).Key(Keys.kbEnter).Type("#123456").Key(Keys.kbEnter).Key(Keys.kbF1).Alt('X')
            .Do(() => Assert.IsType<UnsavedDialog>(h.Modal()))
            .Type("d").Run();
    }

    [Fact]
    public void The_close_gadget_closes_help()
    {
        using var work = new Workspace();
        using var h = Opened(work);
        h.Key(Keys.kbF1)
            .Click(() => h.Modal()!.MakeGlobal(new TPoint(3, 0)))
            .Do(() =>
            {
                Assert.Null(h.Modal());
                Assert.Same(h.Editor.Properties, h.Editor.current);
            })
            .Alt('X').Run();
    }

    // ── The page ─────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("modern-light", true)]
    [InlineData("modern-dark", true)]
    [InlineData("classic", false)]
    public void Only_the_modern_looks_have_the_light_yellow_page(string look, bool yellow)
    {
        using var work = new Workspace();
        var service = new RecordingService(Path.Combine(work.Root, "staging"));
        using var h = Opened(work, service: service);
        h.Do(() => service.Apply(look)).Key(Keys.kbF1).Do(() => { })
            .Do(() =>
            {
                THelpViewer viewer = Viewer(h);
                Assert.Same(yellow ? THelpColors.LightYellow : null, viewer.Colors);
                TPoint at = viewer.MakeGlobal(new TPoint(0, 0));
                TScreenChar cell = TScreen.ScreenBuffer!.GetChar((uint)at.x, (uint)at.y);
                Assert.Equal(yellow ? THelpColors.LightYellow.Background : (TColorRGB?)null, cell.BackgroundRgb);
            })
            .Key(Keys.kbEsc).Alt('X').Run();
    }

    [Fact]
    public void A_previewed_theme_keeps_its_own_help_colors()
    {
        using var work = new Workspace();
        using var h = Opened(work);
        h.Key(Keys.kbShiftF9).Key(Keys.kbF1)
            .Do(() => Assert.Null(Viewer(h).Colors))
            .Key(Keys.kbEsc).Alt('X').Run();
    }

    [Fact]
    public void The_page_colors_read_at_4_5_to_1()
    {
        THelpColors page = THelpColors.LightYellow;
        Assert.True(Ratio(page.Text, page.Background) >= 4.5);
        Assert.True(Ratio(page.Link, page.Background) >= 4.5);
        Assert.True(Ratio(page.SelectedText, page.SelectedBackground) >= 4.5);

        static double Ratio(TColorRGB a, TColorRGB b)
        {
            double x = Luminance(a), y = Luminance(b);
            return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
        }

        static double Luminance(TColorRGB c) => 0.2126 * Linear(c.R) + 0.7152 * Linear(c.G) + 0.0722 * Linear(c.B);

        static double Linear(byte channel)
        {
            double value = channel / 255.0;
            return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }
    }

    [Theory]
    [InlineData(80, 25)]
    [InlineData(120, 37)]
    [InlineData(200, 60)]
    public void The_window_fits_the_screen(ushort columns, ushort rows)
    {
        using var work = new Workspace();
        using var h = Opened(work, columns: columns, rows: rows);
        h.Key(Keys.kbF1)
            .Do(() =>
            {
                TRect window = h.Modal()!.GetBounds();
                Assert.True(window.a.x >= 0 && window.a.y >= 0 && window.b.x <= h.App.DeskTop!.size.x && window.b.y <= h.App.DeskTop.size.y);
            })
            .Key(Keys.kbEsc).Alt('X').Run();
    }

    [Fact]
    public void A_missing_manual_is_a_message_and_changes_nothing()
    {
        using var work = new Workspace();
        using var h = Opened(work);
        h.Do(() => h.App.Manual.ManualPath = Path.Combine(work.Root, "none", "theme-designer.hlp"))
            .Key(Keys.kbF1)
            .Do(() => Assert.Contains("Help cannot be opened", ModalText(h)))
            .Key(Keys.kbEsc)
            .Do(() => Assert.False(h.Editor.Session.IsDirty))
            .Alt('X').Run();
    }

    [Fact]
    public void A_damaged_manual_is_a_message()
    {
        using var work = new Workspace();
        string file = Path.Combine(work.Root, "damaged.hlp");
        File.WriteAllText(file, "this is not a help file");
        using var h = Opened(work);
        h.Do(() => h.App.Manual.ManualPath = file)
            .Key(Keys.kbF1)
            .Do(() => Assert.Contains("Help cannot be opened", ModalText(h)))
            .Key(Keys.kbEsc).Alt('X').Run();
    }
}
