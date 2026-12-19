using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Semantics;
using TSharpVision.ThemeDesigner.Dialogs;
using TSharpVision.ThemeDesigner.Tests;
using TSharpVision.ThemeDesigner.Views;
using Tv = TSharpVision.Constants.Views;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-8c with the real designer, event loops and driver, device-free: the frames the driver would pin for the
/// embedded surface, and that nothing of them reaches the editor.
/// </summary>
[Collection("SDL initialization")]
public sealed class ThemeLivePreviewE8cTests
{
    private sealed class Rig : IDisposable
    {
        public readonly ThemeTestFiles Files = new();
        public readonly ThemesDirectoryScope Scope;
        public readonly SDLGpuDriver Driver;
        public readonly DesignerHarness H;
        public readonly string File;

        public Rig(string extra = "", ushort columns = 120, ushort rows = 37)
        {
            Scope = new ThemesDirectoryScope(Path.Combine(Files.Root, "staging"));
            Driver = ThemeDesignerE8aTests.AttachedDriver(columns, rows);
            File = Path.Combine(Files.Theme(Path.Combine("themes", "brand"), ThemeTestFiles.Json("brand", extra: extra)), "theme.json");
            H = new DesignerHarness(Files.Root, () => Driver, File, columns, rows, Driver);
            // A styled editor, as in production (without a renderer the driver keeps no theme of its own).
            Driver.SetStyledInputForTesting(null, StyledTheme.Light);
        }

        public GpuEmbeddedFrame Frame => Assert.Single(Driver.EmbeddedFrames);

        public StyledTheme Shown => Frame.Content.Theme;

        public TPoint OfNode(SemanticRole role)
        {
            GpuEmbeddedFrame frame = Frame;
            SemanticNode node = frame.Content.Scene.Nodes.ToArray().First(n => n.Role == role);
            return new TPoint(frame.X + node.Bounds.X + 2, frame.Y + node.Bounds.Y);
        }

        public void Dispose()
        {
            H.Dispose();
            Scope.Dispose();
            Files.Dispose();
        }
    }

    private static TScreenChar[] Screen() => TScreen.ScreenBuffer!.Data.ToArray();

    private static void AssertSameScreen(TScreenChar[] expected, TScreenChar[] actual)
    {
        uint width = TScreen.ScreenBuffer!.Width;
        for (int i = 0; i < expected.Length; i++)
            if (!expected[i].Equals(actual[i]))
                Assert.Fail($"cell {i % width},{i / width}: '{expected[i].Character}' {(byte)expected[i].Attr:X2} became "
                    + $"'{actual[i].Character}' {(byte)actual[i].Attr:X2}\n{Text(expected)}\n{Text(actual)}");
        Assert.Equal(expected.Length, actual.Length);

        string Text(TScreenChar[] cells) => string.Join('\n', cells.Chunk((int)width)
            .Select(row => string.Concat(row.Select(c => c.Character < ' ' ? ' ' : c.Character))));
    }

    [Fact]
    public void F9_shows_the_unsaved_state_and_follows_edit_undo_redo_reset_save_and_revert()
    {
        using var r = new Rig();
        string original = System.IO.File.ReadAllText(r.File);
        int step = 0;

        ThemeDesignerE8aTests.EditKey(r.H, "colors.panel", "#FF00FF").Key(Keys.kbEnter)
            .Key(Keys.kbF9)
            .Do(() =>
            {
                Assert.Equal(0xFF00FFFFu, r.Shown.Panel);
                Assert.Equal(original, System.IO.File.ReadAllText(r.File)); // never saved
                step = r.H.Editor.Session.Document.UndoDepth;
                Assert.Same(r.H.Editor, r.H.Window()); // editing goes on
                Assert.StartsWith("Unsaved", r.H.App.Live.Window!.StateText);
            })
            .Key(Keys.kbCtrlZ)
            .Do(() => Assert.Equal(StyledTheme.Light.Panel, r.Shown.Panel))
            .Key(Keys.kbCtrlY)
            .Do(() =>
            {
                Assert.Equal(0xFF00FFFFu, r.Shown.Panel);
                Assert.Equal(step, r.H.Editor.Session.Document.UndoDepth); // no step from the renderer
            })
            .Key(Keys.kbF4)
            .Do(() => Assert.Equal(StyledTheme.Light.Panel, r.Shown.Panel))
            .Key(Keys.kbCtrlZ)
            .Key(Keys.kbF2).ClickButton("OK")
            .Do(() =>
            {
                Assert.Contains("FF00FF", System.IO.File.ReadAllText(r.File));
                Assert.Equal("As saved", r.H.App.Live.Window!.StateText);
            });
        ThemeDesignerE8aTests.EditKey(r.H, "colors.panel", "#00FF00").Key(Keys.kbEnter)
            .Do(() => Assert.Equal(0x00FF00FFu, r.Shown.Panel))
            .Command(ThemeDesigner.Cmd.Revert).ClickButton("OK")
            .Do(() => Assert.Equal(0xFF00FFFFu, r.Shown.Panel))
            .Alt('X').Run();
    }

