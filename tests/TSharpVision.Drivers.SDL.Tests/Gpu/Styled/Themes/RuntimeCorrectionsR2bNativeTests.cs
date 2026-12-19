using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using Xunit.Abstractions;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20-R2b runtime corrections on the real GPU (opt-in <see cref="NativeGpuFactAttribute"/>, the backend from
/// <c>TSHARPVISION_SDLGPU_BACKEND</c>): a theme's bundled outline UI fonts are not held open while the theme is drawn, so
/// they can be replaced, and a reload draws the new faces (R0-037a); a logo texture lives only while the drawn theme has
/// a logo (R2A-N08). Fonts are the project-authored <see cref="PixelFontFixture"/>; logos are synthetic.
/// </summary>
[Collection("SDL initialization")]
public sealed class RuntimeCorrectionsR2bNativeTests
{
    private const ushort Columns = 80, Rows = 25;
    private readonly ITestOutputHelper _output;

    public RuntimeCorrectionsR2bNativeTests(ITestOutputHelper output) => _output = output;

    private sealed class RendererTarget(SDLGpuRenderer renderer) : IStyledThemeTarget
    {
        public string? UnavailableReason => null;

        public void SetTheme(StyledTheme? theme)
        {
            if (theme != null) renderer.StyledTheme = theme;
        }
    }

    // ── R0-037a ───────────────────────────────────────────────────────────────────────────

    [NativeGpuFact]
    public void A_bundled_UI_font_can_be_replaced_while_drawn_and_a_reload_draws_the_new_face()
    {
        byte[] first = PixelFontFixture.Default.TtfBytes();
        byte[] firstBold = PixelFontFixture.Of(8, 12, 10).TtfBytes();
        byte[] second = PixelFontFixture.Of(8, 10, 8).TtfBytes();
        byte[] secondBold = PixelFontFixture.Of(6, 6, 5).TtfBytes();
        using var files = new ThemeTestFiles();
        string folder = files.Theme("brand", ThemeTestFiles.Json("brand",
            extra: """ "typography": { "uiFont": "ui.ttf", "uiFontSemibold": "ui-bold.ttf" } """));
        string regular = Path.Combine(folder, "ui.ttf"), semibold = Path.Combine(folder, "ui-bold.ttf");
        File.WriteAllBytes(regular, first);
        File.WriteAllBytes(semibold, firstBold);

        using var session = NativeThemeSession.Open();
        SDLGpuRenderer r = session.Renderer;
        using var scene = new ModernDialogScene(Columns, Rows);
        var manager = new StyledThemeManager(new RendererTarget(r), files.Root);
        Assert.True(manager.Apply("brand").Success, manager.Status);
        GpuFrameCapture before = session.Capture(scene, styled: true);
        Assert.True(before.Styled, r.StyledUnavailableReason ?? "not styled");
        Assert.Null(r.UiFontFallbackReason);
        Assert.Equal(regular, r.UiTextForTesting!.RegularPath);
        Assert.Equal(semibold, r.UiTextForTesting!.SemiboldPath);
        Assert.Equal(2, r.BundledUiFontReads);                    // read once each for this build
        Assert.Equal(before.Rgba, session.Capture(scene, styled: true).Rgba);
        Assert.Equal(2, r.BundledUiFontReads);                    // never per frame

        // While the theme is drawn, the files can be written (no handle keeps them open).
        File.WriteAllBytes(regular, second);
        File.WriteAllBytes(semibold, secondBold);
        int rebuilds = r.UiTypographyRebuilds;
        // Without a reload nothing changes.
        Assert.Equal(before.Rgba, session.Capture(scene, styled: true).Rgba);
        Assert.Equal(rebuilds, r.UiTypographyRebuilds);

        Assert.True(manager.ReloadActive().Success, manager.Status);
        GpuFrameCapture after = session.Capture(scene, styled: true);
        Assert.Equal(rebuilds + 1, r.UiTypographyRebuilds);
        Assert.Null(r.UiFontFallbackReason);
        Assert.Equal(4, r.BundledUiFontReads);
        Assert.NotEqual(before.Rgba, after.Rgba);

        // The first bytes again: the first frame, exactly (the rasteriser draws what the files hold now).
        File.WriteAllBytes(regular, first);
        File.WriteAllBytes(semibold, firstBold);
        Assert.True(manager.ReloadActive().Success, manager.Status);
        Assert.Equal(before.Rgba, session.Capture(scene, styled: true).Rgba);
        Assert.Equal(rebuilds + 2, r.UiTypographyRebuilds);

        // Back to the system UI font: the theme's files can still be written and deleted.
        Assert.True(manager.Apply("modern-light").Success);
        session.Capture(scene, styled: true);
        File.Delete(regular);
        File.Delete(semibold);
        _output.WriteLine($"backend={before.Backend} rebuilds={r.UiTypographyRebuilds} reads={r.BundledUiFontReads}");
    }

    // ── R2A-N08 ───────────────────────────────────────────────────────────────────────────

    private static StyledTheme WithLogo(uint rgba)
    {
        var pixels = new byte[32 * 32 * 4];
        for (int i = 0; i < pixels.Length; i += 4)
            (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = ((byte)(rgba >> 24), (byte)(rgba >> 16), (byte)(rgba >> 8), (byte)rgba);
        return StyledTheme.Light with { Logo = new StyledLogo { Image = new StyledThemeImage(32, 32, pixels) } };
    }

    [NativeGpuFact]
    public void A_logo_texture_lives_only_while_the_drawn_theme_has_a_logo()
    {
        StyledTheme red = WithLogo(0xC0102AFF), blue = WithLogo(0x1030C0FF);
        using var session = NativeThemeSession.Open();
        SDLGpuRenderer r = session.Renderer;
        using var scene = new ModernDialogScene(Columns, Rows);

        r.StyledTheme = StyledTheme.Light;
        GpuFrameCapture light = session.Capture(scene, styled: true);
        Assert.True(light.Styled, r.StyledUnavailableReason ?? "not styled");
        TerminalGpuPipeline p = r.PipelineForTesting!;
        Assert.False(p.LogoResident);
        Assert.Equal((0, 0), (p.LogoTexturesCreated, p.LogoTexturesReleased));

        // No logo → logo.
        r.StyledTheme = red;
        GpuFrameCapture redFrame = session.Capture(scene, styled: true);
        Assert.True(p.LogoResident);
        Assert.True(p.LastStyledLogoQuads > 0);
        Assert.Equal(1, p.LogoTexturesCreated);
        // Stable frames and an equal theme reuse it.
        r.StyledTheme = WithLogo(0xC0102AFF);
        Assert.Equal(redFrame.Rgba, session.Capture(scene, styled: true).Rgba);
        Assert.Equal(1, p.LogoTexturesCreated);

        // Logo → another logo: replaced, never two at once.
        r.StyledTheme = blue;
        Assert.NotEqual(redFrame.Rgba, session.Capture(scene, styled: true).Rgba);
        Assert.Equal(2, p.LogoTexturesCreated);
        Assert.Equal(0, p.LogoTexturesReleased);
        Assert.True(p.LogoResident);

        // Logo → no logo: released on the transition only, and the frame is the plain theme's.
        r.StyledTheme = StyledTheme.Light;
        Assert.Equal(light.Rgba, session.Capture(scene, styled: true).Rgba);
        Assert.False(p.LogoResident);
        Assert.Equal(1, p.LogoTexturesReleased);
        Assert.Equal(light.Rgba, session.Capture(scene, styled: true).Rgba);
        Assert.Equal((2, 1), (p.LogoTexturesCreated, p.LogoTexturesReleased));   // stable frames: nothing created or released

        // Repeated switching: one texture per logo frame after a plain one, one release per transition.
        for (int i = 0; i < 3; i++)
        {
            r.StyledTheme = red;
            Assert.Equal(redFrame.Rgba, session.Capture(scene, styled: true).Rgba);
            r.StyledTheme = StyledTheme.Dark;
            session.Capture(scene, styled: true);
            Assert.False(p.LogoResident);
        }
        Assert.Equal((5, 4), (p.LogoTexturesCreated, p.LogoTexturesReleased));

        // A logo that fails to load: the theme is drawn without it, nothing is held, and nothing is retried per frame.
        StyledTheme broken = WithLogo(0x20C040FF);
        TerminalGpuPipeline.SimulateLogoFailureForTesting = true;
        try
        {
            r.StyledTheme = broken;
            GpuFrameCapture failed = session.Capture(scene, styled: true);
            Assert.True(failed.Styled);
            Assert.False(p.LogoResident);
            Assert.Equal(0, p.LastStyledLogoQuads);
            Assert.Equal(light.Rgba, failed.Rgba);
            TerminalGpuPipeline.SimulateLogoFailureForTesting = false;
            Assert.Equal(light.Rgba, session.Capture(scene, styled: true).Rgba);   // a failed image is not tried again
            Assert.Equal(5, p.LogoTexturesCreated);
        }
        finally
        {
            TerminalGpuPipeline.SimulateLogoFailureForTesting = false;
        }
        r.StyledTheme = StyledTheme.Light;
        session.Capture(scene, styled: true);
        Assert.Equal(4, p.LogoTexturesReleased);   // nothing was resident

        // A logo resident at shutdown is released with the renderer (disposed by the session).
        r.StyledTheme = blue;
        session.Capture(scene, styled: true);
        Assert.True(p.LogoResident);
        _output.WriteLine($"backend={light.Backend} created={p.LogoTexturesCreated} released={p.LogoTexturesReleased}");
    }
}
