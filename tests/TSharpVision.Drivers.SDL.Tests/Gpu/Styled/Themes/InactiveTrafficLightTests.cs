using TSharpVision.Constants;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Semantics;
using static TSharpVision.Drivers.SDL.Gpu.Styled.StyledSceneProjection;
using Rig = TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes.MinimizeChromeTests.Rig;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-4 Checkpoint C device-free checks: an inactive window's title bar carries render-only <c>Inert*</c> marks for
/// the gadgets it has (no gadget part), macOS Light / Dark draw neutral lights in the active lights' slots, every other
/// theme draws nothing new, and the lights never act: a click activates the window under the existing Turbo Vision rule
/// and only a second click (on the then real light) operates it. No hover marks, no Move cursor, no routing.
/// </summary>
[Collection("SDL initialization")]
public sealed class InactiveTrafficLightTests
{
    private static uint Fill(in StyledShapeInstance i) => (uint)i.FillR << 24 | (uint)i.FillG << 16 | (uint)i.FillB << 8 | i.FillA;

    private static SemanticPart Title(SemanticSnapshot s, int frame)
    {
        foreach (SemanticPart p in s.PartsOf(s.Nodes[frame])) if (p.Role == SemanticRole.TitleBar) return p;
        throw new Xunit.Sdk.XunitException("no title bar");
    }

    // The inert light's slot: the shared geometry with a transient part of the light's role (as the projection does).
    private static (PxRect Box, PxRect Hit) Slot(Rig rig, SemanticSnapshot s, SemanticRole role)
    {
        int f = rig.Frame(s);
        var part = new SemanticPart { Role = role, Bounds = Title(s, f).Bounds };
        Assert.True(new StyledChromeGeometry(rig.Theme!, rig.Cw, rig.Ch, rig.D).GadgetBox(s, f, part, out PxRect box, out PxRect hit));
        return (box, hit);
    }

