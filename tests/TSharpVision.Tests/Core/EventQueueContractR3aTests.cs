using System.Reflection;
using TSharpVision.Constants;
using TSharpVision.Tests.Infrastructure;
using Xunit;

namespace TSharpVision.Tests.Core;

/// <summary>
/// TV20-R3a.0: the shared queue carries <see cref="TEvent"/> and nothing beside it. What EventSourcePixelR2dTests proved
/// of the queue itself (order, suspension, a producer on another thread, no allocation) is kept here without pixels.
/// </summary>
[Collection("NonParallel")]
public sealed class EventQueueContractR3aTests : IDisposable
{
    private readonly DriverScope _driver = new();

    public EventQueueContractR3aTests()
    {
        TEventQueue.Resume();
        Drain();
    }

    public void Dispose()
    {
        Drain();
        TEventQueue.Resume();
        _driver.Dispose();
    }

    private static void Drain()
    {
        while (Next().What != Events.evNothing) { }
    }

    private static TEvent Next()
    {
        TEvent ev = default;
        TEventQueue.GetNextEvent(ref ev);
        return ev;
    }

    private static TEvent Mouse(ushort what, int x, int y, int buttons)
    {
        TEvent ev = default;
        ev.What = what;
        ev.mouse.where = new TPoint(x, y);
        ev.mouse.buttons = (byte)buttons;
        return ev;
    }

    [Fact]
    public void Core_knows_no_display_pixel_of_an_event()
    {
        FieldInfo[] queues = typeof(TEventQueue).GetFields(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
            .Where(f => f.FieldType.IsGenericType && f.FieldType.GetGenericTypeDefinition() == typeof(Queue<>)).ToArray();
        Assert.Contains(queues, f => f.FieldType == typeof(Queue<TEvent>));
        Assert.All(queues, f => Assert.Contains(f.FieldType.GetGenericArguments()[0].Name, new[] { "TEvent", "TPostedEvent" }));

        const BindingFlags all = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        foreach (Type type in new[] { typeof(TEventQueue), typeof(TEvent), typeof(MouseEventType) })
            Assert.DoesNotContain(type.GetMembers(all), m => m.Name.Contains("Pixel", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(typeof(TEventQueue).Assembly.GetTypes(), t => t.Name is "EventSourcePixel" or "QueuedEvent");
    }

    [Fact]
    public void Two_clicks_in_one_cell_arrive_in_order_and_the_second_is_double()
    {
        for (int i = 0; i < 2; i++)
        {
            TEventQueue.Enqueue(Mouse(Events.evMouseDown, 3, 4, Events.mbLeftButton));
            TEventQueue.Enqueue(Mouse(Events.evMouseUp, 3, 4, 0));
        }
        TEvent first = Next();
        Assert.Equal(Events.evMouseDown, first.What);
        Assert.False((first.mouse.eventFlags & Events.meDoubleClick) != 0);
        Assert.Equal(Events.evMouseUp, Next().What);
        TEvent second = Next();
        Assert.Equal(Events.evMouseDown, second.What);
        Assert.True((second.mouse.eventFlags & Events.meDoubleClick) != 0);
        Assert.Equal(Events.evMouseUp, Next().What);
        Assert.Equal(Events.evNothing, Next().What);
    }

    [Fact]
    public void A_suspended_queue_keeps_its_events()
    {
        TEventQueue.Enqueue(Mouse(Events.evMouseMove, 1, 1, 0));
        TEventQueue.Suspend();
        Assert.Equal(Events.evNothing, Next().What);
        TEventQueue.Resume();
        Assert.Equal(new TPoint(1, 1), Next().mouse.where);
    }

    // The classic order: what waits in the queue (mouse, commands, broadcasts) is read before a key that waits, whichever came first.
    [Fact]
    public void Queued_events_are_read_before_waiting_keys()
    {
        foreach (char c in "ab")
        {
            TEvent key = default;
            key.What = Events.evKeyDown;
            key.keyDown.keyCode = c;
            _driver.Driver.EnqueueKey(key);
        }
        TEventQueue.Enqueue(Mouse(Events.evMouseDown, 1, 1, 1));
        TEventQueue.Enqueue(Mouse(Events.evMouseUp, 1, 1, 0));

        Assert.Equal(Events.evMouseDown, Read().What);
        Assert.Equal(Events.evMouseUp, Read().What);
        Assert.Equal('a', Read().keyDown.keyCode);
        TEventQueue.Enqueue(Mouse(Events.evMouseDown, 2, 2, 1));   // arrives between two waiting keys
        Assert.Equal(Events.evMouseDown, Read().What);
        Assert.Equal('b', Read().keyDown.keyCode);
        Assert.Equal(Events.evNothing, Read().What);

        static TEvent Read()
        {
            TEvent ev = default;
            TScreen.GetEvent(ref ev);
            return ev;
        }
    }

    [Fact]
    public void Events_from_another_thread_arrive_in_order()
    {
        const int count = 20_000;
        var producer = new Thread(() =>
        {
            for (int i = 0; i < count; i++) TEventQueue.Enqueue(Mouse(Events.evMouseMove, i, -i, 0));
        });
        producer.Start();
        int seen = 0;
        long deadline = Environment.TickCount64 + 30_000;
        while (seen < count && Environment.TickCount64 < deadline)
        {
            TEvent ev = Next();
            if (ev.What == Events.evNothing) continue;
            Assert.Equal(new TPoint(seen, -seen), ev.mouse.where);
            seen++;
        }
        producer.Join();
        Assert.Equal(count, seen);
    }

    [Fact]
    public void A_warm_queue_allocates_nothing()
    {
        Pass(4096); // the queue's storage grows once
        Assert.Equal(0, TSharpVision.Drivers.SDL.Tests.AllocationMeter.Measure(static () => Pass(4096)));

        static void Pass(int count)
        {
            for (int i = 0; i < count; i++) TEventQueue.Enqueue(Mouse(Events.evMouseMove, i % 80, 0, 0));
            for (int i = 0; i < count; i++) Next();
        }
    }
}