    [Theory]
    [InlineData(120, 37)] // beside the editor
    [InlineData(100, 30)] // over it
    [InlineData(80, 25)]
    public void A_hostile_preview_leaves_every_editor_cell_and_the_drivers_theme_alone(int columns, int rows)
    {
        using var r = new Rig(columns: (ushort)columns, rows: (ushort)rows);
        TScreenChar[] editor = [];
        string active = "";
        ushort[] commands = [];
        ushort[] watched = [Tv.cmZoom, Tv.cmClose, Tv.cmNext, Tv.cmCut, Tv.cmCopy, ThemeDesigner.Cmd.Save, ThemeDesigner.Cmd.Sample];
        E8b1Script.Select(r.H, "colors.accent")
            .Do(() =>
            {
                editor = Screen();
                active = ((IPresentationThemeService)r.Driver).ActiveThemeId;
                commands = watched.Where(TView.CommandEnabled).ToArray();
            })
            .Key(Keys.kbF9)
            .Do(() =>
            {
                Assert.Equal(active, ((IPresentationThemeService)r.Driver).ActiveThemeId);
                // Beside the editor nothing changes. Over it, the preview is the selected window, which cannot be zoomed.
                Assert.Equal(columns >= 120 ? commands : commands.Where(c => c != Tv.cmZoom), watched.Where(TView.CommandEnabled));
                TScreenChar[] withPreview = Screen();
                var document = r.H.Editor.Session.Document;
                document.BeginEdit();
                foreach (string key in Drivers.SDL.Themes.StyledThemeDocument.ColorKeys) document.SetColor(key, "#FF00FF");
                document.SetProperty("typography.sizeScale",
                    Drivers.SDL.Themes.StyledThemeValue.FromNumber(document.GetProperty("typography.sizeScale").Minimum!.Value), out _);
                Drivers.SDL.Themes.StyledThemeSnapshot hostile = document.CreateSnapshot();
                document.CancelEdit();
                r.H.App.Live.Window!.View.Theme = hostile;
                PixelGraphicsSynchronization.BeforePresent(r.H.App);

                Assert.Equal(0xFF00FFFFu, r.Shown.Text);
                AssertSameScreen(withPreview, Screen());
                Assert.Same(StyledTheme.Light, r.Driver.StyledTheme);
                Assert.Equal(active, ((IPresentationThemeService)r.Driver).ActiveThemeId);
                Assert.False(Directory.Exists(Path.Combine(r.Files.Root, "staging", "brand")));
                Assert.Empty(Directory.GetDirectories(r.H.Staging));
            })
            .Key(Keys.kbF8)
            .Do(() =>
            {
                Assert.Empty(r.Driver.EmbeddedFrames);
                AssertSameScreen(editor, Screen()); // the very same scene
                Assert.Equal(commands, watched.Where(TView.CommandEnabled));
            })
            .Alt('X').Run();
    }

