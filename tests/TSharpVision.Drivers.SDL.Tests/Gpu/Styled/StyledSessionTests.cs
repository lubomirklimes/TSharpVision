using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Semantics;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled;

/// <summary>
/// TV20c-2 lifecycle, device-free: one publisher per program/driver association, no scene work in classic mode or once
/// styled rendering is unavailable, scene-only invalidation presents, program swap and disposal leave no registration.
/// </summary>
[Collection("SDL initialization")]
public sealed class StyledSessionTests
{
    private sealed class Sink
    {
        public readonly List<SemanticSnapshot?> Published = new();
        public int Presents;
        public bool Available = true;
    }

    private static StyledSceneSession Session(object driver, Sink sink) =>
        new(driver, () => sink.Available, s => sink.Published.Add(s), () => sink.Presents++);

    [Fact]
    public void Classic_mode_registers_nothing_and_options_default_to_classic()
    {
        int before = PixelGraphicsSynchronization.SceneObserverCount;
        Assert.Null(SDLGpuOptions.ParseStyle(null));
        Assert.Null(SDLGpuOptions.ParseStyle("classic"));
        Assert.Null(SDLGpuOptions.ParseStyle(" Classic "));
        Assert.Same(StyledTheme.Light, SDLGpuOptions.ParseStyle("modern-light"));
        Assert.Same(StyledTheme.Light, SDLGpuOptions.ParseStyle("light"));
        Assert.Same(StyledTheme.Dark, SDLGpuOptions.ParseStyle("Modern-Dark"));
        Assert.Same(StyledTheme.Dark, SDLGpuOptions.ParseStyle("dark"));
        using var warnings = new StringWriter();
        Assert.Null(SDLGpuOptions.ParseStyle("neon", warnings));
        Assert.Contains("Unknown style 'neon'", warnings.ToString());
        // The ids of the development versions are names like any other: a theme may have them.
        foreach (string former in new[] { "experimental", "experimental-neutral", "experimental-alt", "experimental-warm" })
        {
            Assert.Null(SDLGpuOptions.ParseStyle(former, TextWriter.Null));
            Assert.False(StyledTheme.IsReservedId(former));
        }
        Assert.DoesNotContain("experimental", warnings.ToString());
        var driver = new SDLGpuDriver();   // never initialized: no renderer, no session
        Assert.Null(driver.StyledSessionForTesting);
        driver.SetStyledTheme(StyledTheme.Light);   // no renderer yet: nothing is created
        Assert.Null(driver.StyledSessionForTesting);
        Assert.Equal(before, PixelGraphicsSynchronization.SceneObserverCount);
    }

    [Fact]
    public void One_publisher_per_program_scene_per_changed_frame_invalidate_presents_and_dispose_unregisters()
    {
        using var scene = new StyledTestScene().Populate();
        int baseline = PixelGraphicsSynchronization.SceneObserverCount;
        var sink = new Sink();
        StyledSceneSession session = Session(scene.Driver, sink);
        Assert.Equal(baseline + 1, PixelGraphicsSynchronization.SceneObserverCount);

        PixelGraphicsSynchronization.BeforePresent(scene.App);       // attaches; the publisher runs from the next pass
        Assert.Equal(1, session.Attachments);
        Assert.Equal(1, sink.Presents);
        Assert.DoesNotContain(sink.Published, p => p != null);
        PixelGraphicsSynchronization.BeforePresent(scene.App);       // first capture
        Assert.Single(sink.Published, p => p != null);
        Assert.Equal(ScreenGeneration.Current, sink.Published[^1]!.FrameGeneration);

        for (int i = 0; i < 20; i++) PixelGraphicsSynchronization.BeforePresent(scene.App);   // idle (nested loops alike)
        PixelGraphicsSynchronization.BeforePresent();                 // TScreen.GetEvent's second present
        Assert.Single(sink.Published, p => p != null);
        Assert.Equal(1, session.Attachments);

        scene.List.FocusItem(3);                                       // a cell change → exactly one new scene
        PixelGraphicsSynchronization.BeforePresent(scene.App);
        PixelGraphicsSynchronization.BeforePresent(scene.App);
        Assert.Equal(2, sink.Published.Count(p => p != null));

        int presents = sink.Presents;
        session.Invalidate();                                          // scene-only change: recapture and present
        Assert.Equal(presents + 1, sink.Presents);
        PixelGraphicsSynchronization.BeforePresent(scene.App);
        Assert.Equal(3, sink.Published.Count(p => p != null));
        Assert.True(sink.Published[^1]!.SharesSceneWith(sink.Published[^2]));   // same tree → shared scene data

        sink.Available = false;                                        // styled became unavailable: no capture
        session.Invalidate();
        PixelGraphicsSynchronization.BeforePresent(scene.App);
        Assert.Equal(3, sink.Published.Count(p => p != null));

        session.Dispose();
        Assert.Null(sink.Published[^1]);                               // the renderer's scene is cleared
        Assert.Equal(baseline, PixelGraphicsSynchronization.SceneObserverCount);
        PixelGraphicsSynchronization.BeforePresent(scene.App);
        Assert.Equal(3, sink.Published.Count(p => p != null));
    }

    [Fact]
    public void Programs_of_other_drivers_are_ignored_and_a_new_program_swaps_the_publisher()
    {
        using var scene = new StyledTestScene().Populate();
        int baseline = PixelGraphicsSynchronization.SceneObserverCount;
        var sink = new Sink();
        using StyledSceneSession session = Session(new object(), sink);    // not the current display driver
        PixelGraphicsSynchronization.BeforePresent(scene.App);
        PixelGraphicsSynchronization.BeforePresent(scene.App);
        Assert.Equal(0, session.Attachments);
        Assert.Empty(sink.Published);

        var sink2 = new Sink();
        using StyledSceneSession own = Session(scene.Driver, sink2);
        PixelGraphicsSynchronization.BeforePresent(scene.App);
        SemanticFramePublisher first = own.PublisherForTesting!;
        var second = new StyledTestApp();
        try
        {
            PixelGraphicsSynchronization.BeforePresent(second);            // another program presents through this driver
            Assert.Equal(2, own.Attachments);
            Assert.True(first.IsDisposed);
            Assert.NotSame(first, own.PublisherForTesting);
            // Exactly one publisher (plus the two sessions' own observers) is registered.
            Assert.Equal(baseline + 3, PixelGraphicsSynchronization.SceneObserverCount);
        }
        finally
        {
            TDisplay.driver = scene.Driver;
            second.ShutDown();
        }
        own.Dispose();
        session.Dispose();
        Assert.Equal(baseline, PixelGraphicsSynchronization.SceneObserverCount);
    }
}
