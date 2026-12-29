using TSharpVision.Constants;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Rendering.Fonts;
using Xunit.Abstractions;
using static TSharpVision.Drivers.SDL.Tests.Unicode.UnicodeTestText;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-8b-2 smoke on the real GPU (opt-in <see cref="NativeGpuFactAttribute"/>): themes with
/// bundled font files (the two fixture themes; TV20-R3d: the Atari ones too while they are there) over a menu bar, a status line and a settings dialog, at density 1 and 2. Set
/// <c>TSV_STYLED_CAPTURE_DIR</c> to save <c>{backend}-e8b2-{state}-{theme}-{density}x.png</c>.
/// </summary>
[Collection("SDL initialization")]
public sealed class AtariThemesE8b2NativeTests
{
    private const ushort Columns = 96, Rows = 30; // a capture holds at most 16 MiB: this fits at density 2
    private const string Czech = "Příliš žluťoučký kůň";
    private const string Accented = "ÁČĎÉĚÍŇÓŘŠŤÚŮÝŽ";

    private readonly ITestOutputHelper _output;

    public AtariThemesE8b2NativeTests(ITestOutputHelper output) => _output = output;

    private static (string Id, string Font, StyledTheme Theme)[] Bundled() =>
    [
        (PackagedThemes.LinedId, PackagedThemes.LinedFont, PackagedThemes.Lined),
        (PackagedThemes.ComputerId, PackagedThemes.ComputerFont, PackagedThemes.Computer),
        .. AtariAssets.Among("atari-st-gem", "atari-8").Select(id =>
            (id, id == "atari-8" ? "atarcc__.ttf" : "SF Atarian System.ttf", PackagedThemes.Get(id))),
    ];

    [NativeGpuFact]
    public void The_bundled_fonts_draw_a_menu_a_status_line_and_a_settings_dialog_at_1x_and_2x()
    {
        foreach (float density in new[] { 1f, 2f })
        {
            using var session = NativeThemeSession.Open();
            SDLGpuRenderer r = session.Renderer;
            if (density != 1f) r.RequestPixelDensity(density);
            using var scene = new ModernDialogScene(Columns, Rows);
            (TListBox list, TRadioButtons standard) = Settings(scene);

            r.StyledTheme = StyledTheme.Light;
            GpuFrameCapture modern = session.Capture(scene, styled: true);
            (int Width, int Height) cell = (r.CellWidth, r.CellHeight);
            GpuFrameCapture classic = session.Capture(scene, styled: false);

            States("settings");
            scene.Dialog.SetCurrent(standard, TView.selectMode.normalSelect);
            scene.App.Redraw();
            States("settings-radio-focus");
            scene.Dialog.SetCurrent(list, TView.selectMode.normalSelect);
            list.FocusItem(2);
            scene.App.Redraw();
            States("settings-list-focus");
            scene.OpenFileMenu();
            States("menu");

            // Back to Modern and Classic, on a scene as it was: no residue of the bundled fonts.
            using var again = new ModernDialogScene(Columns, Rows);
            Settings(again);
            r.StyledTheme = StyledTheme.Light;
            Assert.Equal(modern.Rgba, session.Capture(again, styled: true).Rgba);
            Assert.Equal(classic.Rgba, session.Capture(again, styled: false).Rgba);

            void States(string state)
            {
                foreach ((string id, string font, StyledTheme theme) in Bundled())
                {
                    r.StyledTheme = theme;
                    GpuFrameCapture frame = session.Capture(scene, styled: true);
                    Assert.True(frame.Styled, r.StyledUnavailableReason ?? "not styled");
                    Assert.Null(r.UiFontFallbackReason);
                    Assert.Equal(Path.Combine(PackagedThemes.FolderOf(id), font), r.UiTextForTesting!.RegularPath);
                    Assert.Equal(cell, (r.CellWidth, r.CellHeight)); // the grid is never the theme's
                    Assert.Equal((modern.Width, modern.Height), (frame.Width, frame.Height));
                    Assert.NotEqual(modern.Rgba, frame.Rgba);
                    Save(frame, $"{state}-{id}", density);
                }
            }
        }
    }

