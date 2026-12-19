using TSharpVision.Constants;
using TSharpVision.Drivers.SDL.Themes;
using TSharpVision.ThemeDesigner.Preview;
using TSharpVision.ThemeDesigner.Views;
using Tv = TSharpVision.Constants.Views;

namespace TSharpVision.ThemeDesigner.Tests;

/// <summary>TV20e-8c: the live preview's keys, place and truthfulness, in the real event loops on the null driver.</summary>
public sealed class DesignerLivePreviewTests
{
    private static DesignerHarness Opened(Workspace work, RecordingService service, ushort columns = 120, ushort rows = 37,
        string extra = "") =>
        new(work.Root, () => service, work.Theme("brand", extra), columns, rows);

    [Fact]
    public void F9_needs_no_save_and_calls_no_theme_service_and_F8_closes()
    {
        using var work = new Workspace();
        var service = new RecordingService(Path.Combine(work.Root, "staging"));
        using var h = Opened(work, service);
        h.Key(Keys.kbCtrlF).Type("colors.accent").Key(Keys.kbEnter).Alt('V').Type("#123456").Key(Keys.kbEnter)
            .Key(Keys.kbF9)
            .Do(() =>
            {
                Assert.Null(h.Modal()); // no question
                Assert.NotNull(h.App.Live.Window);
                Assert.True(h.Editor.Session.IsDirty);
                Assert.Contains("SDL GPU", h.App.Live.Window.NoteText); // and it says what this driver cannot show
            })
            .Key(Keys.kbF8)
            .Do(() =>
            {
                Assert.Null(h.App.Live.Window);
                Assert.Same(h.Editor, h.Window());
                Assert.Empty(service.Calls);
            })
            .Alt('X').Type("d").Run();
    }

    [Theory]
    [InlineData(120, 37)]
    [InlineData(160, 50)]
    [InlineData(120, 23)]
    public void From_120_columns_it_is_beside_the_editor_which_keeps_the_focus(int columns, int rows)
    {
        using var work = new Workspace();
        using var h = Opened(work, new RecordingService(work.Root), (ushort)columns, (ushort)rows);
        TView? focused = null;
        h.Do(() => focused = h.Editor.current)
            .Key(Keys.kbF9)
            .Do(() =>
            {
                LivePreviewWindow window = h.App.Live.Window!;
                Assert.True(h.App.Live.IsDocked);
                Assert.InRange(h.Editor.size.x, EditorWindow.MinWidth, columns - 1);
                Assert.Equal(h.Editor.origin.x + h.Editor.size.x, window.origin.x);
                Assert.Equal(columns, window.origin.x + window.size.x);
                Assert.Equal(h.App.DeskTop!.size.y, h.Editor.size.y);
                Assert.Same(h.Editor, h.Window());
                Assert.Same(focused, h.Editor.current);
            })
            .Key(Keys.kbF8)
            .Do(() =>
            {
                Assert.Equal((0, columns), (h.Editor.origin.x, h.Editor.size.x));
                Assert.NotEqual(0, h.Editor.state & Tv.sfShadow);
                Assert.Same(focused, h.Editor.current);
            })
            .Alt('X').Run();
    }

    [Fact]
    public void On_a_narrow_screen_F6_changes_and_F9_activates()
    {
        using var work = new Workspace();
        using var h = Opened(work, new RecordingService(work.Root), 80, 25);
        h.Key(Keys.kbF9)
            .Do(() =>
            {
                Assert.False(h.App.Live.IsDocked);
                Assert.Same(h.App.Live.Window, h.Window());
                Assert.Equal(80, h.Editor.size.x);
            })
            .Key(Keys.kbF9).Do(() => Assert.Same(h.App.Live.Window, h.Window())) // activates, no toggle
            .Key(Keys.kbF6).Do(() => Assert.Same(h.Editor, h.Window()))
            .Key(Keys.kbF9).Do(() => Assert.Same(h.App.Live.Window, h.Window()))
            .Key(Keys.kbEsc).Do(() => Assert.Null(h.App.Live.Window))
            .Alt('X').Run();
    }

    [Fact]
    public void A_resize_docks_undocks_and_recomposes()
    {
        using var work = new Workspace();
        using var h = Opened(work, new RecordingService(work.Root));
        h.Key(Keys.kbF9)
            .Resize(80, 25)
            .Do(() =>
            {
                LivePreviewWindow window = h.App.Live.Window!;
                Assert.False(h.App.Live.IsDocked);
                Assert.Equal(80, h.Editor.size.x);
                Assert.True(window.origin.x + window.size.x <= 80 && window.size.y <= 23);
                Assert.Equal((window.size.x - 2, window.size.y - 4), (window.View.size.x, window.View.size.y));
            })
            .Resize(160, 50)
            .Do(() =>
            {
                LivePreviewWindow window = h.App.Live.Window!;
                Assert.True(h.App.Live.IsDocked);
                Assert.Equal(160, window.origin.x + window.size.x);
                Assert.Equal((window.size.x - 2, window.size.y - 4), (window.View.size.x, window.View.size.y));
            })
            .Key(Keys.kbF8)
            .Do(() => Assert.Equal((0, 160), (h.Editor.origin.x, h.Editor.size.x)))
            .Alt('X').Run();
    }

