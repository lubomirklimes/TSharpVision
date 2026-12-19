using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Rendering.Fonts;
using TSharpVision.Drivers.SDL.Themes;
using TSharpVision.ThemeDesigner.Tests;
using Xunit.Abstractions;
using static TSharpVision.Drivers.SDL.Tests.Unicode.UnicodeTestText;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20-R1e.1 on the real GPU (opt-in <see cref="NativeGpuFactAttribute"/>): specimens of Czech, Slovak, Greek, math,
/// frames, blocks, shades, a directory tree, an editor and UI text with graphics, drawn with the project-authored
/// <see cref="PixelFontFixture"/> as TrueType and as TVF under each <c>typography.graphicGlyphs</c>. The fixture's
/// graphics are unlike the built-in ones, so a changed cell proves its source. Set <c>TSV_STYLED_CAPTURE_DIR</c> to save
/// <c>{backend}-r1e1-{name}-{density}x.png</c>.
/// </summary>
[Collection("SDL initialization")]
public sealed class GraphicGlyphsR1e1NativeTests
{
    private readonly ITestOutputHelper _output;

    public GraphicGlyphsR1e1NativeTests(ITestOutputHelper output) => _output = output;

    private sealed class Fonts : IDisposable
    {
        public readonly ThemeTestFiles Files = new();
        public readonly string Ttf, Tvf;

        public Fonts()
        {
            Ttf = Path.Combine(Files.Root, "pixel.ttf");
            Tvf = Path.Combine(Files.Root, "pixel.tvf");
            File.WriteAllBytes(Ttf, PixelFontFixture.TtfBytes());
            File.WriteAllBytes(Tvf, PixelFontFixture.TvfBytes());
        }

        public static StyledTheme Theme(string? font, StyledGraphicGlyphs graphics) => StyledTheme.Light with
        {
            CellFace = font == null ? null : new StyledCellFace(font),
            Typography = StyledTheme.Light.Typography with { GraphicGlyphs = graphics },
        };

        public void Dispose() => Files.Dispose();
    }

    [NativeGpuFact]
    public void Specimens_at_1x() => Specimens(1f);

    [NativeGpuFact]
    public void Specimens_at_2x() => Specimens(2f);