    [NativeGpuFact]
    public void A_bundled_face_fits_the_cells_and_never_draws_a_wrong_or_clipped_glyph()
    {
        foreach (float density in new[] { 1f, 2f })
        {
            using var session = NativeThemeSession.Open();
            SDLGpuRenderer r = session.Renderer;
            if (density != 1f) r.RequestPixelDensity(density);
            using var scene = new ModernDialogScene(Columns, Rows);
            Settings(scene);
            IReadOnlyList<SdlFallbackFont> chain = SdlFallbackFontChain.Resolve();

            foreach ((string id, _, StyledTheme theme) in Bundled())
            {
                r.StyledTheme = theme;
                session.Capture(scene, styled: true);
                SdlUiTextRasterizer text = r.UiTextForTesting!;
                Assert.InRange(text.TextLineHeight, 1, r.CellHeight);

                // F1: no caption is wider than the cells Turbo Vision gave it.
                foreach (string caption in new[] { "Preferences", "Show line numbers", "System default", "Video standard", "Alt+X Exit" })
                {
                    StyledTextRaster run = text.RasterizeText(caption, StyledFontWeight.Regular, caption.Length * r.CellWidth, -1, 0)!;
                    Assert.False(run.Ellipsized, $"{id} {density}x: '{caption}' is cut");
                    StyledTextRaster title = text.RasterizeText(caption, StyledFontWeight.Title, caption.Length * r.CellWidth, -1, 0)!;
                    Assert.False(title.Ellipsized, $"{id} {density}x: title '{caption}' is cut");
                }

                // F4: the line box holds the fallback's accents whole.
                string cellFont = SdlFontLocator.ProbeFontPath()!;
                using var unclipped = new SdlUiTextRasterizer(cellFont, null, cellFont, text.PointSize, r.CellHeight * 2, chain, StyledTextRendering.Crisp);
                foreach (char letter in Accented)
                {
                    int drawn = InkRows(text.RasterizeText(letter.ToString(), StyledFontWeight.Regular, 0, -1, 0)!);
                    int whole = InkRows(unclipped.RasterizeText(letter.ToString(), StyledFontWeight.Regular, 0, -1, 0)!);
                    Assert.True(drawn >= whole, $"{id} {density}x: '{letter}' has {drawn} of {whole} rows");
                }

                // F3: cut text ends in a real ellipsis, the fallback's when the face has none.
                StyledTextRaster cut = text.RasterizeText("Wide caption", StyledFontWeight.Regular, 4 * r.CellWidth, -1, 0)!;
                StyledTextRaster ellipsis = text.RasterizeText("…", StyledFontWeight.Regular, 0, -1, 0)!;
                Assert.True(cut.Ellipsized);
                for (int y = 0; y < cut.Height; y++)
                    for (int x = 0; x < ellipsis.Width; x++)
                        Assert.Equal(Alpha(ellipsis, x, y), Alpha(cut, cut.Width - ellipsis.Width + x, y));

                // F2: a computer font's U+00A0 is an inverse "J"; as an unadapted face it would be drawn.
                StyledTextRaster? blank = text.RasterizeText(" ", StyledFontWeight.Regular, 0, -1, 0);
                Assert.True(blank == null || InkRows(blank) == 0, $"{id}: U+00A0 has ink");
                if (id is PackagedThemes.ComputerId or "atari-8")
                {
                    using var raw = new SdlUiTextRasterizer(theme.Typography.RegularPath, null, cellFont, text.PointSize, r.CellHeight, chain);
                    Assert.True(InkRows(raw.RasterizeText(" ", StyledFontWeight.Regular, 0, -1, 0)!) > 0);
                }
                _output.WriteLine($"{id} {density}x: cell {r.CellWidth}x{r.CellHeight}, {text.PointSize} pt, line {text.TextLineHeight}, baseline {text.TextBaseline}, "
                    + $"17 chars = {text.RasterizeText("Show line numbers", StyledFontWeight.Regular, 0, -1, 0)!.Width} px, '{Czech}' = {text.RasterizeText(Czech, StyledFontWeight.Regular, 0, -1, 0)!.Width} px");
            }
        }
    }

