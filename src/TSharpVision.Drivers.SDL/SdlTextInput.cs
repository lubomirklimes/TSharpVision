using TSharpVision.Constants;

namespace TSharpVision.Drivers.SDL;

// SDL text commits have no associated physical key identity. Only ASCII text
// can supply a legacy identity; Unicode remains exclusively in the text field.
internal static class SdlTextInput
{
    internal static TEvent CreateEvent(string text, uint modifiers)
    {
        TEvent ev = default;
        ev.What = Events.evKeyDown;
        if (text.Length > 0 && text[0] <= 0x7F)
        {
            ev.keyDown.keyCode = text[0];
            ev.keyDown.charScan.charCode = (byte)text[0];
        }
        ev.keyDown.text = text;
        ev.keyDown.controlKeyState = modifiers;
        return ev;
    }

    /// <summary>How a native key press is published, decided from its keycode and modifiers alone.</summary>
    /// <remarks>
    /// <paramref name="ctrlAltIsAltGr"/>: Windows takes Ctrl + Left Alt for AltGr too and commits the layout's text for it. SDL
    /// commits no text for that chord on Linux.
    /// <paramref name="macAltKeys"/>: on a Mac the Option keys that are Alt (<see cref="SdlOptionKeys"/>); null elsewhere.
    /// </remarks>
    internal static SdlKeyIntent Classify(uint keycode, ushort modifierState, bool ctrlAltIsAltGr, ushort? macAltKeys = null)
    {
        if (IsKeypadTextKey(keycode)) return SdlKeyIntent.KeypadText;
        if (keycode < 0x20 || keycode > 0x7E) return SdlKeyIntent.Shortcut;
        bool leftAlt = (modifierState & SdlKeyTranslator.SDL_KMOD_LALT) != 0;
        bool rightAlt = (modifierState & SdlKeyTranslator.SDL_KMOD_RALT) != 0;
        bool control = (modifierState & SdlKeyTranslator.SDL_KMOD_CTRL) != 0;
        if (macAltKeys is ushort altKeys)
        {
            // macOS gives a key with Command to the application's shortcuts and commits no text for it.
            if ((modifierState & SdlKeyTranslator.SDL_KMOD_GUI) != 0) return SdlKeyIntent.Shortcut;
            if ((modifierState & altKeys) != 0) return SdlKeyIntent.Shortcut;
            if (leftAlt) return control ? SdlKeyIntent.Shortcut : SdlKeyIntent.TextOrShortcut; // both Option keys type
        }
        if (leftAlt) return ctrlAltIsAltGr && control && !rightAlt ? SdlKeyIntent.TextOrShortcut : SdlKeyIntent.Shortcut;
        // Right Alt is AltGr on layouts that have one and an ordinary Alt elsewhere. Windows adds a
        // synthetic Left Ctrl for AltGr, which SDL may or may not have removed. Neither form says
        // which it is; only whether the layout commits text does.
        // Windows takes a Right Ctrl beside it for part of AltGr, too.
        if (rightAlt && (ctrlAltIsAltGr || (modifierState & SdlKeyTranslator.SDL_KMOD_RCTRL) == 0)) return SdlKeyIntent.TextOrShortcut;
        return control || rightAlt ? SdlKeyIntent.Shortcut : SdlKeyIntent.Text;
    }

    /// <summary>
    /// Whether the current layout gives a letter or digit key an AltGr character that is no letter or digit, as
    /// Czech QWERTZ, Slovak and Hungarian give the number row dead accents: such a chord is never an Alt shortcut, also
    /// when no text follows. Where the layout has nothing SDL answers 0; a letter or digit is not counted either.
    /// </summary>
    internal static bool HasAltGrSymbol(SDL3.SDL.Scancode key, Func<SDL3.SDL.Scancode, SDL3.SDL.Keymod, uint> keymap) =>
        key is >= SDL3.SDL.Scancode.A and <= SDL3.SDL.Scancode.Alpha0
        && IsSymbol(keymap(key, SDL3.SDL.Keymod.Mode), keymap(key, SDL3.SDL.Keymod.None));

    internal static uint KeyOfLayout(SDL3.SDL.Scancode key, SDL3.SDL.Keymod modifiers) =>
        (uint)SDL3.SDL.GetKeyFromScancode(key, modifiers, false);

    internal static bool IsSymbol(uint altGr, uint plain) =>
        altGr != plain && altGr is > 0x20 and < 0x40000000 && !(altGr < 0x80 && char.IsAsciiLetterOrDigit((char)altGr));

    // The keypad digits and decimal separator. Whether they type is decided by the platform and layout, not by the
    // NumLock bit SDL reports: macOS has no NumLock and commits digits with SDL_KMOD_NUM clear. The operators and
    // Enter keep their identities whatever text follows.
    private static bool IsKeypadTextKey(uint keycode) => keycode is >= 0x40000059 and <= 0x40000063;
}

internal enum SdlKeyIntent
{
    /// <summary>Published at once with its translated identity.</summary>
    Shortcut,
    /// <summary>Left to the text commit that follows.</summary>
    Text,
    /// <summary>Left to the text commit; an Alt shortcut if none has come by the repeat or release.</summary>
    TextOrShortcut,
    /// <summary>
    /// A keypad digit or decimal key. Its text commit, when the layout produces one, follows the press in the same
    /// SDL event drain and is published as one press carrying both the keypad identity and the text. Without a
    /// commit the identity alone is published, at the latest when that drain ends.
    /// </summary>
    KeypadText,
}