    private void Specimens(float density)
    {
        using var fonts = new Fonts();
        using var session = NativeThemeSession.Open();
        SDLGpuRenderer r = session.Renderer;
        if (density != 1f) r.RequestPixelDensity(density);
        using var scene = new GraphicGlyphsR1e1Scene();
        ScreenBuffer screen = scene.Root.Screen;

        GpuFrameCapture none = Take(Fonts.Theme(null, StyledGraphicGlyphs.FontPreferred), "none-fontPreferred");
        (int Width, int Height) cell = (r.CellWidth, r.CellHeight); // a density change applies with the first frame
        GpuFrameCapture noneBuiltIn = Take(Fonts.Theme(null, StyledGraphicGlyphs.BuiltIn), "none-builtIn");
        Assert.Equal(none.Rgba, noneBuiltIn.Rgba); // without a cell font the policy does nothing

        foreach ((string kind, string font) in new[] { ("ttf", fonts.Ttf), ("tvf", fonts.Tvf) })
        {
            int ui = r.UiTypographyRebuilds;
            GpuFrameCapture builtIn = Take(Fonts.Theme(font, StyledGraphicGlyphs.BuiltIn), $"{kind}-builtIn");
            IGpuGlyphSource builtInSource = r.CellSourceForTesting!;
            int builds = r.CellFaceBuilds;
            GpuFrameCapture preferred = Take(Fonts.Theme(font, StyledGraphicGlyphs.FontPreferred), $"{kind}-fontPreferred");
            Assert.Equal(builds + 1, r.CellFaceBuilds);
            Assert.NotSame(builtInSource, r.CellSourceForTesting);
            GpuFrameCapture only = Take(Fonts.Theme(font, StyledGraphicGlyphs.FontOnly), $"{kind}-fontOnly");
            GpuFrameCapture again = Take(Fonts.Theme(font, StyledGraphicGlyphs.BuiltIn), $"{kind}-builtIn-again");
            Assert.Equal(builds + 3, r.CellFaceBuilds);
            Assert.Equal(ui, r.UiTypographyRebuilds); // the policy never rebuilds UI text
            Assert.Equal(builtIn.Rgba, again.Rgba);   // no glyph of the other policy was kept

            // Built-in -> font preferred: only cells of graphics the font has; font preferred -> font only: only the
            // graphics it lacks. Ordinary characters, UI text, window chrome and backgrounds never change.
            int graphics = 0, missing = 0;
            for (uint y = 0; y < screen.Height; y++)
                for (uint x = 0; x < screen.Width; x++)
                {
                    char ch = screen.GetChar(x, y).Character;
                    bool has = PixelFontFixture.Graphics.Contains(ch);
                    bool lacks = CellGlyphRepertoire.IsGraphic(ch) && PixelFontFixture.Bitmap(ch) == null;
                    if (!SameCell(builtIn, preferred, (int)x, (int)y, cell))
                    {
                        Assert.True(has, $"{kind}: cell {x},{y} U+{(int)ch:X4} changed with fontPreferred");
                        graphics++;
                    }
                    if (!SameCell(preferred, only, (int)x, (int)y, cell))
                    {
                        Assert.True(lacks, $"{kind}: cell {x},{y} U+{(int)ch:X4} changed with fontOnly");
                        missing++;
                    }
                }
            Assert.True(graphics > 100, $"{kind}: only {graphics} graphic cells changed");

            // UI text keeps its own font's graphics whatever the policy: the label and the button with graphics.
            foreach ((int x0, int y0, int x1, int y1) in GraphicGlyphsR1e1Scene.UiTextCells)
                for (int y = y0; y < y1; y++)
                    for (int x = x0; x < x1; x++)
                    {
                        Assert.True(SameCell(builtIn, preferred, x, y, cell), $"{kind}: UI text cell {x},{y} changed");
                        Assert.True(SameCell(preferred, only, x, y, cell), $"{kind}: UI text cell {x},{y} changed");
                    }
            Assert.True(missing >= 3, $"{kind}: only {missing} missing graphic cells changed");

            // Ordinary characters beyond Latin come from the font in either format.
            int ordinary = 0;
            for (uint y = 0; y < screen.Height; y++)
                for (uint x = 0; x < screen.Width; x++)
                {
                    char ch = screen.GetChar(x, y).Character;
                    if (ch <= '\u017F' || CellGlyphRepertoire.IsGraphic(ch) || PixelFontFixture.Bitmap(ch) == null) continue;
                    if (!SameCell(none, builtIn, (int)x, (int)y, cell)) ordinary++;
                }
            Assert.True(ordinary > 30, $"{kind}: only {ordinary} cells of Greek, math and signs came from the font");
            _output.WriteLine($"{kind} {density}x: cell {cell}, {graphics} graphic cells from the font, {missing} replaced, "
                + $"{ordinary} ordinary symbols from the font");
        }

        // TVF and TrueType alternate on the same policy: each comes back exactly.
        GpuFrameCapture ttf = Take(Fonts.Theme(fonts.Ttf, StyledGraphicGlyphs.FontPreferred), "switch-ttf");
        GpuFrameCapture tvf = Take(Fonts.Theme(fonts.Tvf, StyledGraphicGlyphs.FontPreferred), "switch-tvf");
        Assert.NotEqual(ttf.Rgba, tvf.Rgba);
        for (int i = 0; i < 3; i++)
        {
            Assert.Equal(ttf.Rgba, Take(Fonts.Theme(fonts.Ttf, StyledGraphicGlyphs.FontPreferred), null).Rgba);
            Assert.Equal(tvf.Rgba, Take(Fonts.Theme(fonts.Tvf, StyledGraphicGlyphs.FontPreferred), null).Rgba);
        }
        Assert.Equal(none.Rgba, Take(Fonts.Theme(null, StyledGraphicGlyphs.FontPreferred), null).Rgba);
        Assert.Null(r.CellSourceForTesting);

        GpuFrameCapture Take(StyledTheme theme, string? name)
        {
            r.StyledTheme = theme;
            GpuFrameCapture frame = session.Capture(scene.Root, styled: true);
            Assert.True(frame.Styled, r.StyledUnavailableReason ?? "not styled");
            Assert.Null(r.CellFontFallbackReason);
            if (name != null) Save(frame, name, density);
            return frame;
        }
    }

