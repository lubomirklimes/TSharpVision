# Command-line tools

Six tools ship as .NET tool packages with the same version as the libraries: four for the terminal and, new in the 2.0 preview, two designers with a window. The commands below install the stable version where there is one; for a preview name it, for example `--version 2.0.0-preview.1`. The tools use the .NET 10 runtime. From 2.0 they also start on a computer that has only a newer one, such as .NET 11; versions after 11 are untested. For 1.5.0 and older, install with `dotnet tool install --allow-roll-forward` there.

| Package | Command | Purpose |
|---|---|---|
| `TSharpVision.ResourceCompiler` | `svrc` | Compiles `.trc` resource scripts into `.tvr` resource files |
| `TSharpVision.HelpCompiler` | `svhc` | Compiles help source text into a `.hlp` help file and a C# file of help-context constants |
| `TSharpVision.ResourceTools` | `svres` | Lists, shows, dumps and validates the resources in a `.tvr` file |
| `TSharpVision.DialogDesigner` | `svdlgdsn` | Visual text-mode designer for `.trc` resource scripts: dialogs, menu bars, status lines, string tables |
| `TSharpVision.ThemeDesigner` | `svtd` | [Theme Designer](theme-designer.md): edits [styled GPU themes](styled-themes.md) (`theme.json`) with a live preview, in a desktop window |
| `TSharpVision.FontDesigner` | `svfd` | [Font Designer](../tools/TSharpVision.FontDesigner/README.md): edits [TVF bitmap fonts](tvf-format.md) in a desktop window; imports, exports and checks them also from the [command line](font-designer-cli.md) |

## Install

Global installation puts the commands on your `PATH`:

```shell
dotnet tool install --global TSharpVision.ResourceCompiler --version 1.5.0
dotnet tool install --global TSharpVision.HelpCompiler --version 1.5.0
dotnet tool install --global TSharpVision.ResourceTools --version 1.5.0
dotnet tool install --global TSharpVision.DialogDesigner --version 1.5.0
dotnet tool install --global TSharpVision.ThemeDesigner --version 2.0.0-preview.1
dotnet tool install --global TSharpVision.FontDesigner --version 2.0.0-preview.1
```

To pin the tools to one project, install them into a local tool manifest instead. Run the commands with `dotnet`, for example `dotnet svrc`; after a clone, `dotnet tool restore` installs the versions recorded in `.config/dotnet-tools.json`:

```shell
dotnet new tool-manifest
dotnet tool install TSharpVision.ResourceCompiler --version 1.5.0
dotnet tool install TSharpVision.HelpCompiler --version 1.5.0
dotnet tool install TSharpVision.ResourceTools --version 1.5.0
dotnet tool install TSharpVision.DialogDesigner --version 1.5.0
dotnet tool install TSharpVision.ThemeDesigner --version 2.0.0-preview.1
dotnet tool install TSharpVision.FontDesigner --version 2.0.0-preview.1
```

Each tool prints its usage with `--help` or `-h`, and its name and version with `--version`; for example `svrc --version` prints `TSharpVision ResourceCompiler 1.5.0`.

## Theme Designer and Font Designer

