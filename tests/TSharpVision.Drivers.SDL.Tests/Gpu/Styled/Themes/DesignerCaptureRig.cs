using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.ThemeDesigner.Tests;
using static TSharpVision.Drivers.SDL.Tests.Unicode.UnicodeTestText;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// The designer on a hidden window of the real GPU driver, with captures. Set <c>TSV_STYLED_CAPTURE_DIR</c> to save
/// <c>{backend}-{phase}-{state}-{look}-{size}.png</c>.
/// </summary>
internal sealed class DesignerCaptureRig : IDisposable
{
    private readonly ThemeTestFiles _looks = new(); // outlives the renderer, which holds a look's font
    private readonly ThemeTestFiles _files = new();
    private readonly ThemesDirectoryScope _directory;
    private readonly string? _style;
    private readonly IDriver? _previous;
    private readonly SDLGpuDriver _driver;
    private readonly string _phase, _look;
    private readonly ushort _columns, _rows;

    public DesignerCaptureRig(string phase, string look, ushort columns = 120, ushort rows = 37, string extra = "")
    {
        (_phase, _look, _columns, _rows) = (phase, look, columns, rows);
        if (look is not ("classic" or "modern-light" or "modern-dark")) _looks.Install(look);
        _directory = new ThemesDirectoryScope(_looks.Root);
        _style = Environment.GetEnvironmentVariable(SDLGpuOptions.StyleVariable);
        Environment.SetEnvironmentVariable(SDLGpuOptions.StyleVariable, look);
        _previous = TDisplay.driver;
        _driver = new SDLGpuDriver { ExtraWindowFlagsForTesting = SDL3.SDL.WindowFlags.Hidden };
        _driver.Initialize();
        _driver.SetGridSize(columns, rows);
        string folder = _files.Theme(Path.Combine("themes", "brand"), ThemeTestFiles.Json("brand", extra: extra));
        H = new DesignerHarness(_files.Root, () => _driver, Path.Combine(folder, "theme.json"), columns, rows, _driver);
    }

    public DesignerHarness H { get; }

    public SDLGpuRenderer Renderer => _driver.RendererForTesting!;

    /// <summary>A step that captures the frame as it is then.</summary>
    public void Take(string state, Action<GpuFrameCapture>? check = null)
    {
        Task<GpuFrameCapture>? pending = null;
        H.Do(() =>
        {
            pending = Renderer.RequestCaptureForTesting((uint)(Renderer.CellWidth * _columns),
                (uint)(Renderer.CellHeight * _rows), TimeSpan.FromSeconds(10));
            H.App.Redraw();
        }, "request " + state);
        H.Do(() =>
        {
            Assert.True(pending!.Wait(TimeSpan.FromSeconds(20)), "capture timed out: " + state);
            GpuFrameCapture frame = pending.Result;
            Assert.Equal((_columns, _rows), ((ushort)frame.Columns, (ushort)frame.Rows));
            if (Environment.GetEnvironmentVariable("TSV_STYLED_CAPTURE_DIR") is { Length: > 0 } directory)
            {
                Directory.CreateDirectory(directory);
                SavePng(Path.Combine(directory, $"{frame.Backend}-{_phase}-{state}-{_look}-{_columns}x{_rows}.png"),
                    frame.Width, frame.Height, frame.Rgba);
            }
            check?.Invoke(frame);
        }, "read " + state);
    }

    public void Dispose()
    {
        H.Dispose();
        TDisplay.driver = _driver;
        _driver.Shutdown();
        TDisplay.driver = _previous;
        Environment.SetEnvironmentVariable(SDLGpuOptions.StyleVariable, _style);
        _directory.Dispose();
        _files.Dispose();
        _looks.Dispose();
    }
}