    [NativeGpuFact]
    public void A_reloaded_theme_with_another_policy_rebuilds_the_face_and_nothing_else()
    {
        using var fonts = new Fonts();
        string folder = fonts.Files.Theme("brand", ThemeTestFiles.Json("brand",
            extra: """ "typography": { "cellFont": "pixel.ttf", "graphicGlyphs": "builtIn" } """));
        File.Copy(fonts.Ttf, Path.Combine(folder, "pixel.ttf"));
        string json = Path.Combine(folder, "theme.json");

        using var session = NativeThemeSession.Open();
        SDLGpuRenderer r = session.Renderer;
        using var scene = new GraphicGlyphsR1e1Scene();
        GpuFrameCapture before = Show(Reload());
        int builds = r.CellFaceBuilds, ui = r.UiTypographyRebuilds;
        Assert.Equal(before.Rgba, Show(Reload()).Rgba); // an equal reload rebuilds nothing
        Assert.Equal(builds, r.CellFaceBuilds);

        File.WriteAllText(json, File.ReadAllText(json).Replace("\"builtIn\"", "\"fontPreferred\""));
        StyledTheme preferred = Reload();
        Assert.Equal(StyledGraphicGlyphs.FontPreferred, preferred.Typography.GraphicGlyphs);
        GpuFrameCapture after = Show(preferred);
        Assert.NotEqual(before.Rgba, after.Rgba);
        Assert.Equal(builds + 1, r.CellFaceBuilds);
        Assert.Equal(ui, r.UiTypographyRebuilds);
        Save(before, "reload-builtIn", 1f);
        Save(after, "reload-fontPreferred", 1f);

        StyledTheme Reload() => StyledThemeCatalog.Discover(fonts.Files.Root).Find("brand")!.Theme!;

        GpuFrameCapture Show(StyledTheme theme)
        {
            r.StyledTheme = theme;
            return session.Capture(scene.Root, styled: true);
        }
    }

    // The Theme Designer's F9 surface draws a candidate with the policy exactly as an application in that theme does.
    [NativeGpuFact]
    public void The_embedded_preview_follows_the_policy_like_the_screen()
    {
        const ushort columns = 160, rows = 48;
        using var fonts = new Fonts();
        using var scope = new ThemesDirectoryScope(Path.Combine(fonts.Files.Root, "staging"));
        string? style = Environment.GetEnvironmentVariable(SDLGpuOptions.StyleVariable);
        Environment.SetEnvironmentVariable(SDLGpuOptions.StyleVariable, "modern-light");
        IDriver? previous = TDisplay.driver;
        var driver = new SDLGpuDriver { ExtraWindowFlagsForTesting = SDL3.SDL.WindowFlags.Hidden };
        var shots = new Dictionary<string, (GpuFrameCapture Frame, GpuEmbeddedFrame Preview, long FontBuilds)>();
        var sources = new Dictionary<string, IGpuGlyphSource?>();
        try
        {
            driver.Initialize();
            driver.SetGridSize(columns, rows);
            SDLGpuRenderer renderer = driver.RendererForTesting!;
            string file = Path.Combine(fonts.Files.Theme(Path.Combine("themes", "brand"),
                ThemeTestFiles.Json("brand", "modern-dark", name: "Brand")), "theme.json");
            using (var h = new DesignerHarness(fonts.Files.Root, () => driver, file, columns, rows, driver))
            {
                E8b1Script.Select(h, "typography.cellFont");
                h.Key(Keys.kbF9);
                // The script runs later: names are fixed now.
                foreach ((string policy, string name) in new[] { ("builtIn", "builtIn"), ("fontPreferred", "fontPreferred"), ("builtIn", "builtIn-again") })
                {
                    h.Do(() =>
                    {
                        StyledThemeDocument document = h.Editor.Session.Document;
                        document.BeginEdit();
                        string reference = document.ImportFont(fonts.Tvf);
                        Assert.True(document.SetProperty("typography.cellFont", StyledThemeValue.FromFonts([reference]), out string? e1), e1);
                        Assert.True(document.SetProperty("typography.graphicGlyphs", StyledThemeValue.FromChoice(policy), out string? e2), e2);
                        h.App.Live.Window!.View.Theme = document.CreateSnapshot();
                        document.CancelEdit();
                        document.DiscardUnusedImports();
                    });
                    Take(h, name);
                }
                h.Key(Keys.kbF8);
                h.Alt('X').Run();
            }

            void Take(DesignerHarness h, string name)
            {
                Task<GpuFrameCapture>? pending = null;
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    h.Do(() =>
                    {
                        pending = renderer.RequestCaptureForTesting((uint)(renderer.CellWidth * columns),
                            (uint)(renderer.CellHeight * rows), TimeSpan.FromSeconds(10));
                        h.App.Redraw();
                    }, "request " + name);
                    h.Do(() =>
                    {
                        Assert.True(renderer.Completes(pending!), "capture timed out: " + name);
                        shots[name] = (pending.Result, driver.EmbeddedFrames.Single(), renderer.EmbeddedFontBuilds);
                        sources[name] = renderer.EmbeddedPipelineForTesting?.FaceSourceForTesting;
                        Assert.Null(h.App.Live.Window?.View.Problem);
                    }, "read " + name);
                }
            }
        }
        finally
        {
            TDisplay.driver = driver;
            driver.Shutdown();
            TDisplay.driver = previous;
            Environment.SetEnvironmentVariable(SDLGpuOptions.StyleVariable, style);
        }

