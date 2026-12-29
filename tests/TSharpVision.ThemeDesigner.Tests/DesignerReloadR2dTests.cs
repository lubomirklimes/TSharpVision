using TSharpVision.Constants;
using TSharpVision.ThemeDesigner.Dialogs;
using TSharpVision.ThemeDesigner.Preview;
using TSharpVision.ThemeDesigner.Views;
using static TSharpVision.ThemeDesigner.Tests.ColourScript;

namespace TSharpVision.ThemeDesigner.Tests;

/// <summary>TV20-R2d: File > Reload from disk, in the real event loops. No test calls a command handler.</summary>
public sealed class DesignerReloadR2dTests
{
    private const string Panel = "colors.panel";

    private static DesignerHarness Opened(Workspace work, string file, ushort columns = 120, ushort rows = 37) =>
        new(work.Root, () => new RecordingService(Path.Combine(work.Root, "staging")), file, columns, rows);

    private static DesignerHarness Reload(DesignerHarness h) => h.Alt('F').Type("r");

    private static string Own(string accent) => $$""" "colors": { "accent": "{{accent}}" } """;

    [Fact]
    public void The_menu_reads_the_file_again_as_the_new_saved_state_with_nothing_to_undo()
    {
        using var work = new Workspace();
        string file = work.Theme("brand", Own("#111111"));
        using var h = Opened(work, file);
        EditorWindow? before = null;
        Pick(h, Accent).Type("#222222").Key(Keys.kbEnter).Key(Keys.kbF2).ClickButton("OK")
            .Do(() =>
            {
                before = h.Editor;
                Assert.True(h.Editor.Session.CanUndo); // the step before the save
                work.Theme("brand", Own("#333333"), name: "Renamed outside");
            });
        Reload(h)
            .Do(() =>
            {
                Assert.Null(h.Modal()); // nothing was unsaved, so nothing is asked
                Assert.NotSame(before, h.Editor);
                Assert.Equal("#333333", Colour(h));
                Assert.Equal("Renamed outside", h.Editor.Session.Document.Name);
                Assert.False(h.Editor.Session.IsDirty);
                Assert.False(h.Editor.Session.CanUndo);
                Assert.False(h.Editor.Session.CanRedo);
                Assert.False(TView.CommandEnabled(Cmd.Undo));
                Assert.StartsWith("Reloaded", h.Editor.StatusText);
            });
        // The new baseline: undo returns to what was read, and the first overwrite asks again.
        Pick(h, Accent).Type("#444444").Key(Keys.kbEnter).Key(Keys.kbCtrlZ)
            .Do(() =>
            {
                Assert.Equal("#333333", Colour(h));
                Assert.False(h.Editor.Session.IsDirty);
            })
            .Key(Keys.kbCtrlY).Key(Keys.kbF2)
            .Do(() => Assert.Contains("Overwrite this file?", h.Screen()))
            .ClickButton("OK")
            .Do(() => Assert.False(h.Editor.Session.IsDirty))
            .Alt('X').Run();
        Assert.Contains("#444444", File.ReadAllText(file));
    }

    [Fact]
    public void The_group_the_search_the_row_and_the_window_stay()
    {
        using var work = new Workspace();
        string file = work.Theme("brand");
        using var h = Opened(work, file);
        TRect bounds = default;
        h.Do(() => bounds = h.Editor.GetBounds())
            .Key(Keys.kbCtrlF).Type("button").Key(Keys.kbEnter).Key(Keys.kbCtrlPgUp).Key(Keys.kbDown, 4);
        string? key = null;
        h.Do(() => key = h.Editor.Current!.Key);
        Reload(h)
            .Do(() =>
            {
                Assert.Equal("button", h.Editor.Find.Data);
                Assert.All(h.Editor.Rows, row => Assert.True(row.Matches("button")));
                Assert.Equal(key, h.Editor.Current!.Key);
                Assert.Same(h.Editor.Properties, h.Editor.current);
                Assert.Equal(bounds, h.Editor.GetBounds());
            })
            .Alt('G').Key(Keys.kbCtrlPgUp).Key(Keys.kbDown, 3).Key(Keys.kbEnter).Key(Keys.kbDown)
            .Do(() => key = h.Editor.Current!.Key);
        int rows = 0;
        h.Do(() => rows = h.Editor.Rows.Count);
        Reload(h)
            .Do(() =>
            {
                Assert.Equal(rows, h.Editor.Rows.Count);
                Assert.Equal(key, h.Editor.Current!.Key);
            })
            .Alt('X').Run();
    }

