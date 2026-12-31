// TSharpVision.Samples.TVDemo
//
// General controls, classic accessories, games, help and resource persistence.
//
// Run on Windows:
//   dotnet run --project samples/TSharpVision.Samples.TVDemo
//
// Force a specific driver:
//   set TSHARPVISION_DRIVER=Win32ConsoleDriver
// Headless fallback:
//   set TSHARPVISION_DRIVER=NullDriver
//
// Config file (optional, looked up next to the executable):
//   TSharpVision.Samples.TVDemo.cfg
//
// Experimental themes (SDL GPU driver only): Options > Theme... lists the built-in themes and the
// external themes in the "themes" folder next to the executable; see docs/styled-themes.md. TVDemo reaches
// them only through Core's public TDisplay.PresentationThemes capability.
//   set TSHARPVISION_DRIVER=SDLGpuDriver
//   set TSHARPVISION_SDLGPU_STYLE=modern-dark         (optional startup theme)
// Dragging files to other applications (Demo > Views and tools > File drag and drop) needs the [STAThread] below on Windows.
using TSharpVision;
using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL;
using TSharpVision.Drivers.SDL.Config;
using TSharpVision.Samples.TVDemo;

internal static class Program
{
    [STAThread]
    private static int Main()
    {
        // The icon of an SDL window. That of TVDemo.exe and its shortcuts is <ApplicationIcon> in the project file.
        ScreenDriverFactory.RegisterConfigSection<SdlDriverConfiguration>().WindowIcon = SdlWindowIcon.FromResources(
            typeof(Program).Assembly, "TVDemo-16.png", "TVDemo-32.png", "TVDemo-48.png", "TVDemo-64.png", "TVDemo-128.png", "TVDemo-256.png");
        TVDemoApp.ThemeControllerFactory = PresentationThemeController.TryCreate;
        return TSharpVisionRuntime.Run(() => new TVDemoApp());
    }
}