    [Fact]
    public void A_picker_candidate_is_live_and_cancel_returns_to_the_committed_state()
    {
        using var r = new Rig();
        GpuEmbeddedContent? committed = null;
        string original = System.IO.File.ReadAllText(r.File);
        int steps = 0;
        E8b1Script.Select(r.H, "colors.accent").Key(Keys.kbF9)
            .Do(() =>
            {
                committed = r.Frame.Content;
                steps = r.H.Editor.Session.Document.UndoDepth;
            })
            .Key(Keys.kbEnter).Type("#FF0000")
            .Do(() =>
            {
                Assert.Equal(0xFF0000FFu, r.Shown.Accent);
                Assert.StartsWith("Candidate", r.H.App.Live.Window!.StateText);
                Assert.Equal(steps, r.H.Editor.Session.Document.UndoDepth);
                Assert.False(r.H.Editor.Session.IsDirty);

                // The picker is over the editor, so all of the preview stays in sight.
                var picker = (ColourDialog)r.H.Modal()!;
                Assert.True(picker.origin.x + picker.size.x <= r.H.App.Live.Window.origin.x);
                Assert.Equal(r.Frame.Content.Columns * r.Frame.Content.Rows, r.Frame.Visible.Sum(v => v.Width * v.Height));
            })
            .Key(Keys.kbEnd).Key(Keys.kbBack)
            .Do(() =>
            {
                Assert.StartsWith("STALE", r.H.App.Live.Window!.StateText);
                Assert.Equal(0xFF0000FFu, r.Shown.Accent); // the last valid candidate, and said so
            })
            .Key(Keys.kbEsc)
            .Do(() =>
            {
                GpuEmbeddedContent back = r.Frame.Content;
                Assert.Equal(committed!.Theme, back.Theme);
                Assert.Equal(committed.Cells.Data.ToArray(), back.Cells.Data.ToArray());
                Assert.Equal("As saved", r.H.App.Live.Window!.StateText);
                Assert.Equal(steps, r.H.Editor.Session.Document.UndoDepth);
                Assert.False(r.H.Editor.Session.IsDirty);
                Assert.Equal(original, System.IO.File.ReadAllText(r.File));
            })
            .Key(Keys.kbEnter).Type("#00AA00").Key(Keys.kbEnter)
            .Do(() =>
            {
                Assert.Equal(0x00AA00FFu, r.Shown.Accent);
                Assert.Equal(steps + 1, r.H.Editor.Session.Document.UndoDepth);
            })
            .Key(Keys.kbCtrlZ)
            .Do(() => Assert.Equal(StyledTheme.Light.Accent, r.Shown.Accent))
            .Alt('X').Run();
    }

    [Fact]
    public void A_bar_moves_the_candidate_and_the_editors_modal_does_not_change_the_samples_look()
    {
        using var r = new Rig();
        GpuEmbeddedContent? open = null;
        E8b1Script.Select(r.H, "colors.accent").Key(Keys.kbF9)
            .Do(() => open = r.Frame.Content)
            .Key(Keys.kbEnter)
            .Do(() =>
            {
                PixelGraphicsSynchronization.BeforePresent(r.H.App);
                // The minimize gadget follows the modal scope, and the picker's is not the sample's.
                Assert.Contains(r.Frame.Content.Scene.Scene.Parts, p => p.Role == SemanticRole.MinimizeButton);
            })
            .Click(() =>
            {
                var bar = ((ColourDialog)r.H.Modal()!).Bar(PickerField.Red)!;
                return bar.MakeGlobal(new TPoint(bar.size.x - 2, 0));
            })
            .Do(() =>
            {
                Assert.True(r.Shown.Accent >> 24 > 0xC0, $"{r.Shown.Accent:X8}");
                Assert.False(r.H.Editor.Session.IsDirty);
            })
            .Key(Keys.kbEsc)
            .Do(() => Assert.Equal(open!.Theme, r.Shown))
            .Alt('X').Run();
    }

    [Fact]
    public void Many_candidates_between_two_frames_publish_one()
    {
        using var r = new Rig();
        r.H.Key(Keys.kbF9)
            .Do(() =>
            {
                var session = r.H.Editor.Session;
                var row = ThemeDesigner.Editing.ThemeProperties.Rows.Single(p => p.Key == "colors.accent");
                GpuEmbeddedFrame before = r.Frame;
                for (int i = 1; i <= 64; i++) session.Try(row, new ThemeDesigner.Editing.ColourCandidate($"#{i:X2}0000"));
                Assert.Same(before, r.Frame); // a drag stores references; no frame yet
                PixelGraphicsSynchronization.BeforePresent(r.H.App);
                Assert.Equal(0x400000FFu, r.Shown.Accent);
                Assert.False(session.Document.CanUndo);
            })
            .Alt('X').Run();
    }