    [NativeGpuTheory]
    [InlineData("fixture-computer", "fixture-lined")]
    [AtariInlineData("atari-8", "atari-st-gem")]
    public void Apply_reload_and_back_to_modern_switch_the_bundled_fonts(string computer, string lined)
    {
        using var files = new ThemeTestFiles();
        string linedFolder = files.Install(lined);
        string computerFolder = files.Install(computer);
        using var session = NativeThemeSession.Open();
        SDLGpuRenderer r = session.Renderer;
        using var scene = new ModernDialogScene(Columns, Rows);
        Settings(scene);
        var manager = new StyledThemeManager(new RendererTarget(r), files.Root);

        Assert.True(manager.Apply("modern-light").Success);
        GpuFrameCapture modern = session.Capture(scene, styled: true);
        string system = r.UiTextForTesting!.RegularPath;

        Assert.True(manager.Apply(lined).Success);
        GpuFrameCapture st = session.Capture(scene, styled: true);
        Assert.Equal(Path.Combine(linedFolder, PackagedThemes.FontOf(lined)), r.UiTextForTesting!.RegularPath);

        Assert.True(manager.Apply(computer).Success);
        session.Capture(scene, styled: true);
        Assert.Equal(Path.Combine(computerFolder, PackagedThemes.FontOf(computer)), r.UiTextForTesting!.RegularPath);

        Assert.True(manager.Apply(lined).Success);
        Assert.Equal(st.Rgba, session.Capture(scene, styled: true).Rgba);
        int rebuilds = r.UiTypographyRebuilds;
        Assert.True(manager.ReloadActive().Success); // unchanged: no font work
        Assert.Equal(st.Rgba, session.Capture(scene, styled: true).Rgba);
        Assert.Equal(rebuilds, r.UiTypographyRebuilds);

        // An edited reference arrives on Reload.
        string file = Path.Combine(linedFolder, StyledThemeLoader.FileName);
        File.Copy(Path.Combine(computerFolder, PackagedThemes.FontOf(computer)), Path.Combine(linedFolder, "other.ttf"));
        File.WriteAllText(file, File.ReadAllText(file).Replace(PackagedThemes.FontOf(lined), "other.ttf"));
        Assert.True(manager.ReloadActive().Success);
        Assert.NotEqual(st.Rgba, session.Capture(scene, styled: true).Rgba);
        Assert.Equal(Path.Combine(linedFolder, "other.ttf"), r.UiTextForTesting!.RegularPath);

        Assert.True(manager.Apply("modern-light").Success);
        Assert.Equal(modern.Rgba, session.Capture(scene, styled: true).Rgba);
        Assert.Equal(system, r.UiTextForTesting!.RegularPath);
    }

    [NativeGpuTheory]
    [InlineData("fixture-computer")]
    [AtariInlineData("atari-8")]
    public void Cell_content_reads_in_the_themes_palette_and_explicit_rgb_is_kept(string computer)
    {
        StyledTheme theme = PackagedThemes.Get(computer);
        using (var session = NativeThemeSession.Open())
        using (var scene = new ModernDialogScene(Columns, Rows))
        {
            var window = new TWindow(new TRect(4, 2, 50, 16), "Colours", 1);
            window.Insert(new RgbPatch(new TRect(2, 2, 12, 6)));
            scene.App.DeskTop!.Insert(window);
            scene.App.Redraw();
            session.Renderer.StyledTheme = theme;
            GpuFrameCapture frame = session.Capture(scene, styled: true);
            int exact = 0;
            for (int i = 0; i < frame.Rgba.Length; i += 4)
                if (frame.Rgba[i] == 0xC0 && frame.Rgba[i + 1] == 0x12 && frame.Rgba[i + 2] == 0x7A) exact++;
            Assert.Equal(10 * 4 * session.Renderer.CellWidth * session.Renderer.CellHeight, exact);
        }

        foreach (float density in new[] { 1f, 2f })
        {
            using var session = NativeThemeSession.Open();
            if (density != 1f) session.Renderer.RequestPixelDensity(density);
            using var scene = new VisualClosureE6bScene();
            foreach ((string state, Func<TView> view) in new (string, Func<TView>)[]
            {
                ("help", scene.HelpWindow),
                ("outline", () => VisualClosureE6bScene.OutlineWindow(out _)),
                ("table", () => VisualClosureE6bScene.TableWindow(out _)),
            })
            {
                scene.Show(view());
                scene.Settle();
                GpuFrameCapture frame = ControlsE6aNativeCaptureTests.Capture(session, scene.Screen, scene.Caret(), theme, scene.Capture());
                Assert.True(frame.Styled);
                Save(frame, $"{state}-{theme.Id}", density);
            }
        }
    }

