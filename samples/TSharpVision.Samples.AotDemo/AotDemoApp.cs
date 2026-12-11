using TSharpVision.Constants;

namespace TSharpVision.Samples.AotDemo;

internal static class AotDemoCmd
{
    public const ushort Settings = 1000;
    public const ushort Unicode = 1001;
    public const ushort About = 1002;
    public const ushort ResourceDialog = 1003;
}

/// <summary>What the settings dialog edits. Cancel leaves it unchanged.</summary>
internal sealed class DemoSettings
{
    public const uint Mouse = 0x1, Sound = 0x2, Backups = 0x4;

    public string Name { get; set; } = string.Empty;
    public uint Options { get; set; } = Sound;
}

/// <summary>Values of the resource dialog, kept when it is accepted.</summary>
internal sealed class GreetingValues
{
    public string Name { get; set; } = string.Empty;
    public uint Options { get; set; }
}

/// <summary>
/// An ordinary TApplication: menu bar, status line, a window with Unicode text, an editable dialog, a dialog loaded
/// from a compiled resource file, F1 help from a compiled help file and a message box. Nothing here is specific to
/// Native AOT; the driver was chosen before this class was constructed.
/// </summary>
internal sealed class AotDemoApp : TApplication
{
    public const string CzechSample = "Příliš žluťoučký kůň úpěl ďábelské ódy.";
    public const string WideSample = "漢字 かな カタカナ";
    // Hangul is left out: the SDL drivers' default font has no Hangul glyphs and would draw boxes.
    public const string ScriptSample = "Ελληνικά Русский Polski";

    private readonly SelfCheck? _check;
    private readonly DemoAssets _assets;
    private int _windowNumber;

    public DemoSettings Settings { get; } = new();
    public ushort LastSettingsResult { get; private set; }
    public ushort LastAboutResult { get; private set; }
    public GreetingValues Greeting { get; } = new();
    public ushort LastGreetingResult { get; private set; }
    public DemoAssets Assets => _assets;

    public AotDemoApp(DemoAssets assets, SelfCheck? check)
    {
        _assets = assets;
        _check = check;
        OpenUnicodeWindow();
    }

    public override TMenuBar InitMenuBar(TRect r)
    {
        r.b.y = r.a.y + 1;
        return new TMenuBar(r,
            new TSubMenu("~F~ile", Keys.kbAltF) +
                new TMenuItem("~S~ettings...", AotDemoCmd.Settings, Keys.kbF2, Views.hcNoContext, "F2") +
                TMenuItem.NewLine() +
                new TMenuItem("E~x~it", Views.cmQuit, Keys.kbAltX, Views.hcNoContext, "Alt+X") +
            new TSubMenu("~D~emo", Keys.kbAltD) +
                new TMenuItem("~U~nicode window", AotDemoCmd.Unicode, Keys.kbNoKey) +
                new TMenuItem("~S~ettings dialog", AotDemoCmd.Settings, Keys.kbNoKey) +
                new TMenuItem("~R~esource dialog...", AotDemoCmd.ResourceDialog, Keys.kbNoKey) +
            new TSubMenu("~H~elp", Keys.kbAltH) +
                new TMenuItem("~C~ontents", Views.cmHelp, Keys.kbF1, Views.hcNoContext, "F1") +
                new TMenuItem("~A~bout...", AotDemoCmd.About, Keys.kbNoKey));
    }

    public override TStatusLine InitStatusLine(TRect r)
    {
        r.a.y = r.b.y - 1;
        return new TStatusLine(r,
            new TStatusDef(0, 0xFFFF) +
            new TStatusItem("~F1~ Help", Keys.kbF1, Views.cmHelp) +
            new TStatusItem("~F2~ Settings", Keys.kbF2, AotDemoCmd.Settings) +
            new TStatusItem("~Alt+X~ Exit", Keys.kbAltX, Views.cmQuit));
    }

    public override void HandleEvent(ref TEvent ev)
    {
        base.HandleEvent(ref ev);
        if (ev.What != Events.evCommand) return;

        switch (ev.message.command)
        {
            case AotDemoCmd.Settings:
                ClearEvent(ref ev);
                LastSettingsResult = EditSettings();
                break;
            case AotDemoCmd.Unicode:
                ClearEvent(ref ev);
                OpenUnicodeWindow();
                break;
            case AotDemoCmd.ResourceDialog:
                ClearEvent(ref ev);
                LastGreetingResult = EditGreeting();
                break;
            case AotDemoCmd.About:
                ClearEvent(ref ev);
                LastAboutResult = MsgBox.MessageBox(DeskTop,
                    "\u0003TSharpVision AotDemo\n\u0003" + _assets.String("AotDemo_About"),
                    MsgBox.mfInformation | MsgBox.mfOKButton);
                break;
        }
    }

