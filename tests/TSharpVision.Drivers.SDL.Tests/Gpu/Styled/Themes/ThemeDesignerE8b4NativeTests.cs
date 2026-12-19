using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Semantics;
using TSharpVision.ThemeDesigner.Dialogs;
using TSharpVision.ThemeDesigner.Tests;
using TSharpVision.ThemeDesigner.Views;
using Xunit.Abstractions;
using static TSharpVision.Drivers.SDL.Tests.Unicode.UnicodeTestText;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-8b-4 on the real GPU (opt-in): a small smoke of the picker, the palette table and the editor's colour panel
/// in three looks, with the pixels of their swatches. Set <c>TSV_STYLED_CAPTURE_DIR</c> to save
/// <c>{backend}-e8b4-{look}-{state}-{columns}x{rows}-{density}x.png</c>.
/// </summary>
[Collection("SDL initialization")]
public sealed class ThemeDesignerE8b4NativeTests
{
    private const uint Opaque = 0x136A8A;

    private readonly ITestOutputHelper _output;

    public ThemeDesignerE8b4NativeTests(ITestOutputHelper output) => _output = output;

    private int _frames, _pixels;

    [NativeGpuFact]
    public void The_colour_screens_render_with_exact_swatches()
    {
        using var looks = new ThemeTestFiles(); // outlives the renderer, which holds the theme's font
        foreach (string id in PackagedThemes.ComputerIds) looks.Install(id);
        foreach ((float density, ushort columns, ushort rows) in new[] { (1f, (ushort)120, (ushort)37), (1f, (ushort)80, (ushort)25), (2f, (ushort)80, (ushort)25) })
        {
            using var native = NativeThemeSession.Open();
            if (density != 1f) native.Renderer.RequestPixelDensity(density);
            foreach (string look in (string[])["modern-light", "modern-dark", .. PackagedThemes.ComputerIds])
                Screens(native, looks, look, density, columns, rows);
        }
        _output.WriteLine($"frames {_frames}, exact pixels {_pixels}");
        Assert.Equal(3 * (2 + PackagedThemes.ComputerIds.Length) * 8, _frames);
    }

