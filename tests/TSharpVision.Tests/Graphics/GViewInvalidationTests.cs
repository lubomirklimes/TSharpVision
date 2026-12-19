using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.Graphics;
using TSharpVision.Tests.Samples;
using Xunit;
using Xunit.Abstractions;
using AllocationMeter = TSharpVision.Drivers.SDL.Tests.AllocationMeter;
using static TSharpVision.Tests.Graphics.PixelGeometry;

namespace TSharpVision.Tests.Graphics;

/// <summary>An animated object: each tick moves it one logical step.</summary>
internal class MovingBox : GObject
{
    public MovingBox() : base(0xFFFF00FF) { }
    public int Ticks { get; private set; }
    public override void GraphProd() => Ticks++;
    public override void GraphDraw(GraphicsCanvas canvas, int x, int y, int w, int h) =>
        canvas.FillRect(x + Ticks % Math.Max(1, w - 4), y, 4, 4, Color);
}

/// <summary>
/// A <see cref="GView"/> runs its timer only while an object of its display list overrides
/// <see cref="GObject.GraphProd"/>. A static view posts nothing; a change made without
/// <see cref="TView.DrawView"/> is found by the synchronizer when the event loop next runs.
/// </summary>
[Collection("NonParallel")]
public sealed class GViewInvalidationTests(ITestOutputHelper output)
{
    private sealed class InheritedMovingBox : MovingBox;

    // A member that only shares the name: the view's virtual call never reaches it.
    private sealed class HidingBox() : GBox(0, 0, 100, 100, 0xFF0000FF)
    {
        public new void GraphProd() => throw new InvalidOperationException("not the virtual method");
    }

    private static readonly PixelImage Image = TestPatterns.Checkerboard(16, 16, 4, 0x112233FF, 0xAABBCCFF);

    private static DemoTestScope PixelScope(out PixelRecordingDriver driver)
    {
        Assert.Equal(0, GView.ExposedCount);
        PixelRecordingDriver? created = null;
        var scope = new DemoTestScope(wrapDriver: inner => created = new PixelRecordingDriver(inner));
        driver = created!;
        TEventQueue.ClearPosted();
        return scope;
    }

    private static GWindow Open(ScriptedDemoApp app, params GObject[] objects)
    {
        var win = new GWindow(new TRect(2, 2, 40, 16), "g", Views.wnNoNumber);
        foreach (GObject o in objects) win.Insert(o);
        app.DeskTop!.Insert(win);
        return win;
    }

    private static void AssertSilent(GView view)
    {
        Assert.False(view.IsAnimating);
        TEventQueue.ClearPosted();
        Thread.Sleep(10 * 1000 / GView.TickHz);
        Assert.Equal(0, TEventQueue.PostedCount);
    }

    private static void AssertTicks(GView view)
    {
        Assert.True(view.IsAnimating);
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (TEventQueue.PostedCount == 0 && DateTime.UtcNow < deadline) Thread.Sleep(5);
        Assert.True(TEventQueue.PostedCount > 0, "the timer posts nothing");
    }

    // ── The timer ────────────────────────────────────────────────────────

    [Fact]
    public void A_static_view_shows_its_image_and_never_starts_the_timer()
    {
        using var scope = PixelScope(out var driver);
        GView view = Open(scope.App, new GImage(Image), new GLine(0, 0, 100, 100, 0xFFFFFFFF), new HidingBox()).View;
        Present(scope.App);
        Assert.True(driver.PresentedHasLayer(view));
        AssertSilent(view);
        view.DrawView();
        view.Tick();
        Present(scope.App);
        AssertSilent(view);
    }

    [Fact]
    public void Inserting_and_deleting_an_animated_object_starts_and_stops_the_timer()
    {
        using var scope = PixelScope(out _);
        GView view = Open(scope.App, new GImage(Image)).View;
        Present(scope.App);
        AssertSilent(view);

        var first = new MovingBox();
        var second = new InheritedMovingBox(); // the override is inherited
        view.Insert(first);
        AssertTicks(view);
        view.Insert(second);
        view.Delete(first);
        AssertTicks(view); // the subclass alone keeps it running
        view.Delete(second);
        AssertSilent(view);
        Present(scope.App);
        AssertSilent(view);
    }

    [Fact]
    public void A_display_list_changed_directly_starts_the_timer_at_the_next_pass_and_stops_it_at_the_next_tick()
    {
        using var scope = PixelScope(out _);
        GView view = Open(scope.App, new GImage(Image)).View;
        Present(scope.App);
        view.DisplayList.Add(new MovingBox());
        Assert.False(view.IsAnimating);
        Present(scope.App);
        AssertTicks(view);

        view.DisplayList.RemoveAt(1);
        Assert.True(view.IsAnimating);
        view.Tick();
        AssertSilent(view);
    }

    [Fact]
    public void A_posted_tick_moves_the_animated_object_and_resubmits()
    {
        using var scope = PixelScope(out var driver);
        var box = new MovingBox();
        GView view = Open(scope.App, new GImage(Image), box).View;
        Present(scope.App);
        GraphicsPrimitive[] before = driver.Primitives(view);
        int ticks = box.Ticks;
        AssertTicks(view);
        Present(scope.App);
        Assert.True(box.Ticks > ticks);
        Assert.NotEqual(before, driver.Primitives(view));
    }

    // ── Changes in a static view ─────────────────────────────────────────