    // A settings dialog as an application would build it, of stock controls only.
    private static (TListBox List, TRadioButtons Standard) Settings(ModernDialogScene scene)
    {
        var log = new TWindow(new TRect(1, 1, 34, 13), "System log", 1);
        log.Insert(new TStaticText(new TRect(2, 2, 30, 5), "Ready.\nAudio: 44100 Hz\nInput: keyboard"));
        scene.App.DeskTop!.Insert(log);

        var dialog = new TDialog(new TRect(14, 2, 86, 27), "Video, audio and controls");
        var standard = new TRadioButtons(new TRect(3, 3, 31, 6),
            new TSItem("~P~AL, 50 Hz", new TSItem("~N~TSC, 60 Hz", new TSItem("S~y~stem default", null))));
        dialog.Insert(standard);
        dialog.Insert(new TLabel(new TRect(3, 2, 22, 3), "~V~ideo standard", standard));
        var options = new TCheckBoxes(new TRect(35, 3, 69, 7),
            new TSItem("~S~canlines", new TSItem("Show line ~n~umbers", new TSItem("~F~ull screen", new TSItem(Czech, null)))));
        options.value = 0b0101;
        dialog.Insert(options);
        dialog.Insert(new TLabel(new TRect(35, 2, 50, 3), "~O~ptions", options));
        var rate = new TInputLine(new TRect(17, 8, 31, 9), 16) { Data = "44100" };
        dialog.Insert(rate);
        dialog.Insert(new TLabel(new TRect(3, 8, 16, 9), "Sample ~r~ate", rate));
        var volume = new TInputLine(new TRect(17, 10, 31, 11), 16) { Data = "80 %" };
        dialog.Insert(volume);
        dialog.Insert(new TLabel(new TRect(3, 10, 16, 11), "Vo~l~ume", volume));
        var bar = new TScrollBar(new TRect(66, 10, 67, 16));
        dialog.Insert(bar);
        var list = new TListBox(new TRect(35, 10, 66, 16), 1, bar);
        var devices = new TStringCollection();
        foreach (string device in new[] { "Gamepad 1", "Joystick, port 1", "Joystick, port 2", "Keyboard", "Mouse", "Paddles", "Trackball" })
            devices.Insert(device);
        list.NewList(devices);
        dialog.Insert(list);
        dialog.Insert(new TLabel(new TRect(35, 9, 50, 10), "~C~ontrols", list));
        var unavailable = new TCheckBoxes(new TRect(3, 14, 31, 15), new TSItem("Stereo", null));
        unavailable.SetState(Views.sfDisabled, true);
        dialog.Insert(unavailable);
        dialog.Insert(new TButton(new TRect(3, 21, 17, 23), "~H~elp", Views.cmHelp, ButtonConstants.bfNormal));
        dialog.Insert(new TButton(new TRect(41, 21, 55, 23), "O~K~", Views.cmOK, ButtonConstants.bfDefault));
        dialog.Insert(new TButton(new TRect(56, 21, 70, 23), "Cancel", Views.cmCancel, ButtonConstants.bfNormal));
        dialog.SetCurrent(rate, TView.selectMode.normalSelect);
        scene.Dialog = dialog;
        scene.App.DeskTop.Insert(dialog);
        scene.App.Redraw();
        return (list, standard);
    }

    private static int InkRows(StyledTextRaster raster)
    {
        int rows = 0;
        for (int y = 0; y < raster.Height; y++)
        {
            bool ink = false;
            for (int x = 0; x < raster.Width && !ink; x++) ink = Alpha(raster, x, y) != 0;
            if (ink) rows++;
        }
        return rows;
    }

    private static byte Alpha(StyledTextRaster raster, int x, int y) => raster.Rgba[(y * raster.Width + x) * 4 + 3];

    private static void Save(GpuFrameCapture frame, string state, float density)
    {
        if (Environment.GetEnvironmentVariable("TSV_STYLED_CAPTURE_DIR") is not { Length: > 0 } directory) return;
        Directory.CreateDirectory(directory);
        SavePng(Path.Combine(directory, $"{frame.Backend}-e8b2-{state}-{density:0}x.png"), frame.Width, frame.Height, frame.Rgba);
    }

    private sealed class RendererTarget(SDLGpuRenderer renderer) : IStyledThemeTarget
    {
        public string? UnavailableReason => null;

        public void SetTheme(StyledTheme? theme)
        {
            if (theme != null) renderer.StyledTheme = theme;
        }
    }

    private sealed class RgbPatch(TRect bounds) : TView(bounds)
    {
        public override void Draw()
        {
            var colour = new TColorRGB(0xC0, 0x12, 0x7A);
            for (int y = 0; y < size.y; y++)
            {
                var buffer = new TDrawBuffer();
                buffer.moveChar(0, ' ', 0x1F, size.x, colour, colour);
                WriteLine(0, y, size.x, 1, buffer);
            }
        }
    }
}