    [Fact]
    public void An_invalid_entry_is_shown_as_stale_never_as_the_edit()
    {
        using var r = new Rig();
        E8b1Script.Select(r.H, "metrics.windowRadius").Key(Keys.kbEnter).Key(Keys.kbF9).Type("9999")
            .Do(() =>
            {
                Assert.True(r.H.Editor.Session.HasErrors);
                Assert.StartsWith("STALE", r.H.App.Live.Window!.StateText);
                Assert.Equal(StyledTheme.Light.Metrics, r.Shown.Metrics);
            })
            .Key(Keys.kbEsc)
            .Do(() => Assert.DoesNotContain("STALE", r.H.App.Live.Window!.StateText))
            .Alt('X').Run();
    }

    [Theory]
    [InlineData(120, 37)]
    [InlineData(80, 25)]
    public void The_sample_is_an_application_in_miniature(int columns, int rows)
    {
        using var r = new Rig(columns: (ushort)columns, rows: (ushort)rows);
        r.H.Key(Keys.kbF9)
            .Do(() =>
            {
                SemanticSnapshot scene = r.Frame.Content.Scene;
                SemanticNode[] nodes = scene.Nodes.ToArray();
                foreach (SemanticRole role in new[]
                         {
                             SemanticRole.MenuBar, SemanticRole.Menu, SemanticRole.StatusLine, SemanticRole.Background,
                             SemanticRole.Dialog, SemanticRole.Window, SemanticRole.Label, SemanticRole.InputLine,
                             SemanticRole.CheckBoxGroup, SemanticRole.RadioGroup, SemanticRole.ListBox, SemanticRole.ScrollBar,
                             SemanticRole.Memo, SemanticRole.Button, SemanticRole.ProgressBar, SemanticRole.Indicator,
                             SemanticRole.HelpText, SemanticRole.Unknown, // the cell palette's content
                         })
                    Assert.Contains(nodes, n => n.Role == role && n.VisibleCount > 0);
                Assert.Contains(nodes, n => n.Role == SemanticRole.InputLine && (n.State & SemanticState.Enabled) == 0);
                Assert.Contains(nodes, n => n.Role == SemanticRole.Button && (n.State & SemanticState.Enabled) == 0);
                Assert.Contains(nodes, n => n.Role == SemanticRole.CheckBoxGroup && (n.State & SemanticState.Focused) != 0);
                Assert.Contains(scene.Scene.Parts, p => p.Role == SemanticRole.TextSelection);
                Assert.Contains(scene.Scene.Parts, p => p.Role == SemanticRole.MenuItem && (p.State & SemanticState.Current) != 0);
                Assert.Contains(scene.Scene.Parts, p => p.Role == SemanticRole.StatusItem && (p.State & SemanticState.Enabled) == 0);
            })
            .Alt('X').Run();
    }

    [Fact]
    public void The_visible_cells_are_the_ones_the_view_may_write()
    {
        using var r = new Rig(columns: 80, rows: 25); // over the editor, so that dialogs and menus cover it
        int compared = 0;
        r.H.Key(Keys.kbF9).Do(Compare)
            .Key(Keys.kbF1).Do(Compare).Key(Keys.kbEsc)          // a modal over it, with a shadow
            .Alt('P').Do(Compare).Key(Keys.kbEsc).Key(Keys.kbEsc) // a menu
            .Alt('X').Run();
        Assert.Equal(3, compared);

        void Compare()
        {
            PixelGraphicsSynchronization.BeforePresent(r.H.App);
            SemanticSnapshot main = SemanticCapture.BuilderFor(r.H.App).Capture(r.H.App, ScreenGeneration.Current);
            SemanticNode host = main.Nodes.ToArray().Single(n => n.TypeName == "StyledThemePreviewView");
            Assert.Equal(Cells(main.VisibleOf(host).ToArray()), Cells(r.Frame.Visible));
            compared++;

            static (int, int)[] Cells(CellRect[] rects) =>
            [
                .. rects.SelectMany(v => Enumerable.Range(v.Y, v.Height)
                    .SelectMany(y => Enumerable.Range(v.X, v.Width).Select(x => (y, x)))).Order(),
            ];
        }
    }

