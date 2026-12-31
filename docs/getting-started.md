# Getting started

Install the .NET 10 SDK or a newer one and create an application:

```shell
dotnet new console -n HelloTSharpVision -f net10.0
cd HelloTSharpVision
dotnet add package TSharpVision.Drivers.Console
```

This installs the latest stable version. A prerelease has to be named, and then for every TSharpVision package of the project: `dotnet add package TSharpVision.Drivers.Console --version 2.0.0-rc.1`. These pages describe 2.0; the [changelog](../CHANGELOG.md) says what 1.5.0 does not have.

Use `TSharpVision.Drivers.Console` for Windows, `TSharpVision.Drivers.Terminal` for Linux/macOS terminals, or `TSharpVision.Drivers.SDL` for a desktop window. Each driver brings in the core of its own version. The SDL drivers also need the Visual C++ Redistributable on Windows and glibc 2.38 or newer on Linux; [platform support](platform-support.md) says which systems are supported and which are a preview.

Core alone supplies the headless `NullDriver`. Extensions are added the same way; for example the optional `TSharpVision.Graphics` package adds pixel graphics views, which draw pixels only together with `TSharpVision.Drivers.SDL` (see [showing an image in a window](graphics/image-preview.md)).

For local nupkg files, register their directory and keep nuget.org enabled for upstream dependencies:

```shell
dotnet nuget add source C:\packages\tsharpvision --name TSharpVisionLocal
```

Use an absolute directory on Linux/macOS too. Use `--version` to select an exact version from your feed.

## Run an application

Replace `Program.cs` with this Windows Console example:

```csharp
using TSharpVision;
using TSharpVision.Constants;
using TSharpVision.Drivers.Console;

TSharpVisionRuntime.UseDriver(() => new Win32ConsoleDriver());
return TSharpVisionRuntime.Run(() => new HelloApp(), "Hello TSharpVision");

sealed class HelloApp : TApplication
{
    public HelloApp()
    {
        var window = new TWindow(new TRect(2, 2, 52, 10), "Hello", Views.wnNoNumber);
        window.Insert(new TStaticText(new TRect(2, 2, 46, 4),
            "Hello from TSharpVision! Alt+X exits."));
        DeskTop!.Insert(window);
    }
}
```

Run `dotnet run` in an attached console. Alt+X exits; closing the greeting window leaves the application running.

Bounds use character cells relative to the owner. `DeskTop.Insert` attaches the window to the desktop. The property is nullable because an application can run without a desktop; an ordinary `TApplication` has one.

## Choose the driver

`UseDriver` names the driver in code, before `Run`:

| Package | Using | Call |
|---|---|---|
| `TSharpVision.Drivers.Console` | `TSharpVision.Drivers.Console` | `UseDriver(() => new Win32ConsoleDriver())` |
| `TSharpVision.Drivers.Terminal` | `TSharpVision.Drivers.Terminal` | `UseDriver(() => new AnsiTerminalDriver())` |
| `TSharpVision.Drivers.SDL` | `TSharpVision.Drivers.SDL` and `TSharpVision.Drivers.SDL.Gpu` | `UseDriver(() => new SDLGpuDriver(), fallback: () => new SDLDriver())` |