    /// <summary>F1 help (the framework's cmHelp dispatch) reads the compiled help file.</summary>
    public override THelpFile GetHelpFile() => _assets.Help;

    public override void Idle()
    {
        base.Idle();
        _check?.Step(this);
    }

    private void OpenUnicodeWindow()
    {
        if (DeskTop is null) return;
        var window = new TWindow(new TRect(2, 1, 52, 10), "Unicode", (ushort)++_windowNumber)
        {
            helpCtx = AotDemoHelpCtx.UnicodeWindow,
        };
        window.Insert(new TStaticText(new TRect(2, 1, 48, 7),
            CzechSample + "\n" + WideSample + "\n" + ScriptSample + "\n© € ✓ → ½"));
        DeskTop.Insert(window);
    }

    private ushort EditSettings()
    {
        if (DeskTop is null) return Views.cmCancel;

        var dialog = new TDialog(new TRect(0, 0, 46, 13), "Settings");
        dialog.options |= Views.ofCentered;

        var name = new TInputLine(new TRect(3, 3, 42, 4), 60) { Data = Settings.Name };
        dialog.Insert(name);
        dialog.Insert(new TLabel(new TRect(2, 2, 20, 3), "~N~ame / Jméno:", name));

        var options = new TCheckBoxes(new TRect(3, 6, 42, 9),
            new TSItem("~M~ouse", new TSItem("~S~ound / Zvuk", new TSItem("~B~ackups / Zálohy", null))))
        {
            value = Settings.Options,
        };
        dialog.Insert(options);
        dialog.Insert(new TLabel(new TRect(2, 5, 20, 6), "~O~ptions:", options));

        dialog.Insert(new TButton(new TRect(10, 10, 21, 12), TSharpVisionIntl.Get("Btn_OK", "~O~K"),
            Views.cmOK, ButtonConstants.bfDefault));
        dialog.Insert(new TButton(new TRect(24, 10, 36, 12), TSharpVisionIntl.Get("Btn_Cancel", "~C~ancel"),
            Views.cmCancel, ButtonConstants.bfNormal));
        dialog.SelectNext(false);

        ushort result;
        try
        {
            result = DeskTop.ExecView(dialog);
            if (result == Views.cmOK)
            {
                Settings.Name = name.Data;
                Settings.Options = options.value;
            }
        }
        finally
        {
            dialog.ShutDown();
        }
        return result;
    }

    // The dialog comes from the resource file each time, with its controls and validator as svrc stored them.
    private ushort EditGreeting()
    {
        if (DeskTop is null) return Views.cmCancel;

        TDialog dialog = _assets.LoadDialog();
        dialog.options |= Views.ofCentered;
        dialog.helpCtx = AotDemoHelpCtx.ResourceDialog;
        TInputLine? name = Find<TInputLine>(dialog);
        TCheckBoxes? options = Find<TCheckBoxes>(dialog);
        if (name != null) name.Data = Greeting.Name;
        if (options != null) options.value = Greeting.Options;
        dialog.SelectNext(false);

        ushort result;
        try
        {
            result = DeskTop.ExecView(dialog);
            if (result == Views.cmOK)
            {
                Greeting.Name = name?.Data ?? string.Empty;
                Greeting.Options = options?.value ?? 0;
            }
        }
        finally
        {
            dialog.ShutDown();
        }
        return result;
    }

    internal static T? Find<T>(TGroup group) where T : TView
    {
        T? found = null;
        group.ForEachView(view => { if (view is T match) found ??= match; });
        return found;
    }

    /// <summary>The help window on the desktop, or null.</summary>
    public THelpWindow? HelpWindow => DeskTop is null ? null : Find<THelpWindow>(DeskTop);

    /// <summary>The visible text of screen row <paramref name="y"/>, one entry per cluster.</summary>
    public string ScreenRow(int y)
    {
        var text = new System.Text.StringBuilder(size.x);
        Span<TScreenChar> cells = buffer!.Data.Slice(y * size.x, size.x);
        foreach (TScreenChar cell in cells)
        {
            if (cell.Kind == TScreenCellKind.Trail) continue;
            text.Append(cell.GetText());
        }
        return text.ToString();
    }

    public string ScreenText()
    {
        var all = new System.Text.StringBuilder();
        for (int y = 0; y < size.y; y++) all.Append(ScreenRow(y)).Append('\n');
        return all.ToString();
    }

    public int ScreenHeight => size.y;

    public bool InModalView => TopView() is { } top && top != this && top is not TDeskTop;
}