    [Fact]
    public void The_sample_takes_mouse_and_keys_and_they_stay_inside()
    {
        using var r = new Rig();
        GpuEmbeddedContent? before = null;
        bool dirty = true;
        r.H.Key(Keys.kbF9)
            .Do(() => { before = r.Frame.Content; dirty = r.H.Editor.Session.IsDirty; })
            .Click(() => r.OfNode(SemanticRole.CheckBoxGroup)) // toggles BASIC
            .Do(() =>
            {
                Assert.Same(r.H.App.Live.Window, r.H.Window());
                Assert.NotEqual(before!.Cells.Data.ToArray(), r.Frame.Content.Cells.Data.ToArray());
                before = r.Frame.Content;
            })
            .Click(() => r.OfNode(SemanticRole.InputLine))
            .Do(() => Assert.True(r.Frame.Content.CaretType != 0))
            .Type("zz")
            .Do(() =>
            {
                Assert.NotEqual(before!.Cells.Data.ToArray(), r.Frame.Content.Cells.Data.ToArray());
                Assert.Equal(dirty, r.H.Editor.Session.IsDirty);
            })
            .Click(() => r.OfNode(SemanticRole.Button)) // runs the button's own tracking loop
            .Do(() => Assert.NotNull(r.H.App.Live.Window))
            .Alt('M') // the sample's menu, in its own loop
            .Do(() => Assert.Equal(r.H.App.Live.Window, r.H.Window()))
            .Key(Keys.kbEsc).Key(Keys.kbEsc)
            .Key(Keys.kbF8)
            .Do(() => Assert.Null(r.H.App.Live.Window))
            .Alt('X').Run();
    }

    [Fact]
    public void Hover_is_the_surfaces_own()
    {
        using var r = new Rig();
        r.H.Key(Keys.kbF9)
            .Do(() =>
            {
                GpuEmbeddedFrame frame = r.Frame;
                SemanticPart face = frame.Content.Scene.Scene.Parts.First(p => p.Role == SemanticRole.ButtonFace);
                r.Driver.UpdateEmbeddedPointer(frame.X + face.Bounds.X, frame.Y + face.Bounds.Y);
                PixelGraphicsSynchronization.BeforePresent(r.H.App);
                Assert.Equal((face.Bounds.X, face.Bounds.Y), (r.Frame.Content.HoverX, r.Frame.Content.HoverY));
                r.Driver.UpdateEmbeddedPointer(-1, -1);
                PixelGraphicsSynchronization.BeforePresent(r.H.App);
                Assert.Equal((-1, -1), (r.Frame.Content.HoverX, r.Frame.Content.HoverY));
            })
            .Alt('X').Run();
    }