    [Theory]
    [InlineData(Keys.kbEsc)]
    [InlineData((ushort)'c')]
    public void Cancel_keeps_the_edits_and_the_history(ushort answer)
    {
        using var work = new Workspace();
        string file = work.Theme("brand", Own("#111111"));
        using var h = Opened(work, file);
        EditorWindow? before = null;
        Pick(h, Accent).Type("#222222").Key(Keys.kbEnter)
            .Do(() =>
            {
                before = h.Editor;
                work.Theme("brand", Own("#333333"));
            });
        Reload(h).Do(() => Assert.IsType<UnsavedDialog>(h.Modal()));
        if (answer == Keys.kbEsc) h.Key(answer);
        else h.ClickButton("Cancel");
        h.Do(() =>
            {
                Assert.Same(before, h.Editor);
                Assert.Equal("#222222", Colour(h));
                Assert.True(h.Editor.Session.IsDirty);
            })
            .Key(Keys.kbCtrlZ).Do(() => Assert.Equal("#111111", Colour(h)))
            .Alt('X').Run();
        Assert.Contains("#333333", File.ReadAllText(file));
    }

    [Fact]
    public void Discard_drops_the_edits_and_an_invalid_entry()
    {
        using var work = new Workspace();
        string file = work.Theme("brand", Own("#111111"));
        using var h = Opened(work, file);
        Select(h, Accent).Alt('V').Type("#12G")
            .Do(() => Assert.True(h.Editor.Session.HasErrors))
            .Do(() => work.Theme("brand", Own("#333333")));
        Reload(h).ClickButton("Discard")
            .Do(() =>
            {
                Assert.Equal("#333333", Colour(h));
                Assert.False(h.Editor.Session.HasErrors);
                Assert.False(h.Editor.Session.IsDirty);
            })
            .Alt('X').Run();
    }

    [Fact]
    public void Save_writes_first_and_then_reads_what_was_written()
    {
        using var work = new Workspace();
        string file = work.Theme("brand", Own("#111111"));
        using var h = Opened(work, file);
        Pick(h, Accent).Type("#222222").Key(Keys.kbEnter);
        Reload(h).ClickButton("Save").ClickButton("OK") // the overwrite question
            .Do(() =>
            {
                Assert.Equal("#222222", Colour(h));
                Assert.False(h.Editor.Session.IsDirty);
                Assert.False(h.Editor.Session.CanUndo);
            })
            .Alt('X').Run();
        Assert.Contains("#222222", File.ReadAllText(file));
    }

    [Fact]
    public void Save_never_overwrites_what_another_program_wrote()
    {
        using var work = new Workspace();
        string file = work.Theme("brand", Own("#111111"));
        using var h = Opened(work, file);
        EditorWindow? before = null;
        Pick(h, Accent).Type("#222222").Key(Keys.kbEnter)
            .Do(() =>
            {
                before = h.Editor;
                work.Theme("brand", Own("#333333"));
            });
        Reload(h).ClickButton("Save").ClickButton("OK")
            .Do(() =>
            {
                Assert.Equal("Error", h.ModalTitle());
                Assert.Contains("changed on disk", h.Screen());
                Assert.Contains("reload it or", ModalText(h).ReplaceLineEndings(" ")); // the way out is named
            })
            .Key(Keys.kbEsc)
            .Do(() =>
            {
                Assert.Same(before, h.Editor);
                Assert.Equal("#222222", Colour(h));
                Assert.True(h.Editor.Session.IsDirty);
            })
            .Alt('X').Type("d").Run();
        Assert.Contains("#333333", File.ReadAllText(file));
    }

