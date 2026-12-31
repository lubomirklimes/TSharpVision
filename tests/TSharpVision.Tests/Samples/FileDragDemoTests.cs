using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.Samples.TVDemo;
using TSharpVision.Tests.Infrastructure;
using Xunit;

namespace TSharpVision.Tests.Samples;

/// <summary>TV-DND-1: the TVDemo window uses the two public capabilities only, so any driver that has them will do.</summary>
[Collection("NonParallel")]
public sealed class FileDragDemoTests
{
    private sealed class DragDriver(IDriver inner) : IDriver, IFileDragDriver, IFileDropDriver
    {
        public List<(string[] Files, FileDragEffects Allowed)> Drags { get; } = [];
        public FileDragAvailability FileDragAvailability => FileDragAvailability.Available;
        public event EventHandler<FilesDroppedEventArgs>? FilesDropped;
        public int Subscribers => FilesDropped?.GetInvocationList().Length ?? 0;
        public void Drop(TPoint? cell, params string[] files) => FilesDropped?.Invoke(this, new(files, cell));

        public FileDragResult StartFileDrag(IReadOnlyList<string> paths, FileDragEffects allowed = FileDragEffects.Copy)
        {
            Assert.All(paths, path => Assert.True(File.Exists(path)));
            Drags.Add((paths.ToArray(), allowed));
            Mouse(Events.evMouseUp, new TPoint(0, 0), 0); // as the real drivers do
            return new(FileDragStatus.Dropped, FileDragEffects.Copy);
        }

        public void Initialize() => inner.Initialize();
        public void Suspend() => inner.Suspend();
        public void Resume() => inner.Resume();
        public void Shutdown() => inner.Shutdown();
        public ushort GetCols() => inner.GetCols();
        public ushort GetRows() => inner.GetRows();
        public TDisplay.SM GetScreenMode() => inner.GetScreenMode();
        public void SetScreenMode(TDisplay.SM mode) => inner.SetScreenMode(mode);
        public ScreenBuffer AllocateScreenBuffer() => inner.AllocateScreenBuffer();
        public void ClearScreen(ushort cols, ushort rows) => inner.ClearScreen(cols, rows);
        public ushort GetCursorType() => inner.GetCursorType();
        public void SetCursorType(ushort cursorType) => inner.SetCursorType(cursorType);
        public void SetCaretPosition(int x, int y) => inner.SetCaretPosition(x, y);
        public void WriteBuf(int x, int y, int w, int h, Span<TScreenChar> buf) => inner.WriteBuf(x, y, w, h, buf);
        public void MakeBeep() { }
        public void PumpMessages() => inner.PumpMessages();
        public bool ReadKeyEvent(out TEvent ev) => inner.ReadKeyEvent(out ev);
        public bool SupportsMouse => true;
        public bool SupportsTrueColor => false;
        public bool SupportsGraphics => false;
    }

    private static void Mouse(ushort what, TPoint where, ushort buttons)
    {
        var ev = new TEvent { What = what };
        (ev.mouse.where, ev.mouse.buttons) = (where, (byte)buttons);
        TEventQueue.Enqueue(ev);
    }

    private static void Turn(TProgram app)
    {
        TEvent ev = default;
        app.GetEvent(ref ev);
        if (ev.What != Events.evNothing) app.HandleEvent(ref ev);
    }

    [Fact]
    public void Rows_are_dragged_after_a_move_and_drops_are_only_shown()
    {
        using var scope = new DriverScope();
        using var registry = new StreamableRegistryScope();
        var driver = new DragDriver(scope.Driver);
        TDisplay.driver = driver;
        var app = new TVDemoApp();
        try
        {
            TEvent open = ScriptedDemoApp.CommandEvent(ShowcaseCmd.FileDrag);
            app.HandleEvent(ref open);
            var window = Assert.IsType<FileDragWindow>(app.DeskTop!.current);
            Assert.Equal(1, driver.Subscribers);
            TPoint row = window.List.MakeGlobal(new TPoint(3, 1)), further = row;
            further.x += 1;

            // A click, and a move inside the cell, drag nothing.
            Mouse(Events.evMouseDown, row, Events.mbLeftButton);
            Mouse(Events.evMouseMove, row, Events.mbLeftButton);
            Mouse(Events.evMouseUp, row, 0);
            for (int i = 0; i < 4; i++) Turn(app);
            Assert.Empty(driver.Drags);
            Assert.Equal(1, window.List.Current);

            Mouse(Events.evMouseDown, row, Events.mbLeftButton);
            Mouse(Events.evMouseMove, further, Events.mbLeftButton);
            for (int i = 0; i < 4; i++) Turn(app);
            Assert.Equal([window.Files[1]], Assert.Single(driver.Drags).Files);
            Assert.Equal(FileDragEffects.Copy, driver.Drags[0].Allowed);
            window.Status.GetText(out string status);
            Assert.Equal("Drag: Dropped (Copy)", status);

            row.y += 2;
            further.y += 2;
            Mouse(Events.evMouseDown, row, Events.mbLeftButton);
            Mouse(Events.evMouseMove, further, Events.mbLeftButton);
            for (int i = 0; i < 4; i++) Turn(app);
            Assert.Equal(window.Files, driver.Drags[1].Files);

            driver.Drop(row, @"C:\{0} not a format.txt", @"C:\folder\");
            Assert.Equal(["2 dropped on row 4 of the list:", @"  {0} not a format.txt", "  folder", ""], OperatingSystem.IsWindows()
                ? window.Dropped : window.Dropped.Select(line => line.Replace(@"C:\", "").Replace("folder\\", "folder")));
            driver.Drop(null, "/a", "/b", "/c", "/d");
            Assert.Equal(["4 dropped somewhere:", "  a", "  b", "  and 2 more"], window.Dropped);
            driver.Drop(new TPoint(79, 24), "/a");
            Assert.Equal("1 dropped at column 80, line 25:", window.Dropped.First());

            string folder = Path.GetDirectoryName(window.Files[0])!;
            window.Close();
            Assert.False(Directory.Exists(folder));
            Assert.Equal(0, driver.Subscribers);
        }
        finally
        {
            app.ShutDown();
            TDisplay.driver = scope.Driver;
        }
    }

    [Fact]
    public void Without_the_capabilities_the_window_says_so()
    {
        using var scope = new DriverScope();
        using var registry = new StreamableRegistryScope();
        var app = new TVDemoApp();
        try
        {
            var window = new FileDragWindow(new TRect(4, 2, 56, 20));
            app.DeskTop!.Insert(window);
            string text = ScriptedDemoApp.Text(window);
            Assert.Contains("cannot drag", text);
            Assert.Contains("cannot receive", text);
            window.Close();
        }
        finally { app.ShutDown(); }
    }
}