    [Fact]
    public void An_idle_pass_allocates_nothing_and_publishes_nothing()
    {
        using var r = new Rig();
        r.H.Key(Keys.kbF9)
            .Do(() =>
            {
                for (int i = 0; i < 200; i++) PixelGraphicsSynchronization.BeforePresent(r.H.App); // tiered JIT
                GpuEmbeddedFrame frame = r.Frame;
                long start = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 100; i++) PixelGraphicsSynchronization.BeforePresent(r.H.App);
                long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
                Assert.Same(frame, r.Frame);
                Assert.True(bytes < 100, $"{bytes} B in 100 idle passes");
            })
            .Alt('X').Run();
    }

    [Fact]
    public void A_covered_preview_keeps_its_surface_and_content_and_a_hidden_one_releases_it()
    {
        using var r = new Rig(columns: 100, rows: 30); // over the editor, which then covers all of it
        GpuEmbeddedContent? content = null;
        TGroup? composed = null;
        E8b1Script.Select(r.H, "colors.accent")
            .Key(Keys.kbF9)
            .Do(() =>
            {
                Present();
                content = r.Frame.Content;
                composed = r.H.App.Live.Window!.View.ContentForTesting;
                Assert.NotEmpty(r.Frame.Visible);
            });
        for (int i = 0; i < 3; i++)
        {
            r.H.Key(Keys.kbF6)
                .Do(() =>
                {
                    Present();
                    Assert.Same(r.H.Editor, r.H.Window());
                    Assert.Empty(r.Frame.Visible);          // nothing of it is composed over the editor
                    Assert.Same(content, r.Frame.Content);  // and nothing is drawn again
                })
                .Key(Keys.kbF6)
                .Do(() =>
                {
                    Present();
                    Assert.NotEmpty(r.Frame.Visible);
                    Assert.Same(content, r.Frame.Content);
                    Assert.Same(composed, r.H.App.Live.Window!.View.ContentForTesting);
                });
        }
        r.H.Key(Keys.kbF6)
            .Do(() =>
            {
                // An edit while it is covered is shown when it is in sight again.
                var document = r.H.Editor.Session.Document;
                document.SetColor("colors.panel", "#FF00FF");
                r.H.Editor.DocumentChanged();
                Present();
                Assert.Empty(r.Frame.Visible);
            })
            .Key(Keys.kbF6)
            .Do(() =>
            {
                Present();
                Assert.Equal(0xFF00FFFFu, r.Shown.Panel);
                r.H.App.Live.Window!.Hide();
                Present();
                Assert.Empty(r.Driver.EmbeddedFrames); // hidden is not covered
                r.H.App.Live.Window.Show();
            })
            .Key(Keys.kbF6).Key(Keys.kbF8) // closed while it is covered
            .Do(() =>
            {
                Present();
                Assert.Empty(r.Driver.EmbeddedFrames);
            })
            .Alt('X').Type("d").Run();

        void Present() => PixelGraphicsSynchronization.BeforePresent(r.H.App);
    }

    [Fact]
    public void Fifty_open_and_close_leave_no_surface_observer_or_command()
    {
        using var r = new Rig();
        int observers = -1;
        bool zoom = false;
        r.H.Do(() =>
        {
            observers = PixelGraphicsSynchronization.SceneObserverCount;
            zoom = TView.CommandEnabled(Tv.cmZoom);
        });
        for (int i = 0; i < 50; i++)
            r.H.Key(Keys.kbF9).Do(() => Assert.Single(r.Driver.EmbeddedFrames)).Key(Keys.kbF8);
        r.H.Do(() =>
            {
                Assert.Empty(r.Driver.EmbeddedFrames);
                Assert.Equal(observers, PixelGraphicsSynchronization.SceneObserverCount);
                Assert.Equal(zoom, TView.CommandEnabled(Tv.cmZoom));
                Assert.Empty(Directory.GetFiles(r.H.Staging, "*.hlp"));
            })
            .Alt('X').Run();
    }

    [Fact]
    public void Open_retargets_and_closing_the_theme_detaches()
    {
        using var r = new Rig(""" "colors": { "panel": "#FF00FF" } """);
        string other = Path.Combine(r.Files.Theme(Path.Combine("themes", "other"),
            ThemeTestFiles.Json("other", "modern-dark", name: "Other")), "theme.json");
        r.H.Key(Keys.kbF9)
            .Do(() => Assert.Equal(0xFF00FFFFu, r.Shown.Panel))
            .Do(() => r.H.App.OpenPath(other))
            .Do(() =>
            {
                Assert.Equal(StyledTheme.Dark.Panel, r.Shown.Panel);
                Assert.True(r.H.App.Live.IsDocked);
            })
            .Key(Keys.kbCtrlW)
            .Do(() =>
            {
                Assert.Null(r.H.App.Live.Window);
                Assert.Empty(r.Driver.EmbeddedFrames);
            })
            .Alt('X').Run();
    }

    [Fact]
    public void New_save_as_and_a_parent_change_refresh_the_preview()
    {
        using var r = new Rig(""" "colors": { "accent": "#123456" } """);
        r.H.Key(Keys.kbF9)
            .Do(() => Assert.Equal(StyledTheme.Light.Panel, r.Shown.Panel))
            .Command(ThemeDesigner.Cmd.ChangeParent)
            .Do(() => Assert.IsType<ParentDialog>(r.H.Modal()))
            .Key(Keys.kbDown).Key(Keys.kbEnter) // Modern Dark is the second choice
            .Do(() =>
            {
                Assert.Equal("modern-dark", r.H.Editor.Session.Document.BaseThemeId);
                Assert.Equal((StyledTheme.Dark.Panel, 0x123456FFu), (r.Shown.Panel, r.Shown.Accent));
            })
            .Command(ThemeDesigner.Cmd.SaveAs)
            .Do(() => ((SaveAsDialog)r.H.Modal()!).FolderInput.SetData(Path.Combine(r.Files.Root, "copies")))
            .Key(Keys.kbEnter)
            .Do(() =>
            {
                Assert.StartsWith(Path.Combine(r.Files.Root, "copies"), r.H.Editor.Session.Document.FilePath);
                Assert.Equal("As saved", r.H.App.Live.Window!.StateText);
                Assert.Equal(StyledTheme.Dark.Panel, r.Shown.Panel);
            })
            .Key(Keys.kbCtrlN).Type("fresh").Key(Keys.kbTab).Type("Fresh").Key(Keys.kbEnter)
            .Do(() =>
            {
                Assert.Equal("fresh", r.H.Editor.Session.Document.Id);
                Assert.Equal((StyledTheme.Light.Panel, StyledTheme.Light.Accent), (r.Shown.Panel, r.Shown.Accent));
                Assert.StartsWith("Unsaved", r.H.App.Live.Window!.StateText);
            })
            .Alt('X').Type("d").Run();
    }

    [Theory]
    [InlineData("colors.accent", "#FF3030")]
    [InlineData("cellPalette.blue", "#703090")]
    [InlineData("metrics.borderWidth", "max")]
    [InlineData("decoration.buttons", "bevel")]
    [InlineData("typography.uiFont", "cell")]
    public void The_live_theme_differs_from_the_saved_one_in_exactly_the_edit(string key, string value)
    {
        using var r = new Rig();
        r.H.Key(Keys.kbF9)
            .Do(() =>
            {
                var document = r.H.Editor.Session.Document;
                if (key.StartsWith("colors.", StringComparison.Ordinal) || key.StartsWith("cellPalette.", StringComparison.Ordinal))
                    Assert.True(document.SetColor(key, value));
                else
                {
                    Drivers.SDL.Themes.StyledThemeProperty property = document.GetProperty(key);
                    Drivers.SDL.Themes.StyledThemeValue edited = value switch
                    {
                        "max" => Drivers.SDL.Themes.StyledThemeValue.FromNumber(property.Maximum!.Value),
                        "cell" => Drivers.SDL.Themes.StyledThemeValue.FromFonts(["cell"]),
                        _ => Drivers.SDL.Themes.StyledThemeValue.FromChoice(value),
                    };
                    Assert.True(document.SetProperty(key, edited, out string? error), error);
                }
                r.H.Editor.DocumentChanged();
            })
            .Do(() =>
            {
                StyledTheme saved = StyledThemeCatalog.Discover(r.H.Themes).Find("brand")!.Theme!; // what Shift+F9 shows
                StyledTheme live = r.Shown;
                Assert.NotEqual(saved, live);
                StyledTheme rest = key switch
                {
                    "colors.accent" => live with { Accent = saved.Accent },
                    "cellPalette.blue" => live with { CellPalette = saved.CellPalette },
                    "metrics.borderWidth" => live with { Metrics = saved.Metrics },
                    "decoration.buttons" => live with { Decoration = saved.Decoration },
                    _ => live with { Typography = saved.Typography },
                };
                Assert.Equal(saved, rest);
            })
            .Alt('X').Type("d").Run();
    }

    [Fact]
    public void A_staged_font_and_logo_are_in_the_frame_before_any_save()
    {
        using var r = new Rig();
        byte[] png = ThemeTestFiles.Png(8, 8, 0xFF00FFFF);
        r.Files.WriteFile("downloads", "mark.png", png);
        string source = Directory.GetFiles(Path.Combine(PackagedThemes.Directory, "atari-8"), "*.ttf").Single();
        r.H.Key(Keys.kbF9)
            .Do(() =>
            {
                var session = r.H.Editor.Session;
                string font = session.Document.ImportFont(source);
                var row = ThemeDesigner.Editing.ThemeProperties.Rows.Single(p => p.Key == "typography.uiFont");
                Assert.Null(session.SetFonts(row, [font]));
                Assert.Null(session.SetLogo(session.Document.ImportLogo(Path.Combine(r.Files.Root, "downloads", "mark.png"))));
                r.H.Editor.DocumentChanged();
            })
            .Do(() =>
            {
                GpuEmbeddedContent content = r.Frame.Content;
                Assert.Equal(File.ReadAllBytes(source), content.Fonts[content.Theme.Typography.RegularPath!]);
                Assert.Equal(new StyledThemeImage(8, 8, StyledPngDecoder.Decode(png).Rgba), content.Theme.Logo!.Image);
                Assert.Equal(["theme.json"], Directory.GetFileSystemEntries(Path.GetDirectoryName(r.File)!).Select(p => Path.GetFileName(p)!));
            })
            .Alt('X').Type("d").Run(); // discard
    }
}