        foreach ((string name, var shot) in shots) Save(shot.Frame, "preview-" + name, 1f);
        GpuEmbeddedContent builtIn = shots["builtIn"].Preview.Content, preferred = shots["fontPreferred"].Preview.Content;
        Assert.Equal(StyledGraphicGlyphs.BuiltIn, builtIn.Theme.Typography.GraphicGlyphs);
        Assert.Equal(StyledGraphicGlyphs.FontPreferred, preferred.Theme.Typography.GraphicGlyphs);
        Assert.Equal(shots["builtIn"].Frame.Rgba, shots["builtIn-again"].Frame.Rgba);
        int graphics = 0;
        for (uint y = 0; y < preferred.Cells.Height; y++)
            for (uint x = 0; x < preferred.Cells.Width; x++)
                if (PixelFontFixture.Graphics.Contains(preferred.Cells.GetChar(x, y).Character)) graphics++;
        _output.WriteLine($"preview: {graphics} cells hold graphics the font has (styled chrome may cover them)");
        // The surface's own cell font source carries the policy, and a new one is built for each policy.
        Assert.Equal(StyledGraphicGlyphs.BuiltIn, Assert.IsType<SdlTvfCellGlyphs>(sources["builtIn"]).Graphics);
        Assert.Equal(StyledGraphicGlyphs.FontPreferred, Assert.IsType<SdlTvfCellGlyphs>(sources["fontPreferred"]).Graphics);
        Assert.Equal(StyledGraphicGlyphs.BuiltIn, Assert.IsType<SdlTvfCellGlyphs>(sources["builtIn-again"]).Graphics);
        Assert.NotSame(sources["builtIn"], sources["fontPreferred"]);
        Assert.NotSame(sources["fontPreferred"], sources["builtIn-again"]);
        AssertLikeTheScreen(shots["fontPreferred"].Frame, shots["fontPreferred"].Preview, fonts.Tvf);
        AssertLikeTheScreen(shots["builtIn"].Frame, shots["builtIn"].Preview, fonts.Tvf);
    }

    // The surface is what the screen draws in that theme with the font as a file.
    private static void AssertLikeTheScreen(GpuFrameCapture frame, GpuEmbeddedFrame preview, string font)
    {
        GpuEmbeddedContent content = preview.Content;
        using var alone = NativeThemeSession.Open();
        alone.Renderer.SetCursor(content.CaretX, content.CaretY, content.CaretType);
        alone.Renderer.SetStyledHover(-1, -1);
        alone.Renderer.StyledEnabled = true;
        alone.Renderer.StyledTheme = content.Theme with { CellFace = new StyledCellFace(font) };
        alone.Renderer.SceneFrame = new Semantics.SemanticSnapshot(1, ScreenGeneration.Current, content.Scene.Scene,
            content.Scene.ShadowUnder.ToArray(), content.Scene.CoverUnder.ToArray());
        GpuFrameCapture whole = alone.CaptureCells(content.Cells, (uint)content.Columns, (uint)content.Rows);
        int cw = whole.Width / content.Columns, ch = whole.Height / content.Rows;
        foreach (Semantics.CellRect v in preview.Visible)
            for (int y = v.Y * ch; y < v.Bottom * ch; y++)
            {
                var shown = frame.Rgba.AsSpan((y * frame.Width + v.X * cw) * 4, v.Width * cw * 4);
                var expected = whole.Rgba.AsSpan(((y - preview.Y * ch) * whole.Width + (v.X - preview.X) * cw) * 4, v.Width * cw * 4);
                Assert.True(shown.SequenceEqual(expected), $"pixel row {y} differs from the screen in that theme");
            }
    }

    private static bool SameCell(GpuFrameCapture a, GpuFrameCapture b, int x, int y, (int Width, int Height) cell)
    {
        for (int row = y * cell.Height; row < (y + 1) * cell.Height; row++)
        {
            int at = (row * a.Width + x * cell.Width) * 4;
            if (!a.Rgba.AsSpan(at, cell.Width * 4).SequenceEqual(b.Rgba.AsSpan(at, cell.Width * 4))) return false;
        }
        return true;
    }

    private static void Save(GpuFrameCapture frame, string name, float density)
    {
        if (Environment.GetEnvironmentVariable("TSV_STYLED_CAPTURE_DIR") is not { Length: > 0 } directory) return;
        Directory.CreateDirectory(directory);
        SavePng(Path.Combine(directory, $"{frame.Backend}-r1e1-{name}-{density:0}x.png"), frame.Width, frame.Height, frame.Rgba);
    }
}

