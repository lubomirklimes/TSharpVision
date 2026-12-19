using TSharpVision.Constants;

namespace TSharpVision.Samples.AotDemo;

/// <summary>
/// The deterministic self-check behind <c>--smoke</c> and <c>--script</c>. It is driven by the application's idle
/// passes: each pass that finds the input queue empty runs the next step, which checks the composed screen or the
/// application's state and then queues the input for the following step. Nothing waits on time, and no step depends
/// on a visible desktop: the screen it reads is the application's own buffer, the same with every driver.
/// The compiled help and resource files are checked when the self-check is created, before the application starts,
/// and again through the user interface: F1 help and its links, and the dialog loaded from the resource file.
/// </summary>
internal sealed class SelfCheck
{
    public const string TypedName = "Žluťoučký kůň";
    public const string TypedGreeting = "Native AOT";

    // Every step finishes on its first idle pass; this only bounds a run that stopped making progress.
    private const int MaxIdlePasses = 10_000;
    private const int MaxUnwindPasses = 200;

    private readonly string _driver;
    private string _driverType = "none"; // while the application runs: afterwards the framework has released it
    private readonly string _language;
    private readonly bool _injectFailure;
    private readonly DemoAssets _assets;
    private readonly List<(bool Ok, string Text, Area Area)> _results = [];
    private int _step;
    private int _idlePasses;
    private int _unwindPasses;
    private bool _quitPosted;
    private uint _acceptedOptions;

    private enum Area { Ui, Help, Resource }

    public SelfCheck(string driver, string language, DemoAssets assets, bool injectFailure = false)
    {
        _injectFailure = injectFailure;
        _driver = driver;
        _language = language;
        _assets = assets;
        CheckFiles();
    }

    public bool Passed => _results.Count > 0 && _results.TrueForAll(r => r.Ok) && _step == Steps;
    private const int Steps = 14;

    // The files themselves, read through THelpFile and TResourceFile.
    private void CheckFiles()
    {
        THelpFile help = _assets.Help;
        Check(Area.Help, $"{DemoAssets.HelpRelativePath} is a UTF-16 (format 2) help file with topics 0 to 3",
            help.formatVersion == THelpFile.FormatV2Utf16);
        List<string> contents = _assets.TopicLines(AotDemoHelpCtx.Contents);
        Check(Area.Help, "topic 0 starts with its title \"AotDemo help\"", contents.Count > 0 && contents[0].Trim() == "AotDemo help");
        Check(Area.Help, "topic 0 links to topics 2 and 3",
            _assets.CrossReferences(AotDemoHelpCtx.Contents).SequenceEqual([AotDemoHelpCtx.UnicodeWindow, AotDemoHelpCtx.ResourceDialog]));
        Check(Area.Help, "the index (topic 1) links to topics 0, 2 and 3",
            _assets.CrossReferences(AotDemoHelpCtx.Index).SequenceEqual(
                [AotDemoHelpCtx.Contents, AotDemoHelpCtx.UnicodeWindow, AotDemoHelpCtx.ResourceDialog]));
        List<string> target = _assets.TopicLines(_assets.CrossReferences(AotDemoHelpCtx.Contents)[^1]);
        Check(Area.Help, "the second link of topic 0 leads to the topic titled \"Resource dialog\"",
            target.Count > 0 && target[0].Trim() == "Resource dialog");

        Check(Area.Resource, $"{DemoAssets.ResourceFileName} string AotDemo_About is \"Native AOT with an explicit driver.\"",
            _assets.Strings.TryGetValue("AotDemo_About", out string? about) && about == "Native AOT with an explicit driver.");
        Check(Area.Resource, $"string table \"{DemoAssets.StringsKey}\" has 2 strings", _assets.Strings.Count == 2);
        TDialog dialog = _assets.LoadDialog();
        try
        {
            Check(Area.Resource, $"\"{DemoAssets.DialogKey}\" is a TDialog titled \"Greeting\"", dialog.title == "Greeting");
            TInputLine? input = AotDemoApp.Find<TInputLine>(dialog);
            Check(Area.Resource, "its input line has the filter validator from the .trc", input?.Validator is TFilterValidator);
            TCheckBoxes? boxes = AotDemoApp.Find<TCheckBoxes>(dialog);
            Check(Area.Resource, "its check boxes have the two items from the .trc",
                boxes is { Strings: ["Remember the name", "Show a greeting"] });
            var commands = new List<ushort>();
            dialog.ForEachView(view => { if (view is TButton button) commands.Add(button.Command); });
            commands.Sort();
            Check(Area.Resource, "its buttons send cmOK and cmCancel", commands.SequenceEqual([Views.cmOK, Views.cmCancel]));
        }
        finally
        {
            dialog.ShutDown();
        }
    }

