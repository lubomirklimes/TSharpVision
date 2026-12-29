using System.Globalization;
using TSharpVision.Constants;
using Xunit;

namespace TSharpVision.Tests.Core;

/// <summary>The input trace must not tell what is typed unless it was asked to.</summary>
public sealed class InputTraceRedactionTests
{
    private static TEvent Event(ushort what, ushort code, string text = "", byte scan = 0, uint modifiers = 0, CharScanType? charScan = null)
    {
        var ev = new TEvent { What = what };
        ev.keyDown.keyCode = code;
        ev.keyDown.charScan = charScan ?? new CharScanType(code);
        ev.keyDown.text = text;
        ev.keyDown.raw_scanCode = scan;
        ev.keyDown.controlKeyState = modifiers;
        return ev;
    }

    // Everything in a line but the event kind and the modifiers.
    private static void AssertTellsNothing(TEvent ev)
    {
        string line = InputTrace.FormatEvent(ev, showText: false);
        string expected = string.Create(CultureInfo.InvariantCulture,
            $"what=0x{ev.What:X4}({(ev.What == Events.evKeyUp ? "evKeyUp" : "evKeyDown")}) key=<withheld> control=0x{ev.keyDown.controlKeyState:X8}");
        Assert.Equal(expected, line);
        Assert.Equal(line, InputTrace.FormatEvent(ev));   // the default of a process that did not ask
    }

    [Fact]
    public void EveryPrintableCharacterIsWithheldInPressAndRelease()
    {
        for (int c = 0x20; c < 0x250; c++)
        {
            if (c is >= 0x7F and < 0xA0) continue;
            string text = ((char)c).ToString();
            ushort code = c < 0x100 ? (ushort)c : (ushort)0;
            AssertTellsNothing(Event(Events.evKeyDown, code, text, scan: 0x1E));
            AssertTellsNothing(Event(Events.evKeyDown, 0, text));
            if (code == 0) continue;
            AssertTellsNothing(Event(Events.evKeyUp, code, scan: 0x1E));
            AssertTellsNothing(Event(Events.evKeyDown, (ushort)(0x1E00 | code), scan: 0x1E));      // scan and character packed
            AssertTellsNothing(Event(Events.evKeyDown, code, charScan: default(CharScanType)));    // Command on a Mac
        }
    }

    [Fact]
    public void OtherWaysToTypeAreWithheld()
    {
        AssertTellsNothing(Event(Events.evKeyDown, 0, "日本語"));
        AssertTellsNothing(Event(Events.evKeyDown, 0, "e\u0301", modifiers: Keys.kbCtrlShift | Keys.kbAltShift));
        AssertTellsNothing(Event(Events.evKeyDown, 0, scan: 0x0D));                                // a dead key
        AssertTellsNothing(Event(Events.evKeyUp, 0, scan: 0x0D));
        AssertTellsNothing(Event(Events.evKeyDown, Keys.kbSpace));
        AssertTellsNothing(Event(Events.evKeyUp, 0));                                              // the release of "ě"
        const uint altGr = Keys.kbCtrlShift | Keys.kbAltShift;
        AssertTellsNothing(Event(Events.evKeyDown, Keys.kbAlt3, scan: 4, modifiers: altGr));       // AltGr+3, an accent
        foreach (ushort code in new[] { Keys.kbAltQ, Keys.kbAlt3, Keys.kbAltMinus, Keys.kbCtrlQ })
            foreach (uint held in new[] { altGr, Keys.kbAltShift, 0u })
                AssertTellsNothing(Event(Events.evKeyUp, code, modifiers: held));
        TEvent seven = Event(Events.evKeyUp, Keys.kbKeypad7);                                      // macOS: no NumLock
        KeypadKeys.Normalize(ref seven);
        Assert.Equal(Keys.kbHome, seven.keyDown.keyCode);
        AssertTellsNothing(seven);
        for (ushort key = Keys.kbKeypad0; key < Keys.kbKeypadEnter; key += 0x100)
        {
            AssertTellsNothing(Event(Events.evKeyDown, key, "7", scan: 0x47));
            AssertTellsNothing(Event(Events.evKeyUp, key, scan: 0x47));
        }
    }

    [Theory]
    [InlineData(Keys.kbF10)]
    [InlineData(Keys.kbCtrlC)]
    [InlineData(Keys.kbAltX)]
    [InlineData(Keys.kbEnter)]
    [InlineData(Keys.kbTab)]
    [InlineData(Keys.kbBack)]
    [InlineData(Keys.kbCtrlBack)]
    [InlineData(Keys.kbHome)]
    [InlineData(Keys.kbCtrlShiftIns)]
    public void KeysThatDoNotTypeAreNamed(ushort key) =>
        Assert.Contains($"kc=0x{key:X4}", InputTrace.FormatEvent(Event(Events.evKeyDown, key, scan: 0x10), showText: false));

    [Fact]
    public void TheTraceThatWasAskedForTellsTheText()
    {
        string line = InputTrace.FormatEvent(Event(Events.evKeyDown, 'a', "a", scan: 0x1E), showText: true);
        Assert.Contains("kc=0x0061", line);
        Assert.Contains("text=\"a\"", line);
        Assert.False(InputTrace.ShowsText);
        Assert.Equal("TSHARPVISION_TRACE_INPUT_TEXT", InputTrace.TextEnvironmentVariable);
    }
}
