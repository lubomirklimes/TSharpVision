// TV20-R6c: one synthetic secret, followed from the keys to every place where the framework writes something down.
#pragma warning disable TSVAUTO001
using System.Globalization;
using System.Text;
using TSharpVision.Automation;
using TSharpVision.Constants;
using TSharpVision.Semantics;
using TSharpVision.Tests.Infrastructure;
using Xunit;

namespace TSharpVision.Tests.Automation;

[Collection("NonParallel")]
public sealed class SecretCanaryTests : IDisposable
{
    private const string Canary = "Kx7-canary-žluť-Q92";
    private const ushort HistoryId = 231;

    private readonly DriverScope _driver = new(100, 40);
    private readonly ClipboardServiceScope _scope = new();
    private readonly InMemoryClipboardService _clipboard = new();
    private readonly TProgram _app;
    private readonly TDialog _dialog = new(new TRect(2, 2, 62, 30), "Sign in");
    private readonly TInputLine _pin = new(new TRect(14, 4, 40, 5), 80) { PasswordChar = '*' };
    private readonly StringBuilder _written = new();

    public SecretCanaryTests()
    {
        StreamableRegistration.RegisterAll();
        TEventQueue.Resume();
        TEventQueue.ClearPosted();
        ClipboardService.Current = _clipboard;
        _app = new TProgram();
        _dialog.Insert(_pin);
        _dialog.Insert(new TLabel(new TRect(2, 4, 13, 5), "~P~in:", _pin));
        _dialog.Insert(new THistory(new TRect(40, 4, 43, 5), _pin, HistoryId));
        _dialog.Insert(new TButton(new TRect(2, 10, 14, 12), "~O~K", Views.cmOK, 0));
        _app.DeskTop!.Insert(_dialog);
        _pin.Select();
    }

    public void Dispose()
    {
        _app.ShutDown();
        TEventQueue.ClearPosted();
        _scope.Dispose();
        _driver.Dispose();
    }

    // One key of the secret has a line of its own in the trace, so each line is checked, and not only the whole text.
    private void Type(char c)
    {
        int start = _written.Length;
        Press(c < 0x80 ? c : (ushort)0, c.ToString());
        string[] lines = _written.ToString(start, _written.Length - start).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(["what=0x0010(evKeyDown) key=<withheld> control=0x00000000", "what=0x0080(evKeyUp) key=<withheld> control=0x00000000"],
            lines.Select(l => l.TrimEnd()));
    }

    private void Press(ushort code, string text = "", uint modifiers = 0)
    {
        var ev = new TEvent { What = Events.evKeyDown };
        ev.keyDown.keyCode = code;
        ev.keyDown.charScan = new CharScanType(code);
        ev.keyDown.text = text;
        ev.keyDown.controlKeyState = modifiers;
        _written.AppendLine(InputTrace.FormatEvent(ev));
        _app.HandleEvent(ref ev);
        ev = new TEvent { What = Events.evKeyUp };
        ev.keyDown.keyCode = code;
        ev.keyDown.charScan = new CharScanType(code);
        _written.AppendLine(InputTrace.FormatEvent(ev));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATypedSecretIsWrittenNowhere(bool shownAgain)
    {
        foreach (char c in Canary) Type(c);
        Assert.Equal(Canary, _pin.Data);
        Press(Keys.kbHome, modifiers: Keys.kbShift);
        Press(Keys.kbCtrlC, modifiers: Keys.kbCtrlShift);
        Press(Keys.kbCtrlX, modifiers: Keys.kbCtrlShift);
        if (shownAgain) _pin.PasswordChar = null;

        // Automation: the snapshot, actions that succeed, are refused or fail, and their messages.
        var automation = new TAutomation(_app);
        AutomationSnapshot s = automation.Capture();
        foreach (AutomationNode n in s.Root.DescendantsAndSelf())
            _written.AppendLine(CultureInfo.InvariantCulture, $"{n}|{n.Name}|{n.Value}|{n.DataKey}|{n.AssignedName}|{n.ItemCount}|{n.States}|{n.Actions}");
        AutomationNode pin = s.FindAll(AutomationRole.InputLine).Single();
        Assert.True(pin.Has(AutomationStates.Password));
        foreach (string text in new[] { Canary, Canary + "\n", Canary + "\uD800", new string('x', 90) + Canary })
        {
            AutomationResult result = automation.Perform(pin.Id, AutomationActions.SetText, text);
            _written.AppendLine(result.ToString()).AppendLine(result.Message);
        }
        _written.AppendLine(automation.Perform(pin.Id, AutomationActions.Invoke, Canary).ToString());
        _written.AppendLine(automation.PerformVerified(pin, AutomationActions.Focus).ToString());

        // The accepted values of a history, the semantic snapshot and its dump, and a stream.
        Message(Views.cmReleasedFocus);
        Message(Views.cmRecordHistory);
        for (ushort i = 0; i < THistoryList.Count(HistoryId); i++) _written.AppendLine(THistoryList.Str(HistoryId, i));
        SemanticSnapshot snapshot = new SemanticSnapshotBuilder().Capture(_app);
        _written.AppendLine(SemanticTextDump.Format(snapshot));
        foreach (SemanticNode n in snapshot.Nodes)
        {
            _written.AppendLine(CultureInfo.InvariantCulture, $"{n.Content?.Text}|{n.Content?.Value}");
            foreach (SemanticPart p in snapshot.PartsOf(n)) _written.AppendLine(CultureInfo.InvariantCulture, $"{p.Text}|{p.Detail}");
        }
        using var stream = new MemoryStream();
        new Opstream(stream).WritePointer(_dialog).Flush();
        byte[] bytes = stream.ToArray();
        _written.AppendLine(Encoding.UTF8.GetString(bytes)).AppendLine(Encoding.Unicode.GetString(bytes)).AppendLine(Encoding.Unicode.GetString(bytes.AsSpan(1)));
        _written.AppendLine(_clipboard.GetText());

        string written = _written.ToString();
        foreach (string part in new[] { Canary, Canary[..5], "canary", "žlu", "Q92" })
            Assert.False(written.Contains(part, StringComparison.OrdinalIgnoreCase), "a part of the synthetic secret was written");
        Assert.Contains("TInputLine", written);   // the places were really read
        Assert.Contains("<withheld>", written);
    }

    private void Message(ushort command)
    {
        var ev = new TEvent { What = Events.evBroadcast };
        ev.message.command = command;
        ev.message.infoPtr = _pin;
        _dialog.HandleEvent(ref ev);
    }
}
