using TSharpVision.Constants;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Rendering.Fonts;
using TSharpVision.Drivers.SDL.Themes;
using TSharpVision.Semantics;
using TSharpVision.ThemeDesigner.Tests;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// Device-free: SDL pointer events through the driver and the shared queue while a preview is open, and that the preview
/// is a picture (TV20-R3a.0): the mouse and the keys change nothing in it, whatever its geometry does, and reach nothing
/// under it. Before R3a.0 the content was operated, with the pixel of each event carried through Core's queue.
/// </summary>
[Collection("SDL initialization")]
public sealed class PreviewInputR2dTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static SdlCellMetrics Cell(int w, int h) => SdlCellMetrics.ForDensity(w, h, 1f);

    private sealed class Rig : IDisposable
    {
        public readonly ThemeTestFiles Files = new();
        public readonly ThemesDirectoryScope Scope;
        public readonly SDLGpuDriver Driver;
        public readonly DesignerHarness H;
        private PreviewGridDecision _decision = PreviewGridDecision.Base;
        private SdlCellMetrics? _cell;

        public Rig(ushort columns = 120)
        {
            Scope = new ThemesDirectoryScope(Path.Combine(Files.Root, "staging"));
            Driver = ThemeDesignerE8aTests.AttachedDriver();
            string file = Path.Combine(Files.Theme(Path.Combine("themes", "brand"), ThemeTestFiles.Json("brand")), "theme.json");
            H = new DesignerHarness(Files.Root, () => Driver, file, columns, 37, Driver);
            Driver.SetStyledInputForTesting(null, StyledTheme.Light);
            Driver.PreviewGridForTesting = _ => _decision;
            Driver.PreviewCellForTesting = _ => _cell;
        }

        public StyledThemePreviewView View => H.App.Live.Window!.View;

        public GpuEmbeddedFrame Frame => Assert.Single(Driver.EmbeddedFrames);

        public TPoint At => View.MakeGlobal(new TPoint(0, 0));

        public void Present() => PixelGraphicsSynchronization.BeforePresent(H.App);

        /// <summary>The preview's cell from now on, as after a late pixel-face answer or a density change.</summary>
        public void SetCell(int w, int h)
        {
            _cell = Cell(w, h);
            Driver.GridAnsweredForTesting();
        }

        /// <summary>What the renderer does after it drew the newest content.</summary>
        public void Drawn()
        {
            GpuEmbeddedContent content = Frame.Content;
            View.LinkForTesting.Drawn(content.Generation,
                PreviewTypographyReport.Build(content.Theme, content.Geometry, content.Grid, "base", null, null, null, null));
        }

        /// <summary>A global host cell over the first node of <paramref name="role"/>, whatever the preview's cell is.</summary>
        public TPoint HostCellOf(SemanticRole role)
        {
            GpuEmbeddedFrame frame = Frame;
            PreviewGeometry g = frame.Content.Geometry;
            SemanticNode node = frame.Content.Scene.Nodes.ToArray().First(n => n.Role == role);
            int px = (node.Bounds.X + 2) * g.CellWidth + g.CellWidth / 2, py = node.Bounds.Y * g.CellHeight + g.CellHeight / 2;
            return new TPoint(frame.X + px / g.HostCellWidth, frame.Y + py / g.HostCellHeight);
        }

        public void Dispose()
        {
            H.Dispose();
            Scope.Dispose();
            Files.Dispose();
        }
    }

    private static SDL3.SDL.Event Button(bool down, int x, int y)
    {
        SDL3.SDL.EventType type = down ? SDL3.SDL.EventType.MouseButtonDown : SDL3.SDL.EventType.MouseButtonUp;
        var e = new SDL3.SDL.Event();
        e.Button = new SDL3.SDL.MouseButtonEvent { Type = type, Button = 1, Down = down, Clicks = 1, X = x, Y = y };
        e.Type = (uint)type;
        return e;
    }

    private static SDL3.SDL.Event Motion(int x, int y)
    {
        var e = new SDL3.SDL.Event();
        e.Motion = new SDL3.SDL.MouseMotionEvent { Type = SDL3.SDL.EventType.MouseMotion, X = x, Y = y };
        e.Type = (uint)SDL3.SDL.EventType.MouseMotion;
        return e;
    }

    private static SDL3.SDL.Event Wheel(int x, int y)
    {
        var e = new SDL3.SDL.Event();
        e.Wheel = new SDL3.SDL.MouseWheelEvent { Type = SDL3.SDL.EventType.MouseWheel, Y = 1, IntegerY = 1, MouseX = x, MouseY = y };
        e.Type = (uint)SDL3.SDL.EventType.MouseWheel;
        return e;
    }

    private static TEvent Next()
    {
        TEvent ev = default;
        TEventQueue.GetNextEvent(ref ev);
        return ev;
    }

    private static TEvent Mouse(ushort what, TPoint where, int buttons)
    {
        TEvent ev = default;
        ev.What = what;
        ev.mouse.where = where;
        ev.mouse.buttons = (byte)buttons;
        return ev;
    }

    // ── The driver's events ──────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_driver_delivers_host_cells_in_order_over_a_preview_with_cells_of_its_own()
    {
        using var r = new Rig();
        r.SetCell(5, 5);
        r.H.Key(Keys.kbF9).Do(() =>
        {
            r.Present();
            TPoint cell = r.At + new TPoint(3, 2);
            int x = cell.x * 10, y = cell.y * 20;
            r.Driver.DrainForTesting(Motion(x + 1, y + 1), Motion(x + 6, y + 6), Button(true, x + 9, y + 11),
                Button(false, x + 9, y + 19), Wheel(x + 9, y + 16));
            foreach (ushort what in new[] { Events.evMouseMove, Events.evMouseDown, Events.evMouseUp, Events.evMouseWheel })
            {
                TEvent ev = Next(); // the burst of motion is one event
                Assert.Equal((what, cell), (ev.What, ev.mouse.where));
            }
            Assert.Equal(Events.evNothing, Next().What);

            // Outside the window to the left and above: the driver gives the nearest cell, as always.
            r.Driver.DrainForTesting(Button(true, x, y), Button(false, -6, -1));
            Assert.Equal(cell, Next().mouse.where);
            Assert.Equal(new TPoint(0, 0), Next().mouse.where);
        }).Alt('X').Run();
    }

    // ── A picture ────────────────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(10, 20)] // the host's cell
    [InlineData(5, 10)]
    [InlineData(16, 32)]
    public void The_mouse_over_the_preview_changes_nothing_in_it_and_reaches_nothing_else(int w, int h)
    {
        using var r = new Rig();
        r.SetCell(w, h);
        GpuEmbeddedContent? shown = null;
        TGroup? content = null;
        int depth = 0;
        r.H.Key(Keys.kbF9).Do(() =>
        {
            r.Present();
            r.Drawn();
            (shown, content, depth) = (r.Frame.Content, r.View.ContentForTesting, r.H.Editor.Session.Document.UndoDepth);
        });
        foreach (SemanticRole role in new[] { SemanticRole.CheckBoxGroup, SemanticRole.Button, SemanticRole.InputLine, SemanticRole.MenuBar })
            r.H.Click(() => r.HostCellOf(role)).Do(Same);
        r.H.Do(() =>
            {
                TPoint over = r.HostCellOf(SemanticRole.ListBox);
                TEventQueue.Enqueue(Mouse(Events.evMouseWheel, over, 0));
                TEventQueue.Enqueue(Mouse(Events.evMouseMove, over, 0));
                r.Driver.DrainForTesting(Motion(over.x * 10 + 5, over.y * 20 + 5)); // no hover either
            })
            .Do(Same)
            .Do(() =>
            {
                // The click selected the window, as in any window; the view under the picture took it.
                Assert.Same(r.H.App.Live.Window, r.H.Window());
                Assert.Equal(depth, r.H.Editor.Session.Document.UndoDepth);
                Assert.False(r.H.Editor.Session.IsDirty);
                foreach (ushort what in new[] { Events.evMouseDown, Events.evMouseUp, Events.evMouseMove, Events.evMouseAuto, Events.evMouseWheel })
                {
                    TEvent ev = Mouse(what, r.At + new TPoint(3, 2), 0);
                    r.View.HandleEvent(ref ev);
                    Assert.Equal(Events.evNothing, ev.What);
                }
            })
            .Alt('X').Run();

        void Same()
        {
            r.Present();
            Assert.Null(r.H.Modal());
            Assert.Same(content, r.View.ContentForTesting);
            Assert.Same(shown, r.Frame.Content); // not even a new picture
        }
    }

    [Fact]
    public void A_held_button_captures_nothing_and_a_new_layout_does_not_wait_for_its_release()
    {
        using var r = new Rig();
        TGroup? old = null;
        r.H.Key(Keys.kbF9)
            .Do(() =>
            {
                r.Present();
                old = r.View.ContentForTesting;
                TEventQueue.Enqueue(Mouse(Events.evMouseDown, r.HostCellOf(SemanticRole.Button), Events.mbLeftButton));
            })
            .Do(() =>
            {
                r.SetCell(16, 32);
                r.Present();
                Assert.NotSame(old, r.View.ContentForTesting); // at once: no loop of the content holds its views
                Assert.Equal(16, r.Frame.Content.Geometry.CellWidth);
                TEventQueue.Enqueue(Mouse(Events.evMouseUp, r.At, 0));
            })
            .Key(Keys.kbF6) // and the designer goes on
            .Do(() => Assert.Same(r.H.Editor, r.H.Window()))
            .Alt('X').Run();
    }

    [Fact]
    public void Keys_in_the_previews_window_are_the_designers()
    {
        using var r = new Rig();
        GpuEmbeddedContent? shown = null;
        r.H.Key(Keys.kbF9).Key(Keys.kbF9) // open, then activate
            .Do(() =>
            {
                Assert.Same(r.H.App.Live.Window, r.H.Window());
                r.Present();
                shown = r.Frame.Content;
            })
            .Type("zz ").Key(Keys.kbTab).Key(Keys.kbShiftTab).Key(Keys.kbDown).Key(Keys.kbEnter).Alt('M').Alt('B')
            .Do(() =>
            {
                r.Present();
                Assert.Same(shown, r.Frame.Content);
                Assert.Null(r.H.Modal());
                Assert.Same(r.H.App.Live.Window, r.H.Window());
                Assert.False(r.H.Editor.Session.IsDirty);
            })
            .Key(Keys.kbCtrlT).Do(() => Assert.NotNull(r.H.Modal())).Key(Keys.kbEsc) // a designer command
            .Key(Keys.kbEsc).Do(() => Assert.Null(r.H.App.Live.Window))              // Esc is the window's
            .Alt('X').Run();
    }

    [Fact]
    public void A_view_that_starts_a_loop_while_it_is_composed_does_not_hang_the_application()
    {
        using var r = new Rig();
        r.H.Do(() =>
        {
            ushort result = 0xFFFF;
            var view = new StyledThemePreviewView(new TRect(0, 0, 40, 12), root => result = root.ExecView(new TDialog(new TRect(1, 1, 20, 8), "Loop")));
            Assert.Equal(Views.cmCancel, result);
            view.ShutDown();
        }).Alt('X').Run();
    }

    [Fact]
    public void Loops_for_the_mouse_and_for_a_key_end_too_and_one_that_never_ends_is_an_error()
    {
        using var r = new Rig();
        r.H.Do(() =>
        {
            int passes = 0;
            var view = new StyledThemePreviewView(new TRect(0, 0, 40, 12), root =>
            {
                TEvent press = Mouse(Events.evMouseDown, new TPoint(1, 1), Events.mbLeftButton);
                while (root.MouseEvent(ref press, Events.evMouseMove)) passes++;
                TEvent key = default;
                root.KeyEvent(ref key);
                Assert.Equal(Keys.kbEsc, key.keyDown.keyCode);
            });
            Assert.Equal(0, passes);
            view.ShutDown();

            TCommandSet commands = TView.curCommandSet;
            Assert.Throws<InvalidOperationException>(() => new StyledThemePreviewView(new TRect(0, 0, 40, 12), root =>
            {
                TEvent ev = default;
                while (true) root.GetEvent(ref ev);
            }));
            Assert.Same(commands, TView.curCommandSet);
        }).Alt('X').Run();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Content_that_throws_gives_the_application_its_state_back_and_does_not_stop_later_layouts(bool whileLeaving)
    {
        using var r = new Rig();
        r.H.Key(Keys.kbCtrlT).Do(() => // under a modal dialog of the application
        {
            TCommandSet commands = TView.curCommandSet;
            TView? modal = TView.ModalTopView;
            Assert.NotNull(modal);
            bool fail = false;
            int composed = 0;
            var view = new StyledThemePreviewView(new TRect(0, 0, 40, 12), root =>
            {
                composed++;
                if (fail && !whileLeaving) throw new InvalidOperationException("compose");
                root.Insert(new Thrower(new TRect(0, 0, 1, 1)) { Fail = fail, eventMask = 0xFFFF });
                if (fail) TView.commandSetChanged = true;
            });
            fail = true;
            Assert.Throws<InvalidOperationException>(() => view.ChangeBounds(new TRect(0, 0, 50, 12)));
            Unchanged();
            fail = false;
            view.ChangeBounds(new TRect(0, 0, 60, 12));
            Unchanged();
            Assert.Equal(3, composed);
            Assert.NotNull(view.ContentForTesting);
            view.ShutDown();
            Unchanged();

            void Unchanged()
            {
                Assert.Same(commands, TView.curCommandSet);
                Assert.Same(modal, TView.ModalTopView);
            }
        }).Key(Keys.kbEsc).Alt('X').Run();
    }

    private sealed class Thrower(TRect bounds) : TView(bounds)
    {
        public bool Fail { get; init; }

        public override void HandleEvent(ref TEvent ev)
        {
            if (Fail && ev.What == Events.evBroadcast && ev.message.command == Views.cmCommandSetChanged)
                throw new InvalidOperationException("broadcast");
            base.HandleEvent(ref ev);
        }
    }

    // The sample's focused check box asks for the hardware caret; the preview's window has no view that sets another.
    [Theory]
    [InlineData(100)] // the preview floats over the editor
    [InlineData(120)] // and beside it
    public void A_new_layout_leaves_no_caret_of_the_sample_on_the_screen(int columns)
    {
        using var r = new Rig((ushort)columns);
        r.H.Key(Keys.kbF9).Key(Keys.kbF9).Do(() =>
        {
            Assert.Same(r.H.App.Live.Window, r.H.Window());
            r.Present();
            foreach ((int w, int h) in new[] { (16, 32), (5, 10), (10, 20) })
            {
                TGroup? old = r.View.ContentForTesting;
                r.SetCell(w, h);
                r.Present();
                Assert.NotSame(old, r.View.ContentForTesting);
                Assert.Equal(0, r.Driver.GetCursorType());
            }
        }).Alt('X').Run();
    }

    [Fact]
    public void Opening_and_relaying_out_a_docked_preview_keeps_the_editors_caret()
    {
        using var r = new Rig();
        (int, ushort) before = default;
        r.H.Key(Keys.kbCtrlF).Type("name").Do(() =>
        {
            before = Caret();
            Assert.NotEqual(0, before.Item2);
        }).Key(Keys.kbF9).Do(() =>
        {
            Assert.Same(r.H.Editor, r.H.Window());
            Assert.Equal(before, Caret());
            r.SetCell(16, 32);
            r.Present();
            Assert.Equal(before, Caret());
        }).Alt('X').Run();

        (int, ushort) Caret()
        {
            TView focus = r.H.App;
            while (focus is TGroup { current: { } child }) focus = child;
            TPoint at = focus.MakeGlobal(focus.cursor);
            output.WriteLine($"{focus.GetType().Name} {at.x},{at.y} type {r.Driver.GetCursorType()}");
            return (at.y * 1000, r.Driver.GetCursorType());
        }
    }

    // ── States of the picture ────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void An_answer_after_the_preview_closed_reaches_nothing()
    {
        using var r = new Rig();
        r.Driver.PreviewGridForTesting = _ => new PreviewGridDecision(null, PreviewGridState.Pending, SdlThemeGridResolver.PendingProblem, "base");
        r.H.Key(Keys.kbF9)
            .Do(() =>
            {
                r.Present();
                Assert.Equal("pending", r.View.Diagnostics!.GridState);
            })
            .Key(Keys.kbF8)
            .Do(() =>
            {
                Assert.Null(r.H.App.Live.Window);
                r.Driver.GridAnsweredForTesting();
                r.Present();
                Assert.Empty(r.Driver.EmbeddedFrames);
            })
            .Key(Keys.kbF9)
            .Do(() =>
            {
                r.Present();
                Assert.Single(r.Driver.EmbeddedFrames);
            })
            .Alt('X').Run();
    }

    [Fact]
    public void An_invalid_edit_keeps_the_picture_and_undo_and_redo_show_theirs()
    {
        using var r = new Rig();
        StyledTheme? opened = null, red = null;
        r.H.Key(Keys.kbF9).Do(() =>
        {
            StyledThemeDocument document = r.H.Editor.Session.Document;
            r.Present();
            opened = r.Frame.Content.Theme;
            Set("#C00000");
            red = r.Frame.Content.Theme;
            Assert.NotEqual(opened, red);

            // The document refuses it; what is shown is the last valid state, and the history has no step of it.
            int depth = document.UndoDepth;
            Assert.False(document.SetProperty("typography.uiFont", StyledThemeValue.FromFonts(["missing.ttf"]), out string? error));
            Assert.NotNull(error);
            Changed();
            Assert.Equal(depth, document.UndoDepth);
            Assert.Equal(red, r.Frame.Content.Theme);

            document.Undo();
            Changed();
            Assert.Equal(opened, r.Frame.Content.Theme);
            document.Redo();
            Changed();
            Assert.Equal(red, r.Frame.Content.Theme);
            document.Undo();
            Changed();

            void Set(string colour)
            {
                Assert.True(document.SetColor("colors.accent", colour));
                Changed();
            }

            void Changed()
            {
                r.H.Editor.DocumentChanged();
                r.Present();
            }
        }).Alt('X').Run();
    }

    // ── What the diagnostics claim ───────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_report_is_not_current_for_a_theme_set_after_it()
    {
        using var r = new Rig();
        r.H.Key(Keys.kbF9).Do(() =>
        {
            r.Present();
            r.Drawn();
            Assert.True(r.View.Diagnostics!.IsCurrent);
            StyledThemeDocument document = r.H.Editor.Session.Document;
            Assert.True(document.SetColor("colors.accent", "#C00000"));
            r.View.Theme = document.CreateSnapshot(); // no frame since
            Assert.False(r.View.Diagnostics!.IsCurrent);
            r.Present();
            Assert.False(r.View.Diagnostics!.IsCurrent);
            r.Drawn();
            Assert.True(r.View.Diagnostics!.IsCurrent);
            document.Undo();
            r.H.Editor.DocumentChanged();
        }).Alt('X').Run();
    }

    [Fact]
    public void An_idle_description_of_an_unchanged_preview_costs_little()
    {
        using var r = new Rig();
        r.H.Key(Keys.kbCtrlF).Type("typography.cellGrid").Key(Keys.kbEnter).Key(Keys.kbF9).Do(() =>
        {
            r.Present();
            r.Drawn();
            var live = r.H.App.Live;
            for (int i = 0; i < 2000; i++) live.Describe(); // tiered JIT
            long start = GC.GetAllocatedBytesForCurrentThread();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 1000; i++) live.Describe();
            double micros = clock.Elapsed.TotalMilliseconds;
            long bytes = (GC.GetAllocatedBytesForCurrentThread() - start) / 1000;
            output.WriteLine($"describe: {bytes} B, {micros:0.0} us, key {r.H.Editor.Current?.Key}, note {live.Window!.NoteText}");
            Assert.True(bytes < 4096, $"{bytes} B in one idle description");
        }).Alt('X').Run();
    }
}