    [Fact]
    public void An_inactive_title_bar_marks_the_gadgets_the_window_has_and_has_no_gadget_parts()
    {
        using var rig = new Rig(PackagedThemes.MacOSLight, 1f);
        SemanticSnapshot s = rig.Republish();
        Assert.Equal(SemanticState.None, Title(s, rig.Frame(s)).State & (SemanticState.InertClose | SemanticState.InertMinimize | SemanticState.InertZoom));

        rig.Other.Select();
        s = rig.Republish();
        int f = rig.Frame(s);
        Assert.Equal(SemanticState.InertClose | SemanticState.InertMinimize | SemanticState.InertZoom,
            Title(s, f).State & (SemanticState.InertClose | SemanticState.InertMinimize | SemanticState.InertZoom));
        Assert.DoesNotContain(s.PartsOf(s.Nodes[f]).ToArray(), p => StyledChromeGeometry.IsGadget(p.Role));
        Assert.Equal(SemanticState.None, Title(s, f).State & SemanticState.Movable);

        // Only the gadgets the window really has: no wfZoom, no wfMinimize -> close only.
        rig.Win.flags = Views.wfMove | Views.wfClose;
        rig.Win.frame!.DrawView();
        s = rig.Republish();
        Assert.Equal(SemanticState.InertClose,
            Title(s, rig.Frame(s)).State & (SemanticState.InertClose | SemanticState.InertMinimize | SemanticState.InertZoom));
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(2f)]
    public void macOS_draws_one_neutral_light_per_supported_gadget_in_the_active_slots_and_other_themes_draw_none(float density)
    {
        foreach (StyledTheme theme in MinimizeChromeTests.AllThemes())
        {
            using var rig = new Rig(theme, density);
            rig.Other.Select();
            rig.Win.flags = (byte)(rig.Win.flags & ~Views.wfZoom);   // close + minimize only: the zoom slot stays empty
            rig.Win.frame!.DrawView();
            SemanticSnapshot s = rig.Republish();
            StyledShapeInstance[] lights = StyledThemeRenderingTests.Project(s, theme, density: density).Batch.Overlay.ToArray()
                .Where(i => Fill(i) == theme.TrafficInactive).ToArray();
            bool mac = theme.Decoration.WindowButtons == StyledWindowButtonStyle.Traffic
                && theme.Decoration.WindowButtonPlacement == StyledWindowButtonPlacement.Left;
            if (!mac)
            {
                Assert.Empty(lights);
                continue;
            }
            // Win (inactive) has close + minimize; Other is active (real lights, coloured). Exactly two neutral lights.
            Assert.Equal(2, lights.Length);
            (PxRect close, _) = Slot(rig, s, SemanticRole.CloseButton);
            (PxRect min, _) = Slot(rig, s, SemanticRole.MinimizeButton);
            Assert.Contains(lights, i => Math.Abs(i.X0 - close.X0) < 0.01f && Math.Abs(i.Y0 - close.Y0) < 0.01f);
            Assert.Contains(lights, i => Math.Abs(i.X0 - min.X0) < 0.01f && Math.Abs(i.Y0 - min.Y0) < 0.01f);
            // No coloured light and no mark for the inactive window, even with the pointer on its slot.
            (float cx, float cy) = ((close.X0 + close.X1) / 2, (close.Y0 + close.Y1) / 2);
            StyledShapeInstance[] hovered = StyledThemeRenderingTests.Project(s, theme, hoverX: (int)(cx / rig.Cw), hoverY: (int)(cy / rig.Ch),
                density: density).Batch.Overlay.ToArray();
            StyledShapeInstance[] idle = StyledThemeRenderingTests.Project(s, theme, density: density).Batch.Overlay.ToArray();
            Assert.Equal(idle.Count(i => Fill(i) == theme.TrafficIcon), hovered.Count(i => Fill(i) == theme.TrafficIcon));
            Assert.Equal(idle.Length, hovered.Length);   // the pointer on an inactive light changes nothing
            // Only Other's real lights are coloured (a plain window: close and zoom).
            Assert.Equal(2, hovered.Count(i => Fill(i) == theme.TrafficClose || Fill(i) == theme.TrafficMinimize || Fill(i) == theme.TrafficZoom));
        }
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(2f)]
    public void A_click_on_an_inactive_light_only_activates_the_window_and_a_second_click_operates_it(float density)
    {
        foreach (StyledTheme theme in new[] { PackagedThemes.MacOSLight, PackagedThemes.MacOSDark })
        {
            using var rig = new Rig(theme, density);
            rig.Other.Select();
            SemanticSnapshot s = rig.Republish();
            foreach (SemanticRole role in new[] { SemanticRole.CloseButton, SemanticRole.MinimizeButton, SemanticRole.ZoomButton })
            {
                (PxRect box, _) = Slot(rig, s, role);
                (float x, float y) = ((box.X0 + box.X1) / 2, (box.Y0 + box.Y1) / 2);
                TPoint natural = SdlMouseTranslator.PixelToCell((int)x, (int)y, rig.Cw, rig.Ch);
                // Delivered to a plain title cell of the window, outside every TFrame gadget zone (never to a zone).
                TPoint routed = rig.Driver.StyledHitMapForTesting.Route((int)x, (int)y, natural);
                TPoint o = rig.Win.Origin();
                Assert.Equal(o.y, routed.y);
                Assert.True(routed.x - o.x >= 5 && routed.x - o.x < rig.Win.size.x - 8, $"{theme.Id} {role}: routed to {routed.x - o.x}");
                Assert.Equal(StyledPointerCursor.Default, rig.Driver.StyledHitMapForTesting.CursorAt((int)x, (int)y, natural));
            }

            (PxRect closeBox, _) = Slot(rig, s, SemanticRole.CloseButton);
            (float px, float py) = ((closeBox.X0 + closeBox.X1) / 2, (closeBox.Y0 + closeBox.Y1) / 2);
            rig.Click(px, py);
            Assert.Same(rig.Win, rig.Scene.App.DeskTop!.current);                       // activated by the first click
            Assert.Equal((0, 0, 0), (rig.Win.Closes, rig.Win.Zooms, rig.Win.Minimizes)); // ... and nothing else
            Assert.False(rig.Win.IsMinimized);

            // The second click is on the real (now active) light in the same place.
            s = rig.Republish();
            (PxRect real, _) = rig.Boxes(s, SemanticRole.CloseButton);
            Assert.Equal(closeBox, real);
            rig.Click(48.5f * rig.Cw, 28.5f * rig.Ch);   // break any double-click pairing via a desktop click
            rig.Win.Select();
            s = rig.Republish();
            rig.Click(px, py);
            Assert.Equal((1, 0, 0), (rig.Win.Closes, rig.Win.Zooms, rig.Win.Minimizes));
        }
    }
}
