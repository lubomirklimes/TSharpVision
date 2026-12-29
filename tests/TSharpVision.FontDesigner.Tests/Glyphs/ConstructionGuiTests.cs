using TSharpVision.Constants;
using TSharpVision.FontDesigner.Dialogs;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Tests.Glyphs;

/// <summary>The Tools menu's glyph construction: forms, preview, Apply as one step, Cancel, keyboard only.</summary>
public sealed class ConstructionGuiTests
{
    private static string Base(Workspace work) => work.File("base.tvf", SyntheticConstruction.Base().ToArray());

    [Fact]
    public void A_transform_is_previewed_applied_as_one_step_and_undone_whole()
    {
        using var work = new Workspace();
        using var h = new FontDesignerHarness(Base(work));
        TvfFont before = SyntheticConstruction.Base();
        int t = before.Unicode['T'], l = before.Unicode['L'];

        h.Command(Cmd.TransformGlyphs).Type("chars:TL").Key(Keys.kbTab).Type("flip-h translate:0,1").Key(Keys.kbEnter)
            .Do(() =>
            {
                var preview = Assert.IsType<ConstructionDialog>(h.Modal());
                Assert.Equal(new[] { t, l }.Order(), preview.Ids.Order());
                Assert.Equal(before.Glyphs, h.Editor.Session.Current.Glyphs); // nothing before Apply
            })
            .Key(Keys.kbEnter)
            .Do(() =>
            {
                TvfFont after = h.Editor.Session.Current;
                Assert.NotEqual(before.Glyphs[t], after.Glyphs[t]);
                Assert.NotEqual(before.Glyphs[l], after.Glyphs[l]);
                Assert.Equal(before.Unicode, after.Unicode);
            })
            .Key(Keys.kbCtrlZ)
            .Do(() =>
            {
                Assert.Equal(before.Glyphs, h.Editor.Session.Current.Glyphs);
                Assert.False(h.Editor.Session.IsDirty);
            })
            .Key(Keys.kbAltX).Run();
    }

    [Fact]
    public void Cancel_in_the_preview_changes_nothing()
    {
        using var work = new Workspace();
        using var h = new FontDesignerHarness(Base(work));
        h.Command(Cmd.GenerateGraphics).Key(Keys.kbEnter) // box drawing
            .Key(Keys.kbEnter)                             // the whole family, keeping what exists
            .Do(() => Assert.IsType<ConstructionDialog>(h.Modal()))
            .Key(Keys.kbEsc)
            .Do(() =>
            {
                Assert.Null(h.Modal());
                Assert.False(h.Editor.Session.IsDirty);
                Assert.False(h.Editor.Session.CanUndo);
            })
            .Key(Keys.kbAltX).Run();
    }

    [Fact]
    public void Generated_box_drawing_and_accented_letters_are_each_one_undo_step()
    {
        using var work = new Workspace();
        using var h = new FontDesignerHarness(Base(work));
        TvfFont before = SyntheticConstruction.Base();
        int afterBox = 0;

        h.Command(Cmd.GenerateGraphics).Key(Keys.kbEnter).Key(Keys.kbEnter).Key(Keys.kbEnter)
            .Do(() =>
            {
                TvfFont font = h.Editor.Session.Current;
                Assert.True(font.Unicode.ContainsKey(0x253C) && font.Unicode.ContainsKey(0x2554));
                afterBox = font.Glyphs.Count;
                Assert.All(before.Glyphs, g => Assert.Equal(g.Value, font.Glyphs[g.Key]));
            })
            .Command(Cmd.AccentLetters).Key(Keys.kbEnter)    // czech-slovak, shifting into free rows
            .Do(() => Assert.IsType<ConstructionDialog>(h.Modal()))
            .Key(Keys.kbEnter)
            .Do(() =>
            {
                TvfFont font = h.Editor.Session.Current;
                Assert.True(font.Unicode.ContainsKey('á'));
                Assert.True(font.Glyphs.Count > afterBox);
            })
            .Key(Keys.kbCtrlZ)
            .Do(() => Assert.Equal(afterBox, h.Editor.Session.Current.Glyphs.Count))
            .Key(Keys.kbCtrlZ)
            .Do(() => Assert.Equal(before.Glyphs, h.Editor.Session.Current.Glyphs))
            .Key(Keys.kbAltX).Run();
    }

    [Fact]
    public void A_refused_compose_keeps_the_form_open_and_changes_nothing()
    {
        using var work = new Workspace();
        using var h = new FontDesignerHarness(Base(work));
        h.Command(Cmd.ComposeGlyph).Type("A").Key(Keys.kbTab).Type("o").Key(Keys.kbEnter) // A is mapped: refused
            .Do(() => Assert.Contains("already mapped", h.Screen()))
            .Key(Keys.kbEnter)                                                              // the message
            .Do(() => Assert.IsType<FormDialog>(h.Modal()))
            .Key(Keys.kbEsc)
            .Do(() => Assert.False(h.Editor.Session.IsDirty))
            .Key(Keys.kbAltX).Run();
    }
}
