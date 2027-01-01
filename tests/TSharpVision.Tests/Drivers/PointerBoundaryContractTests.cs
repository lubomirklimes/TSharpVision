using TSharpVision.Constants;
using TSharpVision.Drivers;
using Xunit;

namespace TSharpVision.Tests.Drivers;

/// <summary><c>meOutside</c> and <see cref="IPointerBoundaryDriver"/> without a window: values, the queue, and delivery to a view.</summary>
public sealed class PointerBoundaryContractTests : IDisposable
{
    private readonly int _repeatDelay = TEventQueue.RepeatDelay;

    public PointerBoundaryContractTests() => Clear();

    public void Dispose()
    {
        TEventQueue.RepeatDelay = _repeatDelay;
        Clear();
    }

    [Fact]
    public void The_flag_is_a_bit_of_its_own()
    {
        Assert.Equal(0x40u, Events.meOutside);
        uint others = Events.meMouseMoved | Events.meDoubleClick | Events.meWheelUp | Events.meWheelDown | Events.meWheelLeft | Events.meWheelRight;
        Assert.Equal(0u, others & Events.meOutside);
        MouseEventType mouse = default;
        mouse.eventFlags = Events.meOutside;
        Assert.False(mouse.doubleClick);
        mouse.doubleClick = true;
        mouse.doubleClick = false;
        Assert.Equal(Events.meOutside, mouse.eventFlags);
    }

    [Fact]
    public void Drivers_without_a_window_of_their_own_do_not_have_the_capability()
    {
        object driver = new NullDriver(80, 25);
        Assert.False(driver is IPointerBoundaryDriver);
        Assert.Equal(["ReportsPointerOutside"], typeof(IPointerBoundaryDriver).GetProperties().Select(p => p.Name));
        Assert.Equal(["FileDragAvailability"], typeof(IFileDragDriver).GetProperties().Select(p => p.Name)); // that contract is as it was
    }

    [Fact]
    public void The_queue_keeps_the_flag_of_moves_and_releases_with_the_same_cell_and_buttons()
    {
        Queue(Events.evMouseDown, 1, 0);
        Queue(Events.evMouseMove, 1, Events.meMouseMoved);
        Queue(Events.evMouseMove, 1, Events.meMouseMoved | Events.meOutside);
        Queue(Events.evMouseMove, 1, Events.meMouseMoved);
        Queue(Events.evMouseUp, 0, Events.meOutside);
        Assert.Equal([(Events.evMouseDown, 0u), (Events.evMouseMove, 1u), (Events.evMouseMove, 0x41u), (Events.evMouseMove, 1u), (Events.evMouseUp, 0x40u)], ReadAll());
    }

    [Fact]
    public void A_press_never_has_it_and_a_second_click_is_still_one()
    {
        Queue(Events.evMouseDown, 1, Events.meOutside);
        Queue(Events.evMouseUp, 0, Events.meOutside);
        Queue(Events.evMouseDown, 1, Events.meOutside);
        Assert.Equal([(Events.evMouseDown, 0u), (Events.evMouseUp, 0x40u), (Events.evMouseDown, Events.meDoubleClick)], ReadAll());
    }

    [Fact]
    public void What_the_queue_makes_of_another_press_keeps_it()
    {
        TEventQueue.RepeatDelay = 0;
        Queue(Events.evMouseDown, 1, 0);
        Queue(Events.evMouseDown, 1, Events.meOutside);
        Queue(Events.evMouseDown, 1, 0);
        Queue(Events.evMouseDown, 1, Events.meOutside, column: 1);
        Assert.Equal([(Events.evMouseDown, 0u), (Events.evMouseAuto, 0x40u), (Events.evMouseAuto, 0u), (Events.evMouseMove, 0x41u)], ReadAll());
    }

    private sealed class Tracker(TRect bounds) : TView(bounds)
    {
        public List<(ushort, uint)> Seen { get; } = [];
        public override void HandleEvent(ref TEvent ev)
        {
            base.HandleEvent(ref ev);
            if (ev.What != Events.evMouseDown) return;
            while (MouseEvent(ref ev, Events.evMouseMove | Events.evMouseAuto)) Seen.Add((ev.What, ev.mouse.eventFlags));
            Seen.Add((ev.What, ev.mouse.eventFlags));
            ClearEvent(ref ev);
        }
    }

    [Fact]
    public void A_view_gets_leaving_returning_and_the_release_outside()
    {
        IDriver? driver = TDisplay.driver;
        ScreenBuffer? screen = TScreen.ScreenBuffer;
        (ushort width, ushort height) = (TScreen.ScreenWidth, TScreen.ScreenHeight);
        TProgram? app = null;
        try
        {
            var headless = new NullDriver(80, 25);
            headless.Initialize();
            (TDisplay.driver, TScreen.ScreenWidth, TScreen.ScreenHeight) = (headless, 80, 25);
            TScreen.ScreenBuffer = headless.AllocateScreenBuffer();
            app = new TProgram();
            var view = new Tracker(new TRect(0, 3, 20, 8));
            app.Insert(view);
            Clear();
            Queue(Events.evMouseDown, 1, 0);
            Queue(Events.evMouseMove, 1, Events.meMouseMoved | Events.meOutside);
            Queue(Events.evMouseMove, 1, Events.meMouseMoved);
            Queue(Events.evMouseUp, 0, Events.meOutside);
            TEvent ev = default;
            app.GetEvent(ref ev);
            app.HandleEvent(ref ev);
            Assert.Equal([(Events.evMouseMove, 0x41u), (Events.evMouseMove, 1u), (Events.evMouseUp, 0x40u)], view.Seen);
        }
        finally
        {
            app?.ShutDown();
            (TDisplay.driver, TScreen.ScreenWidth, TScreen.ScreenHeight, TScreen.ScreenBuffer) = (driver, width, height, screen);
        }
    }

    private static void Queue(ushort what, byte buttons, uint flags, int column = 0)
    {
        TEvent ev = default;
        ev.What = what;
        ev.mouse.where = new TPoint(column, 5);
        (ev.mouse.buttons, ev.mouse.eventFlags) = (buttons, flags);
        TEventQueue.Enqueue(ev);
    }

    private static List<(ushort, uint)> ReadAll()
    {
        var seen = new List<(ushort, uint)>();
        while (true)
        {
            TEvent ev = default;
            TEventQueue.GetNextEvent(ref ev);
            if (ev.What == Events.evNothing) return seen;
            seen.Add((ev.What, ev.mouse.eventFlags));
        }
    }

    private static void Clear()
    {
        TEventQueue.Resume();
        ReadAll();
        TEventQueue.Resume();
    }
}