    [Fact]
    public void DrawView_resubmits_at_once()
    {
        using var scope = PixelScope(out var driver);
        var image = new GImage(Image);
        GView view = Open(scope.App, image).View;
        Present(scope.App);
        int submissions = driver.Submissions;
        image.Opacity = 100;
        view.DrawView();
        Assert.Equal(submissions + 1, driver.Submissions);
        Assert.Equal(view.SubmittedPrimitives.ToArray(), driver.Primitives(view));
        Present(scope.App);
        Assert.Equal(submissions + 1, driver.Submissions); // the pass finds nothing more to do
    }

    [Fact]
    public void A_direct_change_is_submitted_once_by_the_next_pass_and_presented_in_it()
    {
        using var scope = PixelScope(out var driver);
        var image = new GImage(Image);
        GView view = Open(scope.App, image).View;
        Present(scope.App);

        void Expect(string what, Action change)
        {
            int submissions = driver.Submissions, presents = driver.Presents;
            change();
            Assert.Equal(submissions, driver.Submissions);
            Present(scope.App);
            Assert.True(driver.Presents > presents);
            Assert.True(submissions + 1 == driver.Submissions, $"{what}: {driver.Submissions - submissions} submissions");
            Assert.Equal(view.SubmittedPrimitives.ToArray(), driver.Primitives(view));
            Assert.Equal(0, TEventQueue.PostedCount); // no wake-up of its own
        }

        Expect("primitive", () => image.Opacity = 100);
        // Another instance with the same size and place: only the image differs, not the primitives.
        Expect("image", () => image.Image = TestPatterns.Checkerboard(16, 16, 2, 0x000000FF, 0xFFFFFFFF));
        Expect("added", () => view.DisplayList.Add(new GLine(0, 0, 500, 500, 0xFFFFFFFF)));
        Assert.Equal(2, driver.Primitives(view).Length);
        Expect("cleared", view.DisplayList.Clear);
        Assert.Empty(driver.Primitives(view));
    }

    [Fact]
    public void Unchanged_passes_over_an_image_submit_nothing_and_allocate_nothing()
    {
        using var scope = PixelScope(out var driver);
        GView view = Open(scope.App, new GImage(Image), new GBox(0, 0, 5000, 5000, 0xFFFFFFFF)).View;
        Present(scope.App);
        for (int i = 0; i < 1000; i++) GView.Synchronizer(scope.App);
        int submissions = driver.Submissions;

        const int passes = 10_000;
        long allocated = AllocationMeter.Measure(() => { for (int i = 0; i < passes; i++) GView.Synchronizer(scope.App); });

        Assert.Equal(submissions, driver.Submissions);
        Assert.Equal(0, allocated);
        Assert.True(view.HasGraphicsLayer);
    }

    [Fact]
    public void The_cost_of_an_unchanged_pass_over_the_gallery_is_reported()
    {
        using var scope = PixelScope(out var driver);
        scope.App.RunCommand(TSharpVision.Samples.TVDemo.ShowcaseCmd.GraphicsGallery);
        Present(scope.App);
        for (int i = 0; i < 2000; i++) GView.Synchronizer(scope.App);
        int submissions = driver.Submissions;
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        for (int i = 0; i < 2000; i++) GView.Synchronizer(scope.App);
        TimeSpan elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(start);
        Assert.Equal(submissions, driver.Submissions);
        GView view = scope.App.DeskTop!.current is GWindow win ? win.View : throw new InvalidOperationException();
        output.WriteLine($"gallery, {view.SubmittedPrimitives.Length} primitives: {elapsed.TotalMicroseconds / 2000:F2} us a pass");
    }

    // ── Views that show nothing ──────────────────────────────────────────

    [Fact]
    public void A_covered_or_hidden_static_view_is_not_drawn_and_shows_its_changes_when_it_returns()
    {
        using var scope = PixelScope(out var driver);
        var image = new GImage(Image);
        GWindow win = Open(scope.App, image);
        GView view = win.View;
        var cover = new TWindow(new TRect(0, 0, 60, 20), "cover", Views.wnNoNumber);
        scope.App.DeskTop!.Insert(cover);
        Present(scope.App);
        Assert.False(view.HasGraphicsLayer);
        int submissions = driver.Submissions;
        image.Opacity = 100;
        Present(scope.App);
        Assert.Equal(submissions, driver.Submissions);
        AssertSilent(view);

        cover.Close();
        Present(scope.App);
        Assert.Equal(view.SubmittedPrimitives.ToArray(), driver.Primitives(view));
        AssertSilent(view);

        win.Hide();
        submissions = driver.Submissions;
        image.Opacity = 200;
        Present(scope.App);
        Assert.Equal(submissions, driver.Submissions);
        AssertSilent(view);
        win.Show();
        Present(scope.App);
        Assert.True(driver.PresentedHasLayer(view));
        AssertSilent(view);
    }

    [Fact]
    public void An_animated_object_inserted_while_covered_starts_ticking_when_the_view_is_uncovered()
    {
        using var scope = PixelScope(out _);
        GView view = Open(scope.App, new GImage(Image)).View;
        var cover = new TWindow(new TRect(0, 0, 60, 20), "cover", Views.wnNoNumber);
        scope.App.DeskTop!.Insert(cover);
        Present(scope.App);
        view.Insert(new MovingBox());
        AssertSilent(view);
        cover.Close();
        Present(scope.App);
        AssertTicks(view);
    }
}
