# Theme deployment

How an application gets a theme beside the three built-in ones (`classic`, `modern-light`, `modern-dark`). Themes need
`SDLGpuDriver`; other drivers ignore them. The format is described in [Styled GPU themes](styled-themes.md).

A theme is a folder with a `theme.json` and the fonts and images it names, by paths relative to that folder. Deploying it
means copying the folder. Nothing is compiled, registered or downloaded, and the name of the theme for every setting
below is the `id` in its `theme.json`.

## Where the driver looks

| | |
|---|---|
| Default folder | `themes` beside the executable (`AppContext.BaseDirectory`) |
| `[sdl] themesDirectory=` in a `.cfg` file | another folder; a relative path starts at the executable's folder |
| `TSHARPVISION_SDLGPU_THEMES_DIR` | the same, and wins over the `.cfg` file |

There is one folder, not a search path. Each of its direct sub-folders with a `theme.json` is one theme; at most 64 are
read, counted with those that are no theme. Links and invalid folders are listed as invalid, and folders whose name starts with
`.` are skipped. No other place is searched, neither the
current directory nor the user's profile.

There are two `.cfg` files: `<AssemblyName>.cfg` beside the executable, and `~/.tsvision.cfg` of the user for keys that the first
does not have. An application that calls `TSharpVisionRuntime.UseConfiguration` reads neither and sets
`SdlDriverConfiguration.Style` and `ThemesDirectory` [in code](drivers.md#sdl-settings-in-code).

The theme an application starts in, first match wins: `TSHARPVISION_SDLGPU_STYLE`, then `[sdl] style=` in the `.cfg`
file, else `classic`. An unknown id prints a warning and starts in `classic`.

## 1. Copy one theme into an existing application

```powershell
Copy-Item -Recurse C:\MyThemes\my-theme C:\Apps\MyApp\themes\my-theme
$env:TSHARPVISION_DRIVER = "SDLGpuDriver"
$env:TSHARPVISION_SDLGPU_STYLE = "my-theme"
C:\Apps\MyApp\MyApp.exe
```

Without the environment variables, write this to `MyApp.cfg` beside the executable:

```ini
[driver]
name=SDLGpuDriver
[sdl]
style=my-theme
```

## 2. Build and publish with MSBuild

One line for each theme. `dotnet build` and `dotnet publish` both copy it:

```xml
<ItemGroup>
  <None Include="C:\MyThemes\my-theme\**\*" Link="themes\my-theme\%(RecursiveDir)%(Filename)%(Extension)"
        CopyToOutputDirectory="PreserveNewest" />
</ItemGroup>
```

`PreserveNewest` never deletes. After removing a line, delete the theme's folder from the output as well.

## 3. Load themes from another folder

```powershell
$env:TSHARPVISION_SDLGPU_THEMES_DIR = "C:\MyThemes"
```

or in the `.cfg` file:

```ini
[sdl]
themesDirectory=C:\MyThemes
```

The folder replaces `themes` beside the executable; the two are not merged.

## 4. Choose a theme in code at startup

The driver runs when the application object is constructed, so its constructor can apply a theme before the first frame:

```csharp
using TSharpVision;
using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Gpu;

TSharpVisionRuntime.UseDriver(() => new SDLGpuDriver());
return TSharpVisionRuntime.Run(() => new MyApp(), "My application");

internal sealed class MyApp : TApplication
{
    public MyApp()
    {
        PresentationThemeResult? result = TDisplay.PresentationThemes?.Apply("my-theme");
        if (result is { Success: false } failed) Console.Error.WriteLine(failed.Message); // the theme before it stays
    }
}
```

`TDisplay.PresentationThemes` is null on a driver without themes. A preselection before the driver starts has no public
API; the configuration and the environment variable do that.

## 5. Switch at run time

From a command handler, on the UI thread:

```csharp
if (TDisplay.PresentationThemes is { } themes)
{
    foreach (PresentationThemeInfo t in themes.Themes)
        Console.Error.WriteLine($"{t.Id}: {t.Name}, {t.Source}, valid: {t.IsValid}");
    PresentationThemeResult result = themes.Apply("modern-dark");
}
```

`Rescan()` reads the folder again after a theme was added or removed, and `ReloadActive()` reads the active external theme
again after its files changed. When an operation fails, the last good theme stays and `Message` says why.

## 6. Edit a theme in the Theme Designer

The designer is a [.NET tool](tools.md#theme-designer-and-font-designer):

```powershell
dotnet tool install --global TSharpVision.ThemeDesigner --version 2.0.0-preview.1
svtd C:\MyThemes\my-theme\theme.json
```

F9 shows the theme, F2 saves it. `svtd --themes C:\MyThemes` opens the designer with that folder for *Open*, *Save As* and
the parents of new themes.

## Themes that build on another theme

A `baseTheme` that is `modern-light` or `modern-dark` is always there. When it names another external theme, deploy that
folder too; otherwise the theme is listed as invalid with the reason. A theme for others is easier to deploy when it builds
on a built-in theme and has its own copies of the fonts.

## Check the fonts

A font file that is missing makes the theme invalid, and so does a damaged cell font or TVF file. A damaged TrueType file as
`uiFont` is noticed only when it is drawn. A `system:` font belongs to the computer: when none of the listed ones is installed,
the system UI font is used. That is no error: `PresentationThemeInfo.Warnings` and the message of `Apply` say it. To see which fonts are drawn, start with

```powershell
$env:TSHARPVISION_SDLGPU_DIAGNOSTICS = "1"
```

Standard error then has a line for each font build, with `uiFont='<file>'` and `cellFont='<file>'`; `fontFallback=` or
`could not be opened` in it means that another font took its place. For a `system:` font compare the file name.
