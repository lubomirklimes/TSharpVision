using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using Xunit.Abstractions;
using static TSharpVision.Drivers.SDL.Tests.Unicode.UnicodeTestText;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-2 on the real GPU (opt-in <see cref="NativeGpuFactAttribute"/>; <c>TSHARPVISION_SDLGPU_BACKEND=direct3d12|vulkan</c>):
/// the comparison matrix of Modern Light, Bevel fixture and the lined fixture over the same semantic view tree (the TV20d
/// dialog scene, 120x37): default dialog with overlapping windows, menu open, list scrolled and focused, and pressed /
/// hover with inactive windows. Set <c>TSV_STYLED_CAPTURE_DIR</c> to save <c>{backend}-e2-{scene}-{theme}.png</c>.
/// </summary>
[Collection("SDL initialization")]
public sealed class RetroThemeNativeTests
{
    private readonly ITestOutputHelper _output;
    public RetroThemeNativeTests(ITestOutputHelper output) => _output = output;

    internal static readonly (string Name, StyledTheme Theme)[] MatrixThemes =
        [("modern-light", StyledTheme.Light), ("fixture-bevel", PackagedThemes.Bevel), .. PackagedThemes.LinedIds.Select(id => (id, PackagedThemes.Get(id)))];

    private void Save(GpuFrameCapture c, string name)
    {
        string? dir = Environment.GetEnvironmentVariable("TSV_STYLED_CAPTURE_DIR");
        _output.WriteLine($"{name}: backend={c.Backend} styled={c.Styled} {c.Width}x{c.Height}");
        if (string.IsNullOrEmpty(dir)) return;
        Directory.CreateDirectory(dir);
        SavePng(Path.Combine(dir, $"{c.Backend}-e2-{name}.png"), c.Width, c.Height, c.Rgba);
    }

    [NativeGpuFact]
    public void Comparison_matrix_renders_every_family_distinctly_over_the_same_view_tree()
    {
        using var session = NativeThemeSession.Open();
        SDLGpuRenderer r = session.Renderer;
        var scenes = new (string Name, Action<ModernDialogScene> Setup)[]
        {
            ("default", _ => { }),
            ("menu", s => s.OpenFileMenu()),
            ("list", s =>
            {
                s.Dialog.SetCurrent(s.Fonts, TView.selectMode.normalSelect);
                s.Fonts.FocusItem(7);
                s.App.Redraw();
            }),
            ("pressed-hover", s =>
            {
                s.Ok.DrawState(true);
            }),
        };
        foreach ((string sceneName, Action<ModernDialogScene> setup) in scenes)
        {
            using var scene = new ModernDialogScene().Populate();
            setup(scene);
            var shots = new Dictionary<string, GpuFrameCapture>();
            if (sceneName == "pressed-hover")
            {
                TPoint cancel = scene.Cancel.MakeGlobal(new TPoint(4, 0));
                r.SetStyledHover(cancel.x, cancel.y);
            }
            foreach ((string name, StyledTheme theme) in MatrixThemes)
            {
                r.StyledTheme = theme;
                GpuFrameCapture cap = session.Capture(scene, styled: true);
                Assert.True(cap.Styled, r.StyledUnavailableReason ?? "not styled");
                shots[name] = cap;
                Save(cap, $"{sceneName}-{name}");
            }
            r.SetStyledHover(-1, -1);
            Assert.NotEqual(shots["modern-light"].Rgba, shots["fixture-bevel"].Rgba);
            foreach (string id in PackagedThemes.LinedIds)
            {
                Assert.NotEqual(shots["modern-light"].Rgba, shots[id].Rgba);
                Assert.NotEqual(shots["fixture-bevel"].Rgba, shots[id].Rgba);
            }
        }
        r.StyledEnabled = false;
    }