Without `UseDriver` the runtime takes the best installed driver for the system. The user can then choose from outside, with the `TSHARPVISION_DRIVER` variable or the `[driver] name` key of a [`.cfg` file](drivers.md#configuration-files): `sdl`, `console`, `terminal` or an exact driver name. This is the way for a program that carries several drivers.

`Run` registers built-in streamable types, loads configuration and constructs the application, then runs its event loop and cleans up the application and driver on exit. It returns 0 on clean exit; exceptions propagate after cleanup. Run one application per process.

## Menu, status line and commands

An application overrides `InitMenuBar` and `InitStatusLine` and handles its commands in `HandleEvent`. This complete program has a menu, a file dialog, a message box and an input line that takes only a number from 1 to 99:

```csharp
using TSharpVision;
using TSharpVision.Constants;
using TSharpVision.Drivers.Console;

TSharpVisionRuntime.UseDriver(() => new Win32ConsoleDriver());
return TSharpVisionRuntime.Run(() => new CopyApp(), "Copies");

sealed class CopyApp : TApplication
{
    private const ushort cmChooseFile = 2000;
    private const ushort cmCopies = 2001;
    private string _copies = "1";

    public override TMenuBar InitMenuBar(TRect r)
    {
        r.b.y = r.a.y + 1;
        return new TMenuBar(r,
            new TSubMenu("~F~ile", Keys.kbAltF) +
                new TMenuItem("~C~hoose...", cmChooseFile, Keys.kbF3, Views.hcNoContext, "F3") +
                TMenuItem.NewLine() +
                new TMenuItem("E~x~it", Views.cmQuit, Keys.kbAltX, Views.hcNoContext, "Alt+X") +
            new TSubMenu("~O~ptions", Keys.kbAltO) +
                new TMenuItem("~C~opies...", cmCopies, Keys.kbF4, Views.hcNoContext, "F4"));
    }

    public override TStatusLine InitStatusLine(TRect r)
    {
        r.a.y = r.b.y - 1;
        return new TStatusLine(r,
            new TStatusDef(0, 0xFFFF) +
            new TStatusItem("~F3~ Choose", Keys.kbF3, cmChooseFile) +
            new TStatusItem("~F4~ Copies", Keys.kbF4, cmCopies) +
            new TStatusItem("~Alt+X~ Exit", Keys.kbAltX, Views.cmQuit));
    }

    public override void HandleEvent(ref TEvent ev)
    {
        base.HandleEvent(ref ev);
        if (ev.What != Events.evCommand) return;
        switch (ev.message.command)
        {
            case cmChooseFile: ChooseFile(); break;
            case cmCopies: EditCopies(); break;
            default: return;
        }
        ClearEvent(ref ev);
    }

    private void ChooseFile()
    {
        var dialog = new TFileDialog("*.*", "Choose a file", "~N~ame", FileDialogOptions.fdOpenButton, 1);
        try
        {
            if (DeskTop!.ExecView(dialog) == Views.cmCancel) return;
            dialog.GetFileName(out string path);
            MsgBox.MessageBox(DeskTop, $"{path}\nCopies: {_copies}", MsgBox.mfInformation | MsgBox.mfOKButton);
        }
        finally
        {
            dialog.ShutDown();
        }
    }

    private void EditCopies()
    {
        var dialog = new TDialog(new TRect(0, 0, 36, 8), "Copies");
        dialog.options |= Views.ofCentered;
        var input = new TInputLine(new TRect(18, 2, 32, 3), 2) { Validator = new TRangeValidator(1, 99) };
        input.SetData(_copies);
        dialog.Insert(input);
        dialog.Insert(new TLabel(new TRect(2, 2, 17, 3), "~N~umber 1-99:", input));
        dialog.Insert(new TButton(new TRect(4, 5, 16, 7), "~O~K", Views.cmOK, ButtonConstants.bfDefault));
        dialog.Insert(new TButton(new TRect(18, 5, 32, 7), "~C~ancel", Views.cmCancel, ButtonConstants.bfNormal));
        dialog.SelectNext(false);
        try
        {
            if (DeskTop!.ExecView(dialog) == Views.cmOK) _copies = input.Data;
        }
        finally
        {
            dialog.ShutDown();
        }
    }
}
```

- A menu item, a status line item and a button all send a command. Give your own commands numbers from 2000: the framework and its extensions use lower ones, up to 1009, and there is no free range among them that is guaranteed to stay free.
- The validator is asked when the dialog closes with OK. Cancel closes it in any case.
- `TFileDialog` returns `cmFileOpen` or `cmOK` when a name was accepted. It does not open the file and does not check that it exists.

Next: [dialogs and controls](dialogs-and-controls.md), a dialog [designed in a resource file](tools.md#a-dialog-from-a-resource-file), and the [event model](architecture/event-model.md).
