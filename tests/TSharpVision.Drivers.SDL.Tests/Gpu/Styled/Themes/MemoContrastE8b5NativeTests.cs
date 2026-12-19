using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using Xunit.Abstractions;
using static TSharpVision.Drivers.SDL.Tests.Unicode.UnicodeTestText;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-8b-5 on the real GPU (opt-in): the memo's actual ink and paper, normal and selected, in seven themes and Classic.
/// Set <c>TSV_STYLED_CAPTURE_DIR</c> to save <c>{backend}-e8b5-{state}-{theme}-{density}x.png</c>.
/// </summary>
[Collection("SDL initialization")]
public sealed class MemoContrastE8b5NativeTests
{
    private readonly ITestOutputHelper _output;

    public MemoContrastE8b5NativeTests(ITestOutputHelper output) => _output = output;

    [NativeGpuFact]
    public void The_memos_text_and_selection_read_on_the_gpu()
    {
        var low = new List<string>();
        foreach (float density in new[] { 1f, 2f })
        {
            using var native = NativeThemeSession.Open();
            if (density != 1f) native.Renderer.RequestPixelDensity(density);
            using var scene = new MemoContrastE8b5Scene();
            scene.SelectSecondLine();
            foreach (string name in (string[])["classic", .. MemoContrastE8b5Scene.Themes])
            {
                StyledTheme? theme = name == "classic" ? null : MemoContrastE8b5Scene.Theme(name);
                GpuFrameCapture frame = ControlsE6aNativeCaptureTests.Capture(native, scene.Screen, scene.Caret(), theme,
                    theme != null ? scene.Capture() : null);
                if (Environment.GetEnvironmentVariable("TSV_STYLED_CAPTURE_DIR") is { Length: > 0 } directory)
                {
                    Directory.CreateDirectory(directory);
                    SavePng(Path.Combine(directory, $"{frame.Backend}-e8b5-selection-{name}-{density:0}x.png"),
                        frame.Width, frame.Height, frame.Rgba);
                }
                for (int line = 0; line < 2; line++)
                {
                    uint ink = Pixel(frame, scene.Screen, scene.At(0, line)), paper = Pixel(frame, scene.Screen, scene.At(1, line));
                    double ratio = StyledThemeCatalog.Contrast(ink, paper);
                    string what = $"{frame.Backend} {density:0}x {name} {(line == 0 ? "normal" : "selected")}";
                    _output.WriteLine($"MEMO {what} #{ink >> 8:X6} on #{paper >> 8:X6} {ratio:0.00}");
                    if (theme != null && ratio < 4.5) low.Add($"{what}: {ratio:0.00}");
                }
            }
        }
        Assert.Empty(low);
    }

    private static uint Pixel(GpuFrameCapture frame, ScreenBuffer screen, TPoint cell)
    {
        int width = (int)(frame.Width / screen.Width), height = (int)(frame.Height / screen.Height);
        int at = (int)(((cell.y * height + height / 2) * frame.Width + cell.x * width + width / 2) * 4);
        return (uint)(frame.Rgba[at] << 24 | frame.Rgba[at + 1] << 16 | frame.Rgba[at + 2] << 8 | 0xFF);
    }
}