    public void Step(AotDemoApp app)
    {
        if (++_idlePasses > MaxIdlePasses)
        {
            Fail("the self-check stopped making progress");
            Environment.Exit(1);
        }

        if (_results.Exists(r => !r.Ok))
        {
            Unwind(app);
            return;
        }

        switch (_step)
        {
            case 0: // startup: menu bar, status line, Unicode window
                _driverType = TDisplay.driver?.GetType().Name ?? "none";
                Check("menu bar shows File, Demo and Help",
                    Contains(app.ScreenRow(0), "File") && Contains(app.ScreenRow(0), "Demo") && Contains(app.ScreenRow(0), "Help"));
                Check("status line shows Alt+X Exit", Contains(app.ScreenRow(app.ScreenHeight - 1), "Alt+X Exit"));
                Check("Czech text is on screen", Contains(app.ScreenText(), AotDemoApp.CzechSample));
                Check("wide CJK text is on screen", Contains(app.ScreenText(), AotDemoApp.WideSample));
                Check("Greek and Cyrillic text is on screen", Contains(app.ScreenText(), AotDemoApp.ScriptSample));
                Check("status line shows F1 Help", Contains(app.ScreenRow(app.ScreenHeight - 1), "F1 Help"));
                Check("the active driver is the one TSharpVisionRuntime.UseDriver constructed",
                    DriverChoice.Constructed is { } constructed && ReferenceEquals(TDisplay.driver, constructed));
                Key(Keys.kbF1, '\0');
                break;

            case 1: // F1 opens the topic of the focused Unicode window
                Check(Area.Help, "F1 opened a help window", app.HelpWindow != null);
                Check(Area.Help, "it shows the Unicode window topic (context-sensitive help)",
                    Contains(app.ScreenText(), "The Unicode window shows text"));
                Key(Keys.kbEnter, '\r');          // its only link: back to the contents
                break;

            case 2:
                Check(Area.Help, "Enter followed the link to the contents", Contains(app.ScreenText(), "This help file is compiled by svhc"));
                Key(Keys.kbTab, '\t');            // second link
                Key(Keys.kbEnter, '\r');
                break;

            case 3:
                Check(Area.Help, "Tab and Enter followed the second link",
                    Contains(app.ScreenText(), "Demo > Resource dialog loads the dialog"));
                Key(Keys.kbBack, '\b');
                break;

            case 4:
                Check(Area.Help, "Backspace went back to the contents", Contains(app.ScreenText(), "This help file is compiled by svhc"));
                Key(Keys.kbEsc, '\x1B');
                break;

            case 5:
                Check(Area.Help, "Esc closed the help window", app.HelpWindow == null && !Contains(app.ScreenText(), "AotDemo help"));
                Command(AotDemoCmd.ResourceDialog);
                break;

            case 6: // the dialog deserialized from aotdemo.tvr
                Check(Area.Resource, "the resource dialog is modal and shows its stored title and text",
                    app.InModalView && Contains(app.ScreenText(), "Greeting")
                    && Contains(app.ScreenText(), "This dialog was loaded from aotdemo.tvr."));
                foreach (char c in TypedGreeting) Type(c);
                Key(Keys.kbTab, '\t');
                Key(Keys.kbSpace, ' ');
                Key(Keys.kbEnter, '\r');
                break;

            case 7:
                Check(Area.Resource, "the resource dialog returned OK", app.LastGreetingResult == Views.cmOK);
                Check(Area.Resource, $"its input line kept \"{TypedGreeting}\" (got \"{app.Greeting.Name}\")",
                    app.Greeting.Name == TypedGreeting);
                Check(Area.Resource, $"its first check box is set (got 0x{app.Greeting.Options:X})", app.Greeting.Options == 1);
                Command(AotDemoCmd.Settings);
                break;

            case 8: // first settings dialog is open: type a Czech name, toggle the first check box, accept
                Check("settings dialog is modal", app.InModalView);
                Check("dialog shows its title and localized buttons",
                    Contains(app.ScreenText(), "Settings")
                    && Contains(app.ScreenText(), Plain(TSharpVisionIntl.Get("Btn_OK", "~O~K")))
                    && Contains(app.ScreenText(), Plain(TSharpVisionIntl.Get("Btn_Cancel", "~C~ancel"))));
                if (_injectFailure) Fail("injected failure (--inject-failure) while the dialog is open");
                foreach (char c in TypedName) Type(c);
                Key(Keys.kbTab, '\t');
                Key(Keys.kbSpace, ' ');
                Key(Keys.kbEnter, '\r');
                break;

            case 9: // dialog accepted
                Check("dialog returned OK", app.LastSettingsResult == Views.cmOK);
                Check($"input line kept \"{TypedName}\" (got \"{app.Settings.Name}\")", app.Settings.Name == TypedName);
                Check($"check boxes are Mouse+Sound (got 0x{app.Settings.Options:X})",
                    app.Settings.Options == (DemoSettings.Mouse | DemoSettings.Sound));
                _acceptedOptions = app.Settings.Options;
                Command(AotDemoCmd.Settings);
                break;

            case 10: // second dialog shows the accepted value; cancel it after a change
                Check("reopened dialog shows the accepted name", Contains(app.ScreenText(), TypedName));
                Key(Keys.kbTab, '\t');
                Key(Keys.kbSpace, ' ');
                Key(Keys.kbEsc, '\x1B');
                break;

            case 11: // cancel leaves the settings unchanged
                Check("dialog returned Cancel", app.LastSettingsResult == Views.cmCancel);
                Check("cancel kept the accepted values",
                    app.Settings.Name == TypedName && app.Settings.Options == _acceptedOptions);
                Command(AotDemoCmd.About);
                break;

            case 12: // message box
                Check("message box is modal and shows its text",
                    app.InModalView && Contains(app.ScreenText(), "Native AOT with an explicit driver."));
                Key(Keys.kbEnter, '\r');
                break;

            case 13: // shut down
                Check("message box returned OK", app.LastAboutResult == Views.cmOK);
                Command(Views.cmQuit);
                _quitPosted = true;
                break;

            default:
                return;
        }
        _step++;
    }

