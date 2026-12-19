using TSharpVision.Constants;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.ThemeDesigner;
using TSharpVision.ThemeDesigner.HelpSystem;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>TV20e-8d-2 on the real GPU (opt-in): the help window in five looks, its page colors and its isolation.</summary>
[Collection("SDL initialization")]
public sealed class ThemeHelpE8d2NativeTests
{
    [NativeGpuTheory]
    [InlineData("modern-light", 120, 37)]
    [InlineData("modern-dark", 120, 37)]
    [InlineData("fixture-computer", 120, 37)]
    [AtariInlineData("atari-8", 120, 37)]
    [InlineData("fixture-lined", 120, 37)]
    [AtariInlineData("atari-st-gem", 120, 37)]
    [InlineData("classic", 120, 37)]
    [InlineData("modern-light", 160, 50)]
    public void Help_is_drawn_in_its_look(string look, ushort columns, ushort rows)
    {
        using var rig = new DesignerCaptureRig("e8d2", look, columns, rows);
        var h = rig.H;
        bool yellow = look is "modern-light" or "modern-dark";
        E8b1Script.Select(h, "metrics.shadowOffset").Key(Keys.kbF1);
        rig.Take("property", Page);
        h.Key(Keys.kbTab);
        rig.Take("property-second-link", Page);
        h.Key(Keys.kbEsc).Command(Cmd.HelpContents);
        rig.Take("contents", Page);
        h.Key(Keys.kbEsc).Command(Cmd.HelpIndex).Type("metrics.sha");
        rig.Take("index", Page);
        h.Key(Keys.kbAltS).Type("shadow").Key(Keys.kbEnter);
        rig.Take("search");
        h.Key(Keys.kbEsc).Key(Keys.kbEsc);
        E8b1Script.Select(h, "colors.accent").Key(Keys.kbEnter).Key(Keys.kbF1);
        rig.Take("over-picker", Page);
        h.Key(Keys.kbEsc).Key(Keys.kbEsc).Key(Keys.kbF9);
        object? theme = null;
        h.Do(() => theme = h.App.Live.Window!.View.Theme);
        h.Key(Keys.kbF1);
        rig.Take("over-live", Page);
        h.Do(() => Assert.Same(theme, h.App.Live.Window!.View.Theme));
        h.Key(Keys.kbEsc);
        rig.Take("closed");
        h.Alt('X').Run();

        void Page(GpuFrameCapture frame)
        {
            THelpViewer viewer = Assert.IsType<DesignerHelpWindow>(h.Modal()).Viewer!;
            // The last column of a row in the page, where no topic has text and the well's border is not.
            TPoint at = viewer.MakeGlobal(new TPoint(viewer.size.x - 1, viewer.size.y / 2));
            int width = frame.Width / columns, height = frame.Height / rows;
            int offset = ((at.y * height + height / 2) * frame.Width + at.x * width + width / 4) * 4;
            var pixel = new TColorRGB(frame.Rgba[offset], frame.Rgba[offset + 1], frame.Rgba[offset + 2]);
            if (yellow) Assert.Equal(THelpColors.LightYellow.Background, pixel);
            else Assert.NotEqual(THelpColors.LightYellow.Background, pixel);
        }
    }
}