    /// <summary>
    /// The owner's switching script on one renderer: classic → modern-light → fixture-bevel → fixture-lined → modern-dark
    /// → external branding (the brand and the bevel child fixtures) → classic. Cells, the semantic scene and the UI state
    /// are untouched; each typography change rebuilds the UI fonts once; frames stay pinned to the theme submitted with
    /// them under rapid switching; modern-light and classic come back pixel-identical; a theme font that cannot open
    /// falls back to the system UI font without losing text.
    /// </summary>
    [NativeGpuTheory]
    [InlineData("fixture-lined")]
    [AtariInlineData("atari-st-gem")]
    public void Scripted_switching_keeps_cells_state_and_pixels_and_rebuilds_fonts_only_on_typography_changes(string lined)
    {
        StyledThemeCatalog catalog = StyledThemeCatalog.Discover(PackagedThemes.Directory);
        StyledTheme acme = catalog.Find("fixture-brand")!.Theme!, teal = catalog.Find("fixture-bevel-child")!.Theme!;
        using var scene = new ModernDialogScene().Populate();
        using var session = NativeThemeSession.Open();
        SDLGpuRenderer r = session.Renderer;

        string inputBefore = scene.Name.Data;
        TView? focusBefore = scene.Dialog.current;
        int listBefore = scene.Fonts.focused, topBefore = scene.Fonts.topItem;
        TView? firstBefore = scene.App.DeskTop!.First();
        TScreenChar[] cellsBefore = CellBytes(scene);
        Semantics.SemanticSnapshot snapshot = scene.Capture();

        GpuFrameCapture classicBefore = session.Capture(scene, styled: false);
        var frames = new List<(string Name, GpuFrameCapture Cap, int Rebuilds)>();
        foreach ((string name, StyledTheme? theme) in new (string, StyledTheme?)[]
                 {
                     ("modern-light", StyledTheme.Light), ("fixture-bevel", PackagedThemes.Bevel), (lined, PackagedThemes.Get(lined)),
                     ("modern-dark", StyledTheme.Dark), ("fixture-brand", acme), ("fixture-bevel-child", teal),
                 })
        {
            int rebuilds = r.UiTypographyRebuilds;
            r.StyledTheme = theme!;
            GpuFrameCapture cap = session.Capture(scene, styled: true);
            Assert.True(cap.Styled, r.StyledUnavailableReason ?? "not styled");
            frames.Add((name, cap, r.UiTypographyRebuilds - rebuilds));
            Assert.Null(r.UiFontFallbackReason);
            _output.WriteLine($"{name}: fontRebuilds +{r.UiTypographyRebuilds - rebuilds}, ui={Path.GetFileName(r.UiTextForTesting?.RegularPath)}, " +
                $"crisp={r.UiTextForTesting?.Crisp}, title={r.UiTextForTesting?.TitlePointSize:0.#}pt, openFonts={r.UiTextForTesting?.OpenFonts}");
        }
        GpuFrameCapture classicAfter = session.Capture(scene, styled: false);

        // Classic is byte-identical after the whole cycle; every styled frame differs from every other.
        Assert.Equal(classicBefore.Rgba, classicAfter.Rgba);
        for (int i = 0; i < frames.Count; i++)
            for (int j = i + 1; j < frames.Count; j++) Assert.NotEqual(frames[i].Cap.Rgba, frames[j].Cap.Rgba);
        // Typography changes rebuild the fonts once; colour-only steps (fixture-bevel → its teal branding keeps the
        // font but changes the title size: one rebuild) never more than once.
        Assert.All(frames, f => Assert.InRange(f.Rebuilds, 0, 1));
        Assert.Equal(1, frames.Single(f => f.Name == "fixture-bevel").Rebuilds);
        Assert.Equal(1, frames.Single(f => f.Name == lined).Rebuilds);

        // Modern light again: the same pixels as in the cycle (no residue of crisp fonts, title faces, patterns).
        r.StyledTheme = StyledTheme.Light;
        Assert.Equal(frames[0].Cap.Rgba, session.Capture(scene, styled: true).Rgba);
        // And the retro families reproduce themselves exactly.
        r.StyledTheme = PackagedThemes.Bevel;
        Assert.Equal(frames[1].Cap.Rgba, session.Capture(scene, styled: true).Rgba);
        r.StyledTheme = PackagedThemes.Get(lined);
        Assert.Equal(frames[2].Cap.Rgba, session.Capture(scene, styled: true).Rgba);

        // Rapid switching: a switch right after each submit never reaches the submitted frame.
        uint cols = scene.Screen.Width, rows = scene.Screen.Height;
        ScreenBuffer cells = Copy(scene.Screen);
        r.SceneFrame = scene.Capture();
        StyledTheme[] cycle = [PackagedThemes.Bevel, PackagedThemes.Get(lined), StyledTheme.Light];
        for (int i = 0; i < 6; i++)
        {
            StyledTheme submitted = cycle[i % 3], next = cycle[(i + 1) % 3];
            r.StyledTheme = submitted;
            Task<GpuFrameCapture> pending = r.RequestCaptureForTesting((uint)(r.CellWidth * cols), (uint)(r.CellHeight * rows), TimeSpan.FromSeconds(10));
            r.Render(cells, 0, 0, cols, rows);
            r.StyledTheme = next;                                  // after the submit, before the frame is drawn
            Assert.True(r.Completes(pending));
            byte[] expected = submitted == PackagedThemes.Bevel ? frames[1].Cap.Rgba : submitted == PackagedThemes.Get(lined) ? frames[2].Cap.Rgba : frames[0].Cap.Rgba;
            Assert.Equal(expected, pending.Result.Rgba);
        }

        // A theme font that cannot be opened falls back to the system UI font; text is still drawn.
        string notAFont = Path.Combine(Path.GetTempPath(), $"tv20e2-not-a-font-{Guid.NewGuid():N}.ttf");
        File.WriteAllBytes(notAFont, [0, 1, 0, 0, 1, 2, 3, 4]);
        try
        {
            r.StyledTheme = PackagedThemes.Bevel with { Id = "broken-font", Typography = PackagedThemes.Bevel.Typography with { RegularPath = notAFont } };
            GpuFrameCapture broken = session.Capture(scene, styled: true);
            Assert.True(broken.Styled);
            Assert.NotNull(r.UiFontFallbackReason);
            Assert.True(r.PipelineForTesting!.LastStyledTextQuads > 0, "no UI text after the font fallback");
        }
        finally
        {
            r.StyledTheme = StyledTheme.Light;
            session.Capture(scene, styled: true);
            File.Delete(notAFont);
        }

        // Nothing of the application changed.
        Assert.Equal(cellsBefore, CellBytes(scene));
        Assert.Equal(inputBefore, scene.Name.Data);
        Assert.Same(focusBefore, scene.Dialog.current);
        Assert.Equal(listBefore, scene.Fonts.focused);
        Assert.Equal(topBefore, scene.Fonts.topItem);
        Assert.Same(firstBefore, scene.App.DeskTop!.First());
        Assert.Equal(snapshot.Nodes.Length, scene.Capture().Nodes.Length);
        r.StyledEnabled = false;
    }

    private static ScreenBuffer Copy(ScreenBuffer s)
    {
        var copy = new ScreenBuffer((ushort)s.Width, (ushort)s.Height);
        for (uint y = 0; y < s.Height; y++)
            for (uint x = 0; x < s.Width; x++) copy.SetChar(x, y, s.GetChar(x, y));
        return copy;
    }

    private static TScreenChar[] CellBytes(ModernDialogScene scene)
    {
        ScreenBuffer s = scene.Screen;
        var cells = new TScreenChar[s.Width * s.Height];
        for (uint y = 0; y < s.Height; y++)
            for (uint x = 0; x < s.Width; x++) cells[y * s.Width + x] = s.GetChar(x, y);
        return cells;
    }
}