    // After a failure: close modal views with Esc, then quit, so the driver shuts down normally.
    private void Unwind(AotDemoApp app)
    {
        if (++_unwindPasses > MaxUnwindPasses) Environment.Exit(1);
        if (app.InModalView) Key(Keys.kbEsc, '\x1B');
        else if (!_quitPosted)
        {
            Command(Views.cmQuit);
            _quitPosted = true;
        }
    }

    public void Report(TextWriter output) => output.Write(ReportText());

    public string ReportText()
    {
        var text = new System.Text.StringBuilder();
        string runtime = IsNativeAot() ? "Native AOT" : "JIT";
        text.AppendLine($"AotDemo self-check: driver {_driver}, language {_language}, runtime {runtime}, "
                        + $"driver type {_driverType}");
        text.AppendLine($"  help file:     {_assets.HelpPath}");
        text.AppendLine($"  resource file: {_assets.ResourcePath}");
        foreach (var (ok, line, area) in _results)
            text.AppendLine($"  {(ok ? "PASS" : "FAIL")}  {(area == Area.Ui ? "" : area == Area.Help ? "[help] " : "[resource] ")}{line}");
        text.AppendLine($"Checks: {_results.Count} ({Count(Area.Ui)} interface, {Count(Area.Help)} help, {Count(Area.Resource)} resource)");
        text.AppendLine(Passed ? $"PASSED ({_results.Count} checks)" : $"FAILED (step {_step} of {Steps})");
        return text.ToString();
    }

    // A PublishAot project under dotnet run reports RuntimeFeature.IsDynamicCodeSupported (and IsDynamicCodeCompiled)
    // false as well, so neither tells the JIT from Native AOT. An assembly has no file location only in a Native AOT
    // (or single-file) executable, and that empty location is exactly what is asked here.
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("SingleFile", "IL3000",
        Justification = "The empty location under Native AOT is the signal being read.")]
    private static bool IsNativeAot() => string.IsNullOrEmpty(typeof(SelfCheck).Assembly.Location);

    private void Check(string what, bool ok) => _results.Add((ok, what, Area.Ui));
    private void Check(Area area, string what, bool ok) => _results.Add((ok, what, area));
    private void Fail(string what) => _results.Add((false, what, Area.Ui));
    private int Count(Area area) => _results.Count(r => r.Area == area);

    private static bool Contains(string haystack, string needle) => haystack.Contains(needle, StringComparison.Ordinal);
    private static string Plain(string label) => label.Replace("~", string.Empty, StringComparison.Ordinal);

    private static void Command(ushort command)
    {
        var ev = new TEvent { What = Events.evCommand };
        ev.message.command = command;
        TEventQueue.Enqueue(ev);
    }

    private static void Key(ushort keyCode, char charCode)
    {
        var ev = new TEvent { What = Events.evKeyDown };
        ev.keyDown.keyCode = keyCode;
        ev.keyDown.charScan.charCode = (byte)charCode;
        if (charCode >= ' ') ev.keyDown.text = charCode.ToString();
        TEventQueue.Enqueue(ev);
    }

    private static void Type(char c)
    {
        var ev = new TEvent { What = Events.evKeyDown };
        if (c < 0x80)
        {
            ev.keyDown.keyCode = c;
            ev.keyDown.charScan.charCode = (byte)c;
        }
        ev.keyDown.text = c.ToString();
        TEventQueue.Enqueue(ev);
    }
}