`svtd` and `svfd` are desktop programs on the SDL drivers. Their packages contain the SDL3 libraries of every
[platform with SDL support](platform-support.md#supported-platforms), so each is a download of about 80 MB; nothing else has to
be installed for them except:

- on Windows the Microsoft Visual C++ Redistributable, 2015 or later, which most computers have;
- on Linux glibc 2.38 or newer, a desktop (X11 or Wayland) and a monospace font.

```shell
svtd                              # a new theme, or File > Open
svtd themes/my-theme/theme.json
svfd                              # the welcome page
svfd font.tvf
svfd --inspect font.tvf           # a command: no window, also without a display
```

The import of a TrueType outline font uses SDL_ttf, so that one command has the same requirements on the system, except a display.

They start on the SDL driver in the look *Modern Light*, as the `svtd.cfg` and `svfd.cfg` of the installed tool say. Other
settings, such as the font, come from your [`.tsvision.cfg`](drivers.md#configuration-files) or from
[environment variables](environment-variables.md), which can also change the look. An update of the tool replaces neither.

## Compile and inspect resources

Given `app_en.trc`:

```text
resource strings "app.strings" {
  App_Title = "My application";
  Menu_File = "~F~ile";
}
```

compile it and check the result:

```shell
svrc compile app_en.trc app_en.tvr
svres validate app_en.tvr
svres list app_en.tvr
svres show app_en.tvr app.strings
svres dump app_en.tvr app.strings --hex
```

`svrc format <input.trc>` prints a `.trc` in canonical style; `--inplace` rewrites the file. Both tools print their usage when run without arguments. They exit with `0` on success and `1` on a usage or input error, for example a `.trc` syntax error, a missing file or an unknown resource key. On an error `svrc` writes no output file. `svres` reports a file that is not a `.tvr`, or is truncated or damaged, as an error instead of an empty resource list.

See [Localization](localization.md) for the string tables an application loads from `.tvr` files.

## A dialog from a resource file

A `.trc` script can also hold dialogs, menus and status lines. This is a complete `app.trc` with one dialog; `link` ties the label to the control with that `id`:

```text
resource dialog "dialog.name" {
  bounds (0, 0, 44, 8);
  title "Your name";
  label "~N~ame:" bounds=(2, 2, 9, 3) link=Name;
  input "" bounds=(9, 2, 41, 3) id=Name maxlen=40;
  button "~O~K" bounds=(9, 5, 21, 7) command=cmOK default;
  button "~C~ancel" bounds=(24, 5, 36, 7) command=cmCancel;
}
```

Compile it with `svrc compile app.trc app.tvr`, and copy the result beside the executable with this in the project file:

```xml
<ItemGroup>
  <None Update="app.tvr" CopyToOutputDirectory="PreserveNewest" CopyToPublishDirectory="PreserveNewest" />
</ItemGroup>
```

The program loads the dialog and runs it like any other. F2 opens it:

```csharp
using TSharpVision;
using TSharpVision.Constants;
using TSharpVision.Drivers.Console;

TSharpVisionRuntime.UseDriver(() => new Win32ConsoleDriver());
return TSharpVisionRuntime.Run(() => new ResourceApp(), "Resources");

sealed class ResourceApp : TApplication
{
    private const ushort cmAskName = 2000;

    public override TStatusLine InitStatusLine(TRect r)
    {
        r.a.y = r.b.y - 1;
        return new TStatusLine(r,
            new TStatusDef(0, 0xFFFF) +
            new TStatusItem("~F2~ Name", Keys.kbF2, cmAskName) +
            new TStatusItem("~Alt+X~ Exit", Keys.kbAltX, Views.cmQuit));
    }

    public override void HandleEvent(ref TEvent ev)
    {
        base.HandleEvent(ref ev);
        if (ev.What != Events.evCommand || ev.message.command != cmAskName) return;
        ClearEvent(ref ev);

        TDialog dialog = LoadDialog("dialog.name");
        dialog.options |= Views.ofCentered;
        TInputLine? name = null;
        dialog.ForEachView(view => name ??= view as TInputLine);
        dialog.SelectNext(false);
        try
        {
            if (DeskTop!.ExecView(dialog) == Views.cmOK)
                MsgBox.MessageBox(DeskTop, $"Hello, {name!.Data}!", MsgBox.mfInformation | MsgBox.mfOKButton);
        }
        finally
        {
            dialog.ShutDown();
        }
    }

    private static TDialog LoadDialog(string key)
    {
        using FileStream file = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "app.tvr"));
        return new TResourceFile(new Fpstream(file, ownsStream: false)).Get(key) as TDialog
            ?? throw new InvalidDataException($"app.tvr has no dialog \"{key}\".");
    }
}
```

Each `Get` makes a new dialog. `TSharpVisionRuntime.Run` has registered the classes that a resource can hold; a program that loads one earlier calls `StreamableRegistration.RegisterAll()` first. The scripts of [AotDemo](../samples/TSharpVision.Samples.AotDemo/Assets/aotdemo.trc) and [TVIntl](../samples/TSharpVision.Samples.TVIntl/Resources) are larger examples, and `svdlgdsn` below writes such scripts for you.

## Compile help

`svhc` compiles help source text into a `.hlp` file and a C# file with one `hc…` constant per topic:

```text
.topic Index=1
Welcome. See {Editing:Editing}.

.topic Editing=2
Editing help.
```

```shell
svhc help.txt help.hlp help.cs
```

The output and symbol file names default to the input name with `.hlp` and `.cs`. `--format v2` (the default) writes UTF-16 help; `--format v1` writes the Borland byte format, and `--encoding` names its code page. `--warn-as-error`, `--quiet` and `--no-color` control diagnostics. An unresolved cross-reference is a warning, and an error with `--warn-as-error`. A compile error or a missing input file exits with `1`. Both output files are written only when the compilation succeeds: after a failure, existing `.hlp` and `.cs` files are left unchanged and no partial file remains.

Open the result with `THelpFile`; see [help collections and search](views/help-search.md).

## Design resources

`svdlgdsn` (TSharpVision DialogDesigner) edits a `.trc` script visually: dialogs with all twelve control kinds, menu bars, status lines, string tables and constants. It runs in the terminal:

```shell
svdlgdsn                 # a new script
svdlgdsn app.trc         # open a script
```

In a local tool manifest, run it as `dotnet svdlgdsn app.trc`. The `.trc` script is the document: Save writes it back and leaves the text you did not change (comments, layout, line endings) exactly as it was, with a `.bak` of the previous file. **Operations → Compile to .tvr** (Ctrl+F9) writes a `.tvr` with the same compiler as `svrc`, and **Try** (F9) shows a resource with the real runtime objects. F1 lists the keys and mouse actions.

### Saving files

Save, Save As, Compile to `.tvr` and Generate C# identifiers write files the same way on Windows, Linux and macOS. The new content is written to a temporary file in the same folder, read back and checked, and then replaces the old file in one rename, so the file always holds either the old or the complete new content. A file that is read-only (on Linux and macOS: that you have no write permission for) is not replaced, and neither is a read-only `.bak`; the designer reports the error, keeps the old file and keeps the document marked as changed. A file that another program holds open with a lock (on Linux and macOS: an advisory `flock`, which .NET programs take for the files they open) is not replaced either; programs that read a file without a lock keep their old copy. A replaced file keeps its permissions. No temporary file is left behind after a failure.

The designer uses the text-mode driver of the platform: the Windows console on Windows, an ANSI terminal on Linux and macOS (both are in the tool package). Set `TSHARPVISION_DRIVER` to `Win32ConsoleDriver` or `AnsiTerminalDriver` to choose one; see [environment variables](environment-variables.md). The SDL drivers are not part of the tool.

`svdlgdsn --check <script.trc> [<output.tvr>]` runs without a screen: it opens the script as the designer does, checks that saving would leave it unchanged, compiles it, reads every resource back as a runtime object and, given an output file, writes the `.tvr`. It exits with `0` on success, `1` when the script has errors or cannot be read or written, and `2` on a usage error. `svdlgdsn --help` prints the usage and `svdlgdsn --version` prints `TSharpVision DialogDesigner` and the version.
