using TSharpVision.Constants;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Samples.TVDemo;
using TSharpVision.Semantics;
using Xunit.Abstractions;
using static TSharpVision.Drivers.SDL.Tests.Unicode.UnicodeTestText;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-6b capture matrix on the real GPU (opt-in <see cref="NativeGpuFactAttribute"/>; <c>TSHARPVISION_SDLGPU_BACKEND</c>):
/// every remaining view of the visual-closure phase (<see cref="VisualClosureE6bScene"/>) for Classic and every built-in
/// theme at density 1 and 2. Set <c>TSV_STYLED_CAPTURE_DIR</c> to save <c>{backend}-e6b-{state}-{theme}-{d}x.png</c> and a
/// <c>-crop</c> of the view (1x and 2x).
/// </summary>
[Collection("SDL initialization")]
public sealed class VisualClosureE6bNativeCaptureTests
{
    private readonly ITestOutputHelper _output;
    public VisualClosureE6bNativeCaptureTests(ITestOutputHelper output) => _output = output;

    internal static readonly (string Name, StyledTheme? Theme)[] Themes = MenuComboNativeCaptureTests.Themes;

    /// <summary>The states, applied in order to one scene; each yields the cell rectangle to crop.</summary>
    internal static IEnumerable<(string State, CellRect Crop)> States(VisualClosureE6bScene s)
    {
        CellRect r = s.Show(s.HelpWindow());
        yield return ("help", r);
        s.Key(Keys.kbTab);
        s.Key(Keys.kbTab);
        yield return ("help-link3", r);
        r = s.Show(VisualClosureE6bScene.OutlineWindow(out TOutline outline));
        yield return ("outline", r);
        s.Key(Keys.kbDown);
        s.Key(Keys.kbDown);
        yield return ("outline-row3", r);
        r = s.Show(VisualClosureE6bScene.TableWindow(out _));
        s.Settle();
        yield return ("table", r);
        s.Key(Keys.kbDown);
        s.Key(Keys.kbRight);
        s.Settle();
        yield return ("table-cell", r);
        r = s.Show(VisualClosureE6bScene.HexWindow(out _));
        s.Settle();
        yield return ("hex", r);
        r = s.Show(s.ColorDialog());
        yield return ("color-dialog", r);
        r = s.Show(new TChDirDialog(ChDirDialogOptions.cdNormal, 113));
        yield return ("chdir", r);
        r = s.Show(VisualClosureE6bScene.Tetris());
        yield return ("tetris", r);
        r = s.Show(VisualClosureE6bScene.Tetris(paused: true));
        yield return ("tetris-paused", r);
        r = s.Show(VisualClosureE6bScene.ThemeDialog(new FakeThemes()));
        yield return ("theme-dialog", r);
        r = s.Show(new CalendarDialog());
        yield return ("calendar", r);
        r = s.Show(new ClockDialog());
        yield return ("clock", r);
        r = s.Show(new PuzzleDialog());
        yield return ("puzzle", r);
        r = s.Show(new CalculatorDialog());
        yield return ("calculator", r);
        r = s.Show(new AsciiTableDialog());
        yield return ("ascii", r);
        r = s.Show(new HeapDialog());
        yield return ("heap", r);
        r = s.Show(new MouseDialog());
        yield return ("mouse", r);
        r = s.Show(new KeyboardDiagnosticsDialog());
        yield return ("keyboard", r);
        r = s.Show(new FunctionKeyDiagnosticsDialog());
        yield return ("fkeys", r);
        r = s.Show(new CharacterMapWindow(new TRect(0, 0, 76, 22)));
        yield return ("charmap", r);
        r = s.Show(new FileViewerWindow("sample.txt", ["First line of the file viewer", "\tTabbed line", "Third line: grid-exact text"]));
        yield return ("fileviewer", r);
    }

    [NativeGpuFact]
    public void Capture_the_visual_closure_matrix()
    {
        string? dir = Environment.GetEnvironmentVariable("TSV_STYLED_CAPTURE_DIR");
        int frames = 0;
        foreach (float density in new[] { 1f, 2f })
        {
            using var session = NativeThemeSession.Open();
            SDLGpuRenderer r = session.Renderer;
            using var scene = new VisualClosureE6bScene();
            if (density != 1f) { r.RequestPixelDensity(density); ControlsE6aNativeCaptureTests.Capture(session, scene.Screen, scene.Caret(), null, null); }
            foreach ((string state, CellRect crop) in States(scene))
            {
                foreach ((string name, StyledTheme? theme) in Themes)
                {
                    // As TVDemo's theme controller does: showcase dialogs pick their colours by presentation.
                    if (DemoPresentation.Styled != (theme != null)) { DemoPresentation.Styled = theme != null; scene.App.Redraw(); }
                    GpuFrameCapture cap = ControlsE6aNativeCaptureTests.Capture(session, scene.Screen, scene.Caret(), theme,
                        theme != null ? scene.Capture() : null);
                    Assert.Equal(theme != null, cap.Styled);
                    frames++;
                    if (string.IsNullOrEmpty(dir)) continue;
                    Directory.CreateDirectory(dir);
                    string tag = $"{cap.Backend}-e6b-{state}-{name}-{density:0}x";
                    SavePng(Path.Combine(dir, tag + ".png"), cap.Width, cap.Height, cap.Rgba);
                    int cw = cap.Width / (int)scene.Screen.Width, ch = cap.Height / (int)scene.Screen.Height;
                    MenuComboNativeCaptureTests.SaveCrop(dir, tag + "-crop", cap, crop.X * cw, crop.Y * ch,
                        Math.Min(crop.Width, (int)scene.Screen.Width - crop.X) * cw, Math.Min(crop.Height, (int)scene.Screen.Height - crop.Y) * ch);
                }
            }
        }
        DemoPresentation.Styled = false;
        _output.WriteLine($"frames: {frames}");
        Assert.True(frames > 0);
    }
}
