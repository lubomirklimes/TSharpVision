# Command-line tools

Four command-line tools ship as .NET tool packages with the same version as the libraries. They need the .NET 10 runtime.

| Package | Command | Purpose |
|---|---|---|
| `TSharpVision.ResourceCompiler` | `svrc` | Compiles `.trc` resource scripts into `.tvr` resource files |
| `TSharpVision.HelpCompiler` | `svhc` | Compiles help source text into a `.hlp` help file and a C# file of help-context constants |
| `TSharpVision.ResourceTools` | `svres` | Lists, shows, dumps and validates the resources in a `.tvr` file |
| `TSharpVision.DialogDesigner` | `svdlgdsn` | Visual text-mode designer for `.trc` resource scripts: dialogs, menu bars, status lines, string tables (new in 1.5.0) |

## Install

Global installation puts the commands on your `PATH`:

```shell
dotnet tool install --global TSharpVision.ResourceCompiler --version 1.5.0
dotnet tool install --global TSharpVision.HelpCompiler --version 1.5.0
dotnet tool install --global TSharpVision.ResourceTools --version 1.5.0
dotnet tool install --global TSharpVision.DialogDesigner --version 1.5.0
```

To pin the tools to one project, install them into a local tool manifest instead. Run the commands with `dotnet`, for example `dotnet svrc`; after a clone, `dotnet tool restore` installs the versions recorded in `.config/dotnet-tools.json`:

```shell
dotnet new tool-manifest
dotnet tool install TSharpVision.ResourceCompiler --version 1.5.0
dotnet tool install TSharpVision.HelpCompiler --version 1.5.0
dotnet tool install TSharpVision.ResourceTools --version 1.5.0
dotnet tool install TSharpVision.DialogDesigner --version 1.5.0
```

Each tool prints its usage with `--help` or `-h`, and its name and version with `--version`; for example `svrc --version` prints `TSharpVision ResourceCompiler 1.5.0`.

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

`svdlgdsn` (TSharpVision DialogDesigner, new in 1.5.0) edits a `.trc` script visually: dialogs with all twelve control kinds, menu bars, status lines, string tables and constants. It runs in the terminal:

```shell
svdlgdsn                 # a new script
svdlgdsn app.trc         # open a script
```

In a local tool manifest, run it as `dotnet svdlgdsn app.trc`. The `.trc` script is the document: Save writes it back and leaves the text you did not change (comments, layout, line endings) exactly as it was, with a `.bak` of the previous file. **Operations → Compile to .tvr** (Ctrl+F9) writes a `.tvr` with the same compiler as `svrc`, and **Try** (F9) shows a resource with the real runtime objects. F1 lists the keys and mouse actions. A dialog in the JSON `.svd` format of the earlier, unreleased designer can still be imported with **File → Import .svd**; it is then saved as `.trc`.

### Saving files

Save, Save As, Compile to `.tvr` and Generate C# identifiers write files the same way on Windows, Linux and macOS. The new content is written to a temporary file in the same folder, read back and checked, and then replaces the old file in one rename, so the file always holds either the old or the complete new content. A file that is read-only (on Linux and macOS: that you have no write permission for) is not replaced, and neither is a read-only `.bak`; the designer reports the error, keeps the old file and keeps the document marked as changed. A file that another program holds open with a lock (on Linux and macOS: an advisory `flock`, which .NET programs take for the files they open) is not replaced either; programs that read a file without a lock keep their old copy. A replaced file keeps its permissions. No temporary file is left behind after a failure.

The designer uses the text-mode driver of the platform: the Windows console on Windows, an ANSI terminal on Linux and macOS (both are in the tool package). Set `TSHARPVISION_DRIVER` to `Win32ConsoleDriver` or `AnsiTerminalDriver` to choose one; see [environment variables](environment-variables.md). The SDL drivers are not part of the tool.

`svdlgdsn --check <script.trc> [<output.tvr>]` runs without a screen: it opens the script as the designer does, checks that saving would leave it unchanged, compiles it, reads every resource back as a runtime object and, given an output file, writes the `.tvr`. It exits with `0` on success, `1` when the script has errors or cannot be read or written, and `2` on a usage error. `svdlgdsn --help` prints the usage and `svdlgdsn --version` prints `TSharpVision DialogDesigner` and the version.
