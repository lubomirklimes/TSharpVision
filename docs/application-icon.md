# The icon of an application

A desktop application has two icons, and they are set in two places:

| Icon | Where it is seen | Where it is set |
|---|---|---|
| of the window | title bar, taskbar and Alt+Tab while the application runs in an SDL window | `SdlDriverConfiguration.WindowIcon`, in code |
| of the Windows executable | Explorer, and shortcuts to the `.exe` | `<ApplicationIcon>` in the project file of the application |

An SDL window without `WindowIcon` has on Windows the icon of the executable, if there is one. An application that only sets
`<ApplicationIcon>` therefore already has both; `WindowIcon` is for Linux, and for other images than those of the `.exe`.

## The window

Embed PNG images in the application, square and in several sizes, and name them before the application starts:

```csharp
using TSharpVision;
using TSharpVision.Config;
using TSharpVision.Drivers.SDL;
using TSharpVision.Drivers.SDL.Config;
using TSharpVision.Drivers.SDL.Gpu;

TSharpVisionRuntime.UseConfiguration(new TSharpVisionConfiguration
{
    DriverSections =
    [
        new SdlDriverConfiguration
        {
            WindowIcon = SdlWindowIcon.FromResources(typeof(MyApp).Assembly, "App-32.png", "App-48.png", "App-256.png"),
        },
    ],
});
TSharpVisionRuntime.UseDriver(() => new SDLGpuDriver(), fallback: () => new SDLDriver());
return TSharpVisionRuntime.Run(() => new MyApp(), "My application");
```

```xml
<ItemGroup>
  <EmbeddedResource Include="Assets\App-*.png" LogicalName="%(Filename)%(Extension)" />
</ItemGroup>
```

An application that keeps its `.cfg` file sets the icon beside it, before it constructs the application:

    ScreenDriverFactory.RegisterConfigSection<SdlDriverConfiguration>().WindowIcon = icon;

- `SdlWindowIcon.FromFiles` reads PNG files, by their full path or relative to the folder of the executable, not to the working
  directory. `FromPng` takes the bytes of PNG files and `FromImages` takes `PixelImage`s.
- At most 16 images, each square, of another size and not larger than 1024 pixels. A missing file or resource, damaged data or a
  wrong size is an exception of these methods, at the place where the application names it. The images are for the application's
  own artwork, not for files of others.
- Windows gets the image that fits the scale of its display best: supply 32, 48 and 64 pixels at least. SDL gives the same image to
  the title bar, scaled down. On Linux the desktop decides whether and where an icon is shown; on Wayland it usually takes the
  icon of the `.desktop` file instead. On macOS SDL sets the icon in the Dock while the application runs.
- If the system refuses the icon, the application starts without it.
- The icon belongs to the application, not to a [theme](styled-themes.md), and does not change with it. The window of a host keeps the
  host's icon. The console and terminal drivers have no icon of their own.

## The Windows executable

This is a feature of the .NET SDK and needs nothing from TSharpVision:

```xml
<PropertyGroup>
  <ApplicationIcon>Assets\App.ico</ApplicationIcon>
</PropertyGroup>
```

Use an `.ico` file with images of 16, 24, 32, 48, 64 and 256 pixels. The icon is in the `.exe` of a build and of every kind of
publishing: with and without the runtime, as a single file and as Native AOT. A shortcut shows the icon of its target unless it names
another one. The setting does not disturb builds for Linux and macOS; there the icon of an application comes from its `.desktop`
file or its bundle. `dotnet MyApp.dll` runs `dotnet.exe` and has no icon of the application.

TVDemo has both: see its project file and `Program.cs`.