    [Fact]
    public void The_saved_preview_and_the_live_one_replace_each_other()
    {
        using var work = new Workspace();
        var service = new RecordingService(Path.Combine(work.Root, "staging"));
        using var h = Opened(work, service);
        h.Key(Keys.kbF9).Key(Keys.kbShiftF9)
            .Do(() =>
            {
                Assert.Null(h.App.Live.Window);
                Assert.Equal("brand", service.ActiveThemeId);
            })
            .Key(Keys.kbF9)
            .Do(() =>
            {
                Assert.Null(h.App.PreviewWindow);
                Assert.Equal("modern-light", service.ActiveThemeId); // the editor is itself again
                Assert.NotNull(h.App.Live.Window);
            })
            .Alt('X').Run();
    }

    [Fact]
    public void A_font_that_goes_missing_is_stale_with_the_reason()
    {
        using var work = new Workspace();
        string folder = Path.Combine(work.Themes, "brand");
        Directory.CreateDirectory(folder);
        string font = Path.Combine(folder, "here.ttf");
        File.WriteAllBytes(font, [0, 1, 0, 0, 0, 0, 0, 0]);
        using var h = Opened(work, new RecordingService(work.Root), extra: """ "typography": { "uiFont": "here.ttf" } """);
        h.Key(Keys.kbF9)
            .Do(() => File.Delete(font))
            .Key(Keys.kbF9) // refresh
            .Do(() =>
            {
                string state = h.App.Live.Window!.StateText;
                Assert.StartsWith("STALE", state);
                Assert.Contains("uiFont", state);
            })
            .Alt('X').Run();
    }

    [Fact]
    public void The_sample_has_no_menu_loop_and_Esc_closes_the_preview()
    {
        using var work = new Workspace();
        using var h = Opened(work, new RecordingService(work.Root), 80, 25);
        h.Key(Keys.kbF9) // over the editor: the preview's window has the focus
            .Alt('M')
            .Do(() => Assert.Null(h.Modal()))
            .Key(Keys.kbDown)
            .Do(() => Assert.NotNull(h.App.Live.Window))
            .Key(Keys.kbEsc)
            .Do(() => Assert.Null(h.App.Live.Window)) // once: no menu of the sample took it
            .Key(Keys.kbF9).Alt('M')
            .Alt('X').Run();
    }

    [Theory]
    [InlineData("F8")]
    [InlineData("resize")]
    public void A_command_after_a_key_for_the_sample_reaches_the_designer_at_once(string what)
    {
        using var work = new Workspace();
        using var h = Opened(work, new RecordingService(work.Root), 80, 25);
        h.Key(Keys.kbF9).Alt('M');
        if (what == "F8") h.Key(Keys.kbF8).Do(() => Assert.Null(h.App.Live.Window));
        else
            h.Resize(160, 50).Do(() =>
            {
                Assert.Equal(160, h.App.size.x);
                Assert.True(h.App.Live.IsDocked);
            });
        h.Alt('X').Run();
    }

    [Fact]
    public void States_a_picture_does_not_have_say_where_they_are()
    {
        StyledThemeDocument document = StyledThemeDocument.Create("x", "X", "", "modern-light", null);
        foreach (string key in new[] { "colors.accentHover", "colors.accentPressed", "colors.buttonPressed", "colors.caret", "colors.listHover" })
            Assert.Contains("Shift+F9", PreviewNotes.For(document, key, true, true));
        Assert.Contains("Enlarge", PreviewNotes.For(document, "colors.menu", false, true));
    }

    [Fact]
    public void Every_property_gets_a_note_that_fits_or_none()
    {
        StyledThemeDocument document = StyledThemeDocument.Create("x", "X", "", "modern-light", null);
        foreach (string key in StyledThemeDocument.ColorKeys.Concat(StyledThemeDocument.PropertyKeys))
            foreach (bool room in new[] { false, true })
                Assert.InRange(PreviewNotes.For(document, key, room, room).Length, 0, 39); // the docked window's line

        Assert.NotEmpty(PreviewNotes.For(document, "colors.accentHover", true, true));
        Assert.NotEmpty(PreviewNotes.For(document, "colors.trafficClose", true, true));
        Assert.Empty(PreviewNotes.For(document, "colors.accent", true, true));
        Assert.Empty(PreviewNotes.For(document, "cellPalette.cyan", true, true));
    }
}