    [Theory]
    [InlineData("{ not json", "theme.json")]
    [InlineData("""{ "schemaVersion": 1, "id": "brand", "name": "B", "baseTheme": "modern-light", "colors": { "accent": "blue" } }""", "colors.accent")]
    [InlineData("""{ "schemaVersion": 1, "id": "brand", "name": "B", "baseTheme": "no-such-parent" }""", "no-such-parent")]
    [InlineData(null, "theme.json")] // deleted
    public void A_file_that_cannot_be_used_leaves_the_document_its_edits_and_its_history(string? content, string reason)
    {
        using var work = new Workspace();
        string file = work.Theme("brand", Own("#111111"));
        using var h = Opened(work, file);
        EditorWindow? before = null;
        Pick(h, Accent).Type("#222222").Key(Keys.kbEnter)
            .Do(() =>
            {
                before = h.Editor;
                if (content == null) File.Delete(file);
                else File.WriteAllText(file, content);
            });
        Reload(h)
            .Do(() =>
            {
                Assert.Equal("Error", h.ModalTitle()); // before any question: there is nothing to lose the edits for
                string text = ModalText(h).ReplaceLineEndings(" ");
                Assert.Contains("Not reloaded", text);
                Assert.Contains(reason, text);
            })
            .Key(Keys.kbEsc)
            .Do(() =>
            {
                Assert.Same(before, h.Editor);
                Assert.Equal("#222222", Colour(h));
                Assert.True(h.Editor.Session.CanUndo);
            })
            .Key(Keys.kbCtrlZ).Do(() => Assert.Equal("#111111", Colour(h)))
            // Repaired outside, it can be read again.
            .Do(() => work.Theme("brand", Own("#333333")));
        Reload(h)
            .Do(() => Assert.Equal("#333333", Colour(h)))
            .Alt('X').Run();
    }

    [Fact]
    public void A_file_broken_while_the_question_is_open_costs_nothing()
    {
        using var work = new Workspace();
        string file = work.Theme("brand", Own("#111111"));
        using var h = Opened(work, file);
        Pick(h, Accent).Type("#222222").Key(Keys.kbEnter);
        Reload(h).Do(() => File.WriteAllText(file, "{")).ClickButton("Discard")
            .Do(() => Assert.Equal("Error", h.ModalTitle()))
            .Key(Keys.kbEsc)
            .Do(() =>
            {
                Assert.Equal("#222222", Colour(h));
                Assert.True(h.Editor.Session.IsDirty);
            })
            .Alt('X').Type("d").Run();
    }

    [Fact]
    public void A_theme_without_a_file_has_nothing_to_reload()
    {
        using var work = new Workspace();
        using var h = new DesignerHarness(work.Root);
        h.Key(Keys.kbEnter).Type("fresh").Key(Keys.kbTab).Type("Fresh").Key(Keys.kbEnter);
        Pick(h, Accent).Type("#222222").Key(Keys.kbEnter);
        Reload(h)
            .Do(() =>
            {
                Assert.Equal("Information", h.ModalTitle());
                Assert.Contains("no file", ModalText(h).ReplaceLineEndings(" "));
            })
            .Key(Keys.kbEsc)
            .Do(() => Assert.Equal("#222222", Colour(h)))
            .Alt('X').Type("d").Run();
    }

    [Fact]
    public void Changed_parents_are_read_again_too()
    {
        using var work = new Workspace();
        work.Theme("grand", $$""" "colors": { "panel": "#101010" } """);
        work.Theme("parent", Own("#111111"), baseTheme: "grand");
        string file = work.Theme("brand", baseTheme: "parent");
        using var h = Opened(work, file);
        h.Do(() => Assert.Equal(("#111111", "#101010"), (Colour(h), Colour(h, Panel))))
            .Do(() =>
            {
                work.Theme("parent", Own("#333333"), baseTheme: "grand");
                work.Theme("grand", $$""" "colors": { "panel": "#303030" } """);
            });
        Reload(h)
            .Do(() =>
            {
                Assert.Equal(("#333333", "#303030"), (Colour(h), Colour(h, Panel)));
                Assert.False(h.Editor.Session.Document.IsOverridden(Accent));
                Assert.False(h.Editor.Session.IsDirty);
            })
            .Alt('X').Run();
    }