    private void Screens(NativeThemeSession native, ThemeTestFiles looks, string look, float density, ushort columns, ushort rows)
    {
        using var files = new ThemeTestFiles();
        using var scope = new ThemesDirectoryScope(looks.Root);
        SDLGpuDriver driver = ThemeDesignerE8aTests.AttachedDriver(columns, rows);
        Assert.True(((IPresentationThemeService)driver).Apply(look).Success);
        string folder = files.Theme(Path.Combine("themes", "brand"), ThemeTestFiles.Json("brand", extra:
            """ "colors": { "accent": "#136A8A", "link": "#FFFFF0", "text": "#000000" } """));
        using var h = new DesignerHarness(files.Root, () => driver, Path.Combine(folder, "theme.json"), columns, rows);
        int cell = 0;

        E8b1Script.Select(h, "colors.accent");
        Shot("row", frame =>
        {
            Swatch pick = DesignerHarness.Find<Swatch>(h.Editor).Single(s => s.Clicked != null);
            Pixel(frame, pick.MakeGlobal(new TPoint(pick.size.x - 1, 0)), new TColorRGB(Opaque));
        });
        h.Key(Keys.kbEnter);
        Shot("picker", frame =>
        {
            var picker = (ColourDialog)h.Modal()!;
            ColourPreview preview = DesignerHarness.Find<ColourPreview>(picker)[0];
            Pixel(frame, preview.MakeGlobal(new TPoint(3, 1)), new TColorRGB(Opaque));
            ChannelBar green = picker.Bar(PickerField.Green)!;
            int column = green.ValueAt(5) == 0x6A ? 6 : 5; // not the marked cell
            Pixel(frame, green.MakeGlobal(new TPoint(column, 0)),
                new TColorRGB(0x13, (byte)green.ValueAt(column), 0x8A));
        });
        h.Key(Keys.kbTab, 2); // the red bar, focused
        Shot("picker-bar");
        h.Key(Keys.kbEsc);
        E8b1Script.Select(h, "colors.focusRing").Key(Keys.kbEnter).Type("#FF000080");
        Shot("picker-alpha", frame =>
        {
            ColourPreview preview = DesignerHarness.Find<ColourPreview>(h.Modal()!)[0];
            int x = preview.size.x - 1;
            Pixel(frame, preview.MakeGlobal(new TPoint(x, 1)), Colours.Over("#FF000080", Colours.Checker(x, 1)));
            Pixel(frame, preview.MakeGlobal(new TPoint(x, 2)),
                Colours.Shown("#FF000080", h.Editor.Session.Backdrop("colors.focusRing"))!.Value);
        });
        h.Key(Keys.kbEsc);
        E8b1Script.Select(h, "colors.link").Key(Keys.kbEnter);
        Shot("picker-low", frame =>
        {
            var picker = (ColourDialog)h.Modal()!;
            Assert.Equal(new TColorRGB(0xFFFFF0u), picker.SampleAfter.Ink);
            Pixel(frame, picker.SampleAfter.MakeGlobal(new TPoint(picker.SampleAfter.size.x - 1, 0)), picker.SampleAfter.Paper!.Value);
        });
        h.Key(Keys.kbEsc);
        E8b1Script.Select(h, "cellPalette.blue").Key(Keys.kbEnter).Type("#11223380");
        Shot("picker-invalid");
        h.Key(Keys.kbEsc);
        E8b1Script.Select(h, "colors.text").Key(Keys.kbEnter);
        Shot("picker-high"); // black on the light parent
        h.Key(Keys.kbEsc).Key(Keys.kbF7);
        Shot("palette", frame =>
        {
            var table = (PaletteDialog)h.Modal()!;
            string[] keys = [.. ThemeDesigner.Editing.ThemeProperties.Rows.Where(r => r.IsCell).Select(r => r.Key)];
            for (cell = 0; cell < keys.Length; cell++)
            {
                TPoint at = table.Grid.SwatchOf(cell);
                Pixel(frame, table.Grid.MakeGlobal(at), Colours.Shown(h.Editor.Session.Document.GetColor(keys[cell]), null)!.Value);
            }
        });
        h.Key(Keys.kbEsc).Alt('X').Run();
        Assert.Equal(16, cell);

        void Shot(string state, Action<GpuFrameCapture>? check = null) => h.Do(() =>
        {
            GpuFrameCapture frame = Capture(native, h, driver.Themes.ActiveTheme!);
            _frames++;
            if (Environment.GetEnvironmentVariable("TSV_STYLED_CAPTURE_DIR") is { Length: > 0 } directory)
            {
                Directory.CreateDirectory(directory);
                SavePng(Path.Combine(directory, $"{frame.Backend}-e8b4-{look}-{state}-{columns}x{rows}-{density:0}x.png"),
                    frame.Width, frame.Height, frame.Rgba);
            }
            check?.Invoke(frame);
        }, state);

        void Pixel(GpuFrameCapture frame, TPoint at, TColorRGB expected)
        {
            int width = (int)frame.Width / columns, height = (int)frame.Height / rows;
            int offset = ((at.y * height + height / 2) * (int)frame.Width + at.x * width + width / 2) * 4;
            var shown = new TColorRGB(frame.Rgba[offset], frame.Rgba[offset + 1], frame.Rgba[offset + 2]);
            Assert.True(shown == expected, $"{look} {columns}x{rows} {density}x at {at.x},{at.y}: {shown}, not {expected}");
            _pixels++;
        }
    }

    private static GpuFrameCapture Capture(NativeThemeSession native, DesignerHarness h, StyledTheme theme)
    {
        SDLGpuRenderer r = native.Renderer;
        ScreenBuffer screen = TScreen.ScreenBuffer!;
        uint columns = screen.Width, rows = screen.Height;
        var cells = new ScreenBuffer((ushort)columns, (ushort)rows);
        for (uint y = 0; y < rows; y++)
            for (uint x = 0; x < columns; x++) cells.SetChar(x, y, screen.GetChar(x, y));

        TView? focus = h.App.current;
        while (focus is TGroup { current: { } child }) focus = child;
        if (focus != null && (focus.state & Constants.Views.sfCursorVis) != 0 && (focus.state & Constants.Views.sfFocused) != 0)
        {
            TPoint caret = focus.MakeGlobal(focus.cursor);
            r.SetCursor(caret.x, caret.y, 20);
        }
        else r.SetCursor(-1, -1, 0);
        r.StyledEnabled = true;
        r.StyledTheme = theme;
        r.SetStyledHover(-1, -1);
        r.SceneFrame = SemanticCapture.BuilderFor(h.App).Capture(h.App, ScreenGeneration.Current);
        GpuFrameCapture capture = native.CaptureCells(cells, columns, rows);
        Assert.True(capture.Styled, r.StyledUnavailableReason ?? "not styled");
        return capture;
    }
}