/// <summary>
/// TV20-R1e.1 specimens on 100x30: Czech, Slovak, Greek and math text, frames of every kind, blocks and shades, a
/// directory tree and graphics the fixture lacks, in a cell view and an editor; a label and a button with graphics in
/// their UI text.
/// </summary>
internal sealed class GraphicGlyphsR1e1Scene : IDisposable
{
    public const ushort Columns = 100, Rows = 30;

    public static readonly string[] Specimens =
    [
        "Příliš žluťoučký kůň úpěl ďábelské ódy. ÁČĎÉĚÍŇÓŘŠŤÚŮÝŽ",
        "Ľudovít Štúr: Ĺ ĺ Ľ ľ Ŕ ŕ ô ä · Žltá ďateľina",
        "ΑΒΓΔΘΛΞΠΣΦΨΩ αβγδεθλμπστφψω  µ ± × ÷ ° ² ³ ½",
        "∀x∈A: ∑ √x ≤ ∞, a≠b, a≈b, A∩B∪C, ∫ ≡ ≥ ∂ ∇ ∅ ∃",
        "€ £ ¥ ¢ ₧ ƒ  ← ↑ → ↓ ↔ ↕  ☺ ☻ ♥ ♦ ♣ ♠ • ◘ ○ ◙ ♪ ♫ ☼ � ",
        "┌──┬──┐ ╔══╦══╗ ░░▒▒▓▓██ ▀▀▄▄ ▌▐ ►◄▲▼",
        "│  │  │ ║  ║  ║ ░▒▓█▓▒░ ▄▀▄▀",
        "├──┼──┤ ╠══╬══╣ ╳ ╭─╮ ╰─╯",
        "└──┴──┘ ╚══╩══╝ ▓▓▓▓▓▓▓▓",
        "C:\\",
        "├── src",
        "│   ├── Program.cs",
        "│   └── Themes",
        "│       └── theme.json",
        "└── README.md",
    ];

    public readonly ModernDialogScene Root = new(Columns, Rows);

    /// <summary>Screen cells (x0, y0, x1, y1 exclusive) of the label and the button, whose text is UI text.</summary>
    public static readonly (int X0, int Y0, int X1, int Y1)[] UiTextCells = [(64, 4, 98, 5), (64, 6, 80, 8)];

    public GraphicGlyphsR1e1Scene()
    {
        TDeskTop desk = Root.App.DeskTop!;
        var samples = new TWindow(new TRect(0, 0, 62, 18), "Specimens", 1) { palette = (short)Views.wpBlueWindow };
        samples.Insert(new SampleView(new TRect(1, 1, 61, 17)));
        desk.Insert(samples);

        var editWindow = new TWindow(new TRect(0, 18, 62, 28), "Editor", 2);
        var editor = new TEditor(new TRect(1, 1, 61, 9), null, null, null, 4096);
        editWindow.Insert(editor);
        editor.InsertText(string.Join("\n",
            "// Kód: ┌─ box ─┐ ╔═ double ═╗",
            "int Σ = α + β; // ≤ 10 €",
            "░▒▓█ shading █▓▒░ ├─┤ ╠═╣",
            "Ťažký ľad, ďaleký kôň, Žlutý kůň"));
        editor.ScrollTo(0, 0);
        desk.Insert(editWindow);

        var dialog = new TDialog(new TRect(62, 0, 100, 14), "UI text");
        dialog.Insert(new TStaticText(new TRect(2, 2, 36, 3), "Cells: ┌─┐ │ ║ ░▒▓"));
        dialog.Insert(new TLabel(new TRect(2, 4, 36, 5), "~L~abel ─ ═ ►", null));
        dialog.Insert(new TButton(new TRect(2, 6, 18, 8), "O~K~ ►", Views.cmOK, ButtonConstants.bfDefault));
        desk.Insert(dialog);
        samples.Select();
        Root.App.Redraw();
    }

    public void Dispose() => Root.Dispose();

    private sealed class SampleView(TRect bounds) : TView(bounds)
    {
        public override void Draw()
        {
            for (int y = 0; y < size.y; y++)
            {
                var buffer = new TDrawBuffer();
                buffer.moveChar(0, ' ', (ushort)0x1E, size.x);
                if (y < Specimens.Length)
                {
                    string text = Specimens[y];
                    buffer.moveStr(1, text[..Math.Min(text.Length, size.x - 1)], (ushort)0x1E);
                }
                WriteLine(0, y, size.x, 1, buffer);
            }
        }
    }
}