    [Fact]
    public void Validation_is_the_read_files()
    {
        const string low = """ "colors": { "link": "#FFFFF0" } """;
        using var work = new Workspace();
        string file = work.Theme("brand", low);
        using var h = Opened(work, file);
        int warnings = 0;
        h.Do(() =>
            {
                warnings = h.Editor.Session.Problems.Count(p => p.Key == "colors.link" || p.Keys?.Contains("colors.link") == true);
                Assert.True(warnings > 0);
            })
            .Do(() => work.Theme("brand"));
        Reload(h)
            .Do(() => Assert.DoesNotContain(h.Editor.Session.Problems,
                p => p.Key == "colors.link" || p.Keys?.Contains("colors.link") == true))
            .Alt('X').Run();
    }

    [Theory]
    [InlineData(120, 37)] // beside
    [InlineData(80, 25)]  // over
    public void An_open_live_preview_follows(ushort columns, ushort rows)
    {
        using var work = new Workspace();
        string file = work.Theme("brand", Own("#111111"));
        using var h = Opened(work, file, columns, rows);
        LivePreviewWindow? window = null;
        object? shown = null;
        h.Key(Keys.kbF9)
            .Do(() => (window, shown) = (h.App.Live.Window, h.App.Live.Window!.View.Theme))
            .Do(() => work.Theme("brand", Own("#333333"), name: "Renamed outside"));
        if (columns < 120) h.Key(Keys.kbF6);
        Reload(h)
            .Do(() =>
            {
                Assert.Same(window, h.App.Live.Window);
                Assert.NotSame(shown, window!.View.Theme);
                Assert.Contains("Renamed outside", h.Editor.GetTitle(short.MaxValue));
                Assert.Equal("As saved", window.StateText);
                Assert.Same(h.Editor, h.Window());
                Assert.Equal(columns >= 120, h.App.Live.IsDocked);
            });
        Pick(h, Accent).Type("#555555").Key(Keys.kbEnter)
            .Do(() => Assert.True(h.Editor.Session.IsDirty))
            .Alt('X').Type("d").Run();
    }

    [Fact]
    public void Closing_the_docked_preview_after_a_reload_gives_the_editor_its_place_back()
    {
        using var work = new Workspace();
        string file = work.Theme("brand");
        using var h = Opened(work, file, 120, 37);
        TRect before = default;
        bool shadow = false;
        h.Do(() => (before, shadow) = (h.Editor.GetBounds(), (h.Editor.state & TSharpVision.Constants.Views.sfShadow) != 0))
            .Key(Keys.kbF9).Do(() => Assert.True(h.App.Live.IsDocked));
        for (int i = 0; i < 2; i++)
            Reload(h).Do(() =>
            {
                Assert.True(h.App.Live.IsDocked);
                Assert.NotEqual(before.b.x, h.Editor.GetBounds().b.x);
            });
        h.Key(Keys.kbF8).Do(() =>
        {
            Assert.Null(h.App.Live.Window);
            TRect after = h.Editor.GetBounds();
            Assert.Equal((before.a.x, before.a.y, before.b.x, before.b.y), (after.a.x, after.a.y, after.b.x, after.b.y));
            Assert.Equal(shadow, (h.Editor.state & TSharpVision.Constants.Views.sfShadow) != 0);
        }).Alt('X').Run();
    }

    [Fact]
    public void F1_on_the_question_and_on_the_error_explains_the_reload()
    {
        using var work = new Workspace();
        string file = work.Theme("brand");
        using var h = Opened(work, file);
        h.Do(() => File.WriteAllText(file, "{"));
        Reload(h).Do(() => Assert.Equal("Error", h.ModalTitle())).Key(Keys.kbF1)
            .Do(() => Assert.Contains("Reload from disk", h.Screen()))
            .Key(Keys.kbEsc).Key(Keys.kbEsc)
            .Alt('X').Run();
    }
}
