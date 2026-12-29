using TSharpVision.Constants;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Semantics;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled;

/// <summary>
/// TV20d-1 device-free tests: readable inactive titles (tokens and the composited title strip), one-row menu bar and
/// status line (highlights under the text, bar edges, open title), and the styled state vocabulary (disabled, pressed,
/// selected, focused, hover) with its precedence, all presentation-only.
/// </summary>
[Collection("SDL initialization")]
public sealed class ModernUiPolishTests
{
    private const int CellW = StyledClassicParityTests.CellW, CellH = StyledClassicParityTests.CellH;

    public static TheoryData<string> Themes => new() { "modern-light", "modern-dark" };

    private static StyledTheme ThemeOf(string id) => PackagedThemes.Get(id);

    // ── WCAG 2.x contrast of straight RGBA tokens (alpha ignored: every token tested here is opaque) ──────────────────

    private static double Luminance(uint rgba)
    {
        static double Channel(uint v)
        {
            double c = v / 255.0;
            return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel((rgba >> 24) & 0xFF) + 0.7152 * Channel((rgba >> 16) & 0xFF) + 0.0722 * Channel((rgba >> 8) & 0xFF);
    }

    internal static double Contrast(uint a, uint b)
    {
        double la = Luminance(a), lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    // ── Phase 2: inactive titles ─────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [MemberData(nameof(Themes))]
    public void Title_tokens_are_readable_when_inactive_and_still_distinct_from_the_active_title(string id)
    {
        StyledTheme t = ThemeOf(id);
        Assert.True(Contrast(t.TitleTextInactive, t.TitleInactive) >= 4.5, $"{id} inactive title {Contrast(t.TitleTextInactive, t.TitleInactive):F2}:1");
        Assert.True(Contrast(t.TitleText, t.TitleActive) >= 7.0, $"{id} active title {Contrast(t.TitleText, t.TitleActive):F2}:1");
        // The active title stays clearly stronger than the inactive one (and is also semibold, see below).
        Assert.True(Contrast(t.TitleText, t.TitleActive) >= 1.6 * Contrast(t.TitleTextInactive, t.TitleInactive));
        Assert.NotEqual(t.TitleText, t.TitleTextInactive);
    }

    [Theory]
    [MemberData(nameof(Themes))]
    public void Inactive_titles_are_drawn_regular_in_the_inactive_colour_over_the_composited_title_strip(string id)
    {
        StyledTheme t = ThemeOf(id);
        using var scene = new ModernDialogScene().Populate();
        SemanticSnapshot s = scene.Capture();
        var (batch, _, raster, _) = StyledModernDialogTests.Project(s, t);

        Assert.Contains(("Preferences", StyledFontWeight.Semibold), raster.Runs);   // the active dialog
        Assert.Contains(("Notes", StyledFontWeight.Regular), raster.Runs);           // inactive windows
        Assert.Contains(("Recent files", StyledFontWeight.Regular), raster.Runs);

        foreach ((TWindow window, bool active) in new[] { (scene.Notes, false), ((TWindow)scene.Dialog, true) })
        {
            TPoint g = G(window);
            var quads = batch.Text.ToArray().Where(q => q.ClipY0 == g.y * CellH && q.ClipX0 >= g.x * CellW
                && q.ClipX1 <= (g.x + window.size.x) * CellW).ToArray();
            Assert.NotEmpty(quads);
            uint expected = active ? t.TitleText : t.TitleTextInactive;
            Assert.All(quads, q => Assert.Equal(expected, q.Color));
            // Against the background really composited under the text (not just the token pair).
            foreach (StyledTextQuad q in quads)
            {
                float cx = (Math.Max(q.X0, q.ClipX0) + Math.Min(q.X1, q.ClipX1)) * 0.5f, cy = (q.Y0 + q.Y1) * 0.5f;
                uint bg = StyledModernDialogTests.UnderlayColorAt(batch, cx, cy);
                Assert.Equal(active ? t.TitleActive : t.TitleInactive, bg);
                Assert.True(Contrast(q.Color, bg) >= 4.5, $"{id}: title text {Contrast(q.Color, bg):F2}:1 over {bg:X8}");
            }
        }
    }

    // ── Phase 3: menu bar and status line ────────────────────────────────────────────────────────────────────────────

    [Theory]
    [MemberData(nameof(Themes))]
    public void Bar_tokens_keep_text_and_keys_readable_on_every_bar_state(string id)
    {
        StyledTheme t = ThemeOf(id);
        foreach (uint bg in new[] { t.MenuBar, t.StatusBar, t.BarHover, t.BarOpen })
        {
            Assert.True(Contrast(t.BarText, bg) >= 7.0, $"{id} bar text on {bg:X8}");
            Assert.True(Contrast(t.BarHotkey, bg) >= 4.5, $"{id} status key on {bg:X8}: {Contrast(t.BarHotkey, bg):F2}");
        }
        Assert.True(Contrast(t.OnAccent, t.Accent) >= 4.5, $"{id} on-accent {Contrast(t.OnAccent, t.Accent):F2}");
        Assert.True(Contrast(t.Text, t.Menu) >= 7.0);
        Assert.True(Contrast(t.TextSecondary, t.Menu) >= 4.5);
        // Hover and open are distinct steps; the bar edge is visible against the bar.
        Assert.NotEqual(t.BarHover, t.BarOpen);
        Assert.True(Contrast(t.BarOpen, t.MenuBar) > Contrast(t.BarHover, t.MenuBar));
        Assert.True(Contrast(t.BarBorder, t.MenuBar) >= 1.2);
    }

    private static bool Overlaps(StyledShapeInstance i, StyledTextQuad q)
    {
        float x0 = Math.Max(Math.Max(i.X0, i.ClipX0), Math.Max(q.X0, q.ClipX0)), x1 = Math.Min(Math.Min(i.X1, i.ClipX1), Math.Min(q.X1, q.ClipX1));
        float y0 = Math.Max(Math.Max(i.Y0, i.ClipY0), Math.Max(q.Y0, q.ClipY0)), y1 = Math.Min(Math.Min(i.Y1, i.ClipY1), Math.Min(q.Y1, q.ClipY1));
        return x1 > x0 && y1 > y0;
    }

    [Theory]
    [MemberData(nameof(Themes))]
    public void Menu_and_status_highlights_lie_under_their_text_and_the_open_title_is_marked(string id)
    {
        StyledTheme t = ThemeOf(id);
        using var scene = new ModernDialogScene().Populate();
        scene.OpenFileMenu();
        SemanticSnapshot s = scene.Capture();
        int bar = s.Nodes.ToArray().ToList().FindIndex(n => n.Role == SemanticRole.MenuBar);
        int status = s.Nodes.ToArray().ToList().FindIndex(n => n.Role == SemanticRole.StatusLine);
        Assert.True(bar >= 0 && status >= 0);
        // One cell row each: geometry unchanged.
        Assert.Equal(1, s.Nodes[bar].Bounds.Height);
        Assert.Equal(1, s.Nodes[status].Bounds.Height);
        SemanticPart file = s.PartsOf(s.Nodes[bar])[0];
        Assert.True((file.State & SemanticState.Current) != 0, "the File title is current while its box is open");

        // Hover over a status item (and, separately, another bar title).
        CellRect help = s.PartsOf(s.Nodes[status])[0].Bounds;
        CellRect edit = s.PartsOf(s.Nodes[bar])[1].Bounds;
        foreach ((int hx, int hy) in new[] { (help.X + 1, help.Y), (edit.X + 1, edit.Y) })
        {
            var (batch, _, _, _) = StyledModernDialogTests.Project(s, t, hx, hy);
            // No opaque overlay shape covers any UI text (hotkey underlines are thin and drawn in the text colour).
            foreach (StyledShapeInstance i in batch.Overlay)
            {
                if (i.ShapeKind != StyledShapeKind.RoundedRect || i.FillA != 255 || i.Y1 - i.Y0 <= 3f) continue;
                foreach (StyledTextQuad q in batch.Text)
                    Assert.False(Overlaps(i, q), $"opaque overlay {i.FillRgba:X8} at {i.X0},{i.Y0} covers text at {q.X0},{q.Y0}");
            }
            StyledShapeInstance[] under = batch.Underlay.ToArray();
            // The open title: BarOpen inside File's cells; the hovered item: BarHover inside its own cells.
            Assert.Contains(under, i => i.FillRgba == t.BarOpen && i.ClipY0 == 0 && i.X0 >= file.Bounds.X * CellW && i.X1 <= file.Bounds.Right * CellW);
            Assert.Contains(under, i => i.FillRgba == t.BarHover && i.ClipY0 == hy * CellH && i.X0 >= (hx - 1) * CellW - 1);
            // Bar edges: a hairline at the menu bar's bottom and the status line's top, inside their own rows.
            Assert.Contains(under, i => i.FillRgba == t.BarBorder && i.Y1 == CellH && i.Y0 >= CellH - 2);
            Assert.Contains(under, i => i.FillRgba == t.BarBorder && i.Y0 == help.Y * CellH && i.Y1 <= help.Y * CellH + 2);
        }
    }

    // ── Phase 4: the state vocabulary ────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void State_precedence_disabled_then_pressed_then_selected_then_hover_and_focus_ring_independent()
    {
        // Disabled suppresses everything, including the focus ring.
        Assert.Equal(new StyledVisualState(StyledFill.Disabled, false), StyledStates.Resolve(false, true, true, true, true, true));
        // Pressed wins over selection and hover; the ring stays.
        Assert.Equal(new StyledVisualState(StyledFill.Pressed, true), StyledStates.Resolve(true, true, true, true, true, true));
        // Selection wins over hover; accent only for the focused selection.
        Assert.Equal(StyledFill.SelectedFocused, StyledStates.Resolve(true, true, true, true, true, false).Fill);
        Assert.Equal(StyledFill.Selected, StyledStates.Resolve(true, false, true, false, true, false).Fill);
        // Hover, then rest.
        Assert.Equal(new StyledVisualState(StyledFill.Hover, false), StyledStates.Resolve(true, false, false, false, true, false));
        Assert.Equal(new StyledVisualState(StyledFill.Rest, true), StyledStates.Resolve(true, true, false, false, false, false));
        // Exhaustive: the ring appears exactly for enabled + focused.
        for (int bits = 0; bits < 64; bits++)
        {
            bool e = (bits & 1) != 0, f = (bits & 2) != 0, sel = (bits & 4) != 0, sf = (bits & 8) != 0, h = (bits & 16) != 0, p = (bits & 32) != 0;
            StyledVisualState v = StyledStates.Resolve(e, f, sel, sf, h, p);
            Assert.Equal(e && f, v.FocusRing);
            if (v.Fill == StyledFill.Hover) Assert.True(e && h && !p && !sel);
        }
    }

    [Theory]
    [MemberData(nameof(Themes))]
    public void State_fills_are_perceptibly_distinct_and_not_by_hue_alone(string id)
    {
        StyledTheme t = ThemeOf(id);
        // Buttons: rest, hover, pressed are three different fills, and hover/pressed also change the border.
        Assert.Equal(3, new[] { t.Button, t.ButtonHover, t.ButtonPressed }.Distinct().Count());
        Assert.True(Contrast(t.ButtonHover, t.Button) >= 1.1 && Contrast(t.ButtonPressed, t.Button) >= 1.15);
        Assert.NotEqual(t.ButtonBorder, t.ButtonBorderHover);
        Assert.True(Contrast(t.ButtonBorderHover, t.Panel) > Contrast(t.ButtonBorder, t.Panel));
        // Lists: hover is the lightest step; selection stronger; the focused selection is the accent.
        Assert.True(Contrast(t.ListHover, t.List) < Contrast(t.ListSelected, t.List));
        Assert.True(Contrast(t.ListHover, t.List) >= 1.08);
        Assert.True(Contrast(t.ListSelectedText, t.ListSelected) >= 7.0);
        Assert.NotEqual(t.FieldBorder, t.FieldBorderHover);
        // Disabled text is deliberately low but not invisible.
        Assert.InRange(Contrast(t.TextDisabled, t.Panel), 1.8, 3.5);
    }

    private static TPoint At(TView v, int x, int y) => v.MakeGlobal(new TPoint(x, y));
    private static TPoint G(TView v) => v.MakeGlobal(new TPoint(0, 0));

    [Theory]
    [MemberData(nameof(Themes))]
    public void Buttons_show_rest_hover_pressed_disabled_and_focus_as_distinct_presentations(string id)
    {
        StyledTheme t = ThemeOf(id);
        using var scene = new ModernDialogScene().Populate();
        TPoint cancel = At(scene.Cancel, 4, 0);

        uint FaceFill(StyledInstanceBatch b, TView button) => b.Underlay.ToArray()
            .Last(i => i.ShapeKind == StyledShapeKind.RoundedRect && i.Border > 0 && i.ClipX0 == G(button).x * CellW
                && i.ClipY0 == G(button).y * CellH).FillRgba;

        SemanticSnapshot s = scene.Capture();
        var rest = StyledModernDialogTests.Project(s, t);
        var hover = StyledModernDialogTests.Project(s, t, cancel.x, cancel.y);
        Assert.Equal(t.Button, FaceFill(rest.Batch, scene.Cancel));
        Assert.Equal(t.ButtonHover, FaceFill(hover.Batch, scene.Cancel));

        // Pressed (with the pointer still over it): pressed fill, no lift shadow, one device pixel lower.
        scene.Cancel.DrawState(true);
        SemanticSnapshot sp = scene.Capture();
        var pressed = StyledModernDialogTests.Project(sp, t, cancel.x, cancel.y);
        Assert.Equal(t.ButtonPressed, FaceFill(pressed.Batch, scene.Cancel));
        StyledShapeInstance faceRest = rest.Batch.Underlay.ToArray().Last(i => i.FillRgba == t.Button && i.Border > 0
            && i.ClipX0 == G(scene.Cancel).x * CellW);
        StyledShapeInstance facePressed = pressed.Batch.Underlay.ToArray().Last(i => i.FillRgba == t.ButtonPressed && i.Border > 0);
        Assert.Equal(faceRest.Y0 + 1f, facePressed.Y0);
        float cancelX0 = G(scene.Cancel).x * CellW, cancelY0 = G(scene.Cancel).y * CellH;
        bool ShadowOnCancel(StyledInstanceBatch b) => b.Underlay.ToArray().Any(i => i.ShapeKind == StyledShapeKind.Shadow
            && i.FillRgba == t.ButtonShadow && i.ClipX0 == cancelX0 && i.ClipY0 == cancelY0);
        Assert.True(ShadowOnCancel(hover.Batch));
        Assert.False(ShadowOnCancel(pressed.Batch));
        scene.Cancel.DrawState(false);

        // Disabled: hover is suppressed.
        scene.Cancel.SetState(Views.sfDisabled, true);
        scene.App.Redraw();
        SemanticSnapshot sd = scene.Capture();
        var disabled = StyledModernDialogTests.Project(sd, t, cancel.x, cancel.y);
        Assert.Equal(t.Button, FaceFill(disabled.Batch, scene.Cancel));
        Assert.DoesNotContain(disabled.Batch.Underlay.ToArray(), i => i.FillRgba == t.ButtonHover);
        scene.Cancel.SetState(Views.sfDisabled, false);

        // Focus: a keyboard ring around the focused button only (coexists with hover).
        scene.Dialog.SetCurrent(scene.Cancel, TView.selectMode.normalSelect);
        scene.App.Redraw();
        SemanticSnapshot sf = scene.Capture();
        var focused = StyledModernDialogTests.Project(sf, t, cancel.x, cancel.y);
        Assert.Contains(focused.Batch.Overlay.ToArray(), i => i.StrokeRgba == t.FocusRing && i.FillA == 0 && i.ClipX0 == cancelX0);
        // A focused TButton becomes the default button (Turbo Vision's amDefault): the accent face, in its hover step.
        Assert.Equal(t.AccentHover, FaceFill(focused.Batch, scene.Cancel));
    }

    [Theory]
    [MemberData(nameof(Themes))]
    public void List_rows_distinguish_focused_current_selected_unfocused_and_hovered(string id)
    {
        StyledTheme t = ThemeOf(id);
        using var scene = new ModernDialogScene().Populate();
        scene.Dialog.SetCurrent(scene.Fonts, TView.selectMode.normalSelect);
        scene.Fonts.FocusItem(2);
        scene.App.Redraw();
        SemanticSnapshot s = scene.Capture();
        int rowOf(int item) => G(scene.Fonts).y + item - scene.Fonts.topItem;
        TPoint hoverRow = At(scene.Fonts, 2, 4 - scene.Fonts.topItem);
        TPoint currentRow = At(scene.Fonts, 2, 2 - scene.Fonts.topItem);

        StyledShapeInstance[] PillsOn(StyledInstanceBatch b, int row) => b.Underlay.ToArray()
            .Where(i => i.ShapeKind == StyledShapeKind.RoundedRect && i.Border == 0 && i.Y0 > row * CellH && i.Y1 < (row + 1) * CellH
                && i.X0 >= G(scene.Fonts).x * CellW).ToArray();

        // Focused list: current row = accent, hovered other row = ListHover, hover on the current row changes nothing.
        var hovered = StyledModernDialogTests.Project(s, t, hoverRow.x, hoverRow.y);
        Assert.Contains(PillsOn(hovered.Batch, rowOf(2)), i => i.FillRgba == t.Accent);
        Assert.Contains(PillsOn(hovered.Batch, rowOf(4)), i => i.FillRgba == t.ListHover);
        var onCurrent = StyledModernDialogTests.Project(s, t, currentRow.x, currentRow.y);
        Assert.Contains(PillsOn(onCurrent.Batch, rowOf(2)), i => i.FillRgba == t.Accent);
        Assert.DoesNotContain(onCurrent.Batch.Underlay.ToArray(), i => i.FillRgba == t.ListHover);
        int at = currentRow.y * s.Columns + currentRow.x;
        Assert.Equal(t.OnAccent, onCurrent.Input.GlyphColors[at]);

        // Unfocused list: the current row is the neutral selection, not the accent.
        scene.Dialog.SetCurrent(scene.Name, TView.selectMode.normalSelect);
        scene.App.Redraw();
        SemanticSnapshot su = scene.Capture();
        var unfocused = StyledModernDialogTests.Project(su, t);
        Assert.Contains(PillsOn(unfocused.Batch, rowOf(2)), i => i.FillRgba == t.ListSelected);
        Assert.DoesNotContain(PillsOn(unfocused.Batch, rowOf(2)), i => i.FillRgba == t.Accent);
        Assert.Equal(t.ListSelectedText, unfocused.Input.GlyphColors[at]);
    }

    [Theory]
    [MemberData(nameof(Themes))]
    public void Input_hover_darkens_the_border_and_focus_keeps_the_accent(string id)
    {
        StyledTheme t = ThemeOf(id);
        using var scene = new ModernDialogScene().Populate();
        SemanticSnapshot s = scene.Capture();
        TPoint email = At(scene.Email, 3, 0), name = At(scene.Name, 3, 0);
        bool Border(StyledInstanceBatch b, TView field, uint stroke) => b.Underlay.ToArray().Any(i => i.StrokeRgba == stroke
            && i.ClipY0 == G(field).y * CellH && i.ClipX0 == G(field).x * CellW);
        Assert.False(SDLGpuDriver.FindStyledHoverTarget(s, email.x, email.y).IsNone);
        var hover = StyledModernDialogTests.Project(s, t, email.x, email.y);
        Assert.True(Border(hover.Batch, scene.Email, t.FieldBorderHover));
        var focusHover = StyledModernDialogTests.Project(s, t, name.x, name.y);
        Assert.True(Border(focusHover.Batch, scene.Name, t.Accent));
        Assert.False(Border(focusHover.Batch, scene.Name, t.FieldBorderHover));
    }

    [Fact]
    public void Hover_targets_include_list_rows_and_fields_and_change_once_per_target()
    {
        using var scene = new ModernDialogScene().Populate();
        SemanticSnapshot s = scene.Capture();
        TPoint r1a = At(scene.Fonts, 1, 1), r1b = At(scene.Fonts, 10, 1), r2 = At(scene.Fonts, 1, 2);
        var a = SDLGpuDriver.FindStyledHoverTarget(s, r1a.x, r1a.y);
        Assert.False(a.IsNone);
        Assert.Equal(a, SDLGpuDriver.FindStyledHoverTarget(s, r1b.x, r1b.y));     // same row: no present
        Assert.NotEqual(a, SDLGpuDriver.FindStyledHoverTarget(s, r2.x, r2.y));     // next row: one present
    }

    // ── Presentation only: keyboard-only review and a pointer press/release sequence ─────────────────────────────────

    [Theory]
    [MemberData(nameof(Themes))]
    public void Keyboard_only_every_focus_stop_shows_a_focus_indicator_inside_the_focused_view(string id)
    {
        StyledTheme t = ThemeOf(id);
        using var scene = new ModernDialogScene().Populate();
        var stops = new List<string>();
        for (int i = 0; i < 9; i++)
        {
            SemanticSnapshot s = scene.Capture();
            var (batch, _, _, _) = StyledModernDialogTests.Project(s, t);
            TView focused = scene.Dialog.current!;
            TPoint o = focused.MakeGlobal(new TPoint(0, 0));
            float x0 = (o.x - 1) * CellW, y0 = (o.y - 1) * CellH, x1 = (o.x + focused.size.x + 1) * CellW, y1 = (o.y + focused.size.y + 1) * CellH;
            bool ring = batch.Overlay.ToArray().Any(r => r.StrokeRgba == t.FocusRing && r.FillA == 0 && r.X0 >= x0 && r.X1 <= x1 && r.Y0 >= y0 && r.Y1 <= y1);
            bool accent = batch.Underlay.ToArray().Any(r => r.StrokeRgba == t.Accent && r.Border > 0 && r.ClipX0 >= x0 && r.ClipX1 <= x1 && r.ClipY0 >= y0 && r.ClipY1 <= y1);
            Assert.True(ring || accent, $"{id}: no focus indicator for {focused.GetType().Name}");
            stops.Add(focused.GetType().Name);
            var ev = new TEvent { What = Events.evKeyDown };
            ev.keyDown.keyCode = Keys.kbTab;
            scene.App.HandleEvent(ref ev);
            scene.App.Redraw();
        }
        Assert.Contains("TButton", stops);
        Assert.Contains("TListBox", stops);
        Assert.Contains("TCheckBoxes", stops);
    }

    [Fact]
    public void Pointer_motion_press_and_release_change_only_the_presentation()
    {
        using var scene = new ModernDialogScene().Populate();
        TPoint cancel = At(scene.Cancel, 4, 0);
        ScreenBuffer reference = Copy(scene.Screen);
        TView? focus = scene.Dialog.current;
        var fills = new List<uint>();
        // move in → press → release → move out; the projection reads the frame, never writes a view.
        foreach ((bool down, bool over) in new[] { (false, true), (true, true), (false, true), (false, false) })
        {
            scene.Cancel.DrawState(down);
            SemanticSnapshot s = scene.Capture();
            var (batch, _, _, _) = over
                ? StyledModernDialogTests.Project(s, StyledTheme.Light, cancel.x, cancel.y)
                : StyledModernDialogTests.Project(s, StyledTheme.Light);
            fills.Add(batch.Underlay.ToArray().Last(i => i.Border > 0
                && i.ClipX0 == G(scene.Cancel).x * CellW).FillRgba);
            Assert.Same(focus, scene.Dialog.current);
        }
        Assert.Equal(new[] { StyledTheme.Light.ButtonHover, StyledTheme.Light.ButtonPressed, StyledTheme.Light.ButtonHover, StyledTheme.Light.Button }, fills);
        AssertSame(reference, scene.Screen);   // released: the same cells as before the sequence
    }

    private static ScreenBuffer Copy(ScreenBuffer s)
    {
        var copy = new ScreenBuffer((ushort)s.Width, (ushort)s.Height);
        for (uint y = 0; y < s.Height; y++)
            for (uint x = 0; x < s.Width; x++) copy.SetChar(x, y, s.GetChar(x, y));
        return copy;
    }

    private static void AssertSame(ScreenBuffer a, ScreenBuffer b)
    {
        for (uint y = 0; y < a.Height; y++)
            for (uint x = 0; x < a.Width; x++)
                Assert.True(a.GetChar(x, y).Equals(b.GetChar(x, y)), $"cell {x},{y} differs");
    }
}
