using TSharpVision.Constants;
using Xunit;

namespace TSharpVision.Tests.Core;

/// <summary>What of a key event is typed text, and what is a shortcut that only carries its character.</summary>
public sealed class PrintableTextTests
{
    private const uint Shift = Keys.kbShift, Ctrl = Keys.kbCtrlShift, Alt = Keys.kbAltShift, Meta = Keys.kbMetaShift;

    private static KeyDownEvent Key(string text, uint modifiers) => new()
    {
        keyCode = text.Length == 1 && text[0] < 0x80 ? text[0] : (ushort)0,
        charScan = new CharScanType(text.Length == 1 && text[0] < 0x80 ? text[0] : (ushort)0),
        text = text,
        controlKeyState = modifiers,
    };

    [Theory]
    [InlineData("2", Ctrl)]
    [InlineData("]", Ctrl)]
    [InlineData("\\", Ctrl)]
    [InlineData(" ", Ctrl)]
    [InlineData("@", Ctrl | Shift)]
    [InlineData("c", Meta)]
    [InlineData("C", Meta | Shift)]
    [InlineData("c", Meta | Ctrl)]
    [InlineData("c", Meta | Alt)]
    [InlineData("5", Ctrl | Keys.kbNumState | Keys.kbCapsState)]
    public void AShortcutTypesNothingAndKeepsItsText(string text, uint modifiers)
    {
        KeyDownEvent key = Key(text, modifiers);
        Assert.Equal(string.Empty, KeyText.PrintableText(key));
        Assert.Equal(string.Empty, KeyText.PrintableText(key, includeTab: true));
        Assert.Equal(text, key.text);
        key.text = string.Empty;   // a driver that reports only the character code
        Assert.Equal(string.Empty, KeyText.PrintableText(key));
        Assert.Equal(string.Empty, KeyText.PrintableText(key, extendedLegacy: false));
    }

    [Theory]
    [InlineData("a", 0u)]
    [InlineData("A", Shift)]
    [InlineData("2", Keys.kbNumState | Keys.kbCapsState)]
    // AltGr: Ctrl+Alt, or Alt alone where a driver has removed the Ctrl that Windows adds.
    [InlineData("@", Ctrl | Alt)]
    [InlineData("{", Ctrl | Alt | Shift)]
    [InlineData("€", Ctrl | Alt)]
    [InlineData("[", Alt)]
    // Layouts and dead keys, whatever is still held; composition and input methods.
    [InlineData("ě", 0u)]
    [InlineData("ř", Ctrl)]
    [InlineData("é", Meta)]
    [InlineData("e\u0301", Ctrl)]
    [InlineData("日本", Ctrl)]
    [InlineData("ab", Meta)]
    [InlineData("\U0001F600", Meta)]
    public void TextIsTyped(string text, uint modifiers) => Assert.Equal(text, KeyText.PrintableText(Key(text, modifiers)));
}
