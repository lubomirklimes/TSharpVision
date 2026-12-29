using TSharpVision.Constants;

namespace TSharpVision.Drivers.SDL;

/// <summary>Tracks stable SDL logical key identities so ordinary releases can match presses.</summary>
/// <remarks>
/// Everything is keyed by the native SDL keycode of the key that is down, never by the text it
/// produced. A release reports exactly the identity its published press reported: the translated
/// identity, the identity of its ASCII text commit, or none for a Unicode text commit. A key whose
/// press was never published has no release.
/// </remarks>
internal sealed class SdlHeldKeyTracker
{
    private readonly Dictionary<uint, KeyDownEvent> _held = new();
    private readonly List<uint> _order = new();
    // Keys that are down while their press is still left to a text commit.
    private readonly HashSet<uint> _unpublished = new();
    // AltGr chords (Right Alt, or on Windows Ctrl and Left Alt) held back until it is known whether the layout turns them into text.
    private readonly Dictionary<uint, KeyDownEvent> _deferred = new();
    // Chords that turned out to be ordinary Alt shortcuts; their repeats are shortcuts too.
    private readonly HashSet<uint> _chords = new();
    // The one keypad press waiting for the text commit that may follow it in the same drain.
    private uint? _keypadKey;
    private KeyDownEvent _keypadPress;
    private uint? _awaitingText;
    // The last key press was published as an Alt or Command shortcut of a Mac, and SDL may still send its text.
    private bool _shortcutMayCommit;

    /// <summary>
    /// Whether the rules of Windows layouts apply: Ctrl + Left Alt is AltGr, and a chord whose AltGr character is a dead
    /// accent has no text of its own. Elsewhere SDL reports AltGr as a modifier of its own (Linux) or commits text (macOS).
    /// </summary>
    internal bool WindowsLayouts { get; set; } = OperatingSystem.IsWindows();
    internal Func<SDL3.SDL.Scancode, SDL3.SDL.Keymod, uint>? KeymapForTesting { get; set; }

    /// <summary>On a Mac the modifier bits of the Option keys that are Alt; null on other systems.</summary>
    internal ushort? MacAltKeys { get; set; } = OperatingSystem.IsMacOS() ? SdlKeyTranslator.SDL_KMOD_LALT : null;

    /// <summary>Asks SDL which Option keys are Alt. Without a window, and for a key without Option, there is nothing to ask.</summary>
    internal void ReadOptionKeys(ushort modifierState, bool attached)
    {
        if (attached && MacAltKeys.HasValue && (modifierState & SdlKeyTranslator.SDL_KMOD_ALT) != 0) MacAltKeys = SdlOptionKeys.Current();
    }

    /// <summary>
    /// Whether this text commit belongs to the key press just published as an Alt shortcut. SDL sends the text of a key right
    /// after its press and, on a Mac, also for Option chords; one key is not to be a shortcut and a character. A press has
    /// one commit at most, so a later one is typed.
    /// </summary>
    public bool TakeTextOfShortcut()
    {
        bool taken = _shortcutMayCommit;
        _shortcutMayCommit = false;
        return taken;
    }

    /// <summary>See <see cref="SdlTextInput.HasAltGrSymbol"/>. Without a window there is no layout to ask.</summary>
    internal bool HasAltGrSymbol(SDL3.SDL.Scancode key, bool attached) =>
        WindowsLayouts && (attached || KeymapForTesting != null)
        && SdlTextInput.HasAltGrSymbol(key, KeymapForTesting ?? SdlTextInput.KeyOfLayout);

    /// <summary>Whether a keypad press is waiting to learn whether it types.</summary>
    public bool HasPendingKeypadPress => _keypadKey.HasValue;

    /// <summary>Records a native key press; returns true when <paramref name="ev"/> is to be published now.</summary>
    /// <remarks>
    /// The caller publishes any waiting keypad press (<see cref="TryTakePendingKeypadPress"/>) first.
    /// <paramref name="altGrSymbol"/>: the layout has a character for this key with AltGr, which may be a dead accent.
    /// </remarks>
    public bool KeyDown(uint keycode, ushort modifierState, out TEvent ev, bool altGrSymbol = false)
    {
        _shortcutMayCommit = false;
        bool translated = SdlKeyTranslator.TryTranslate(keycode, modifierState, '\0', out ev);
        // A key without a translation can only ever be published by its text.
        SdlKeyIntent intent = translated ? SdlTextInput.Classify(keycode, modifierState, WindowsLayouts, MacAltKeys) : SdlKeyIntent.Text;

        if (intent == SdlKeyIntent.KeypadText)
        {
            // A repeat waits like the first press: each is followed by its own commit or by none.
            _keypadKey = keycode;
            _keypadPress = ev.keyDown;
            _awaitingText = keycode;
            ev = default;
            return false;
        }

        // The pure translator turns Alt plus punctuation into text; only a real shortcut may be deferred.
        if (intent == SdlKeyIntent.TextOrShortcut && (altGrSymbol || ev.keyDown.text.Length != 0)) intent = SdlKeyIntent.Text;

        if (intent == SdlKeyIntent.TextOrShortcut)
        {
            // The text commit of a press precedes its repeat, so a repeat that finds the chord
            // still waiting proves the layout produced no text: it is an ordinary Alt shortcut.
            if (_deferred.Remove(keycode)) _chords.Add(keycode);
            if (_chords.Contains(keycode)) intent = SdlKeyIntent.Shortcut;
            else if (!_held.ContainsKey(keycode)) _deferred[keycode] = ev.keyDown;
        }

        // On a Mac SDL commits the text of an Option chord, with Shift applied; the translator only knows the key's own character.
        if (intent == SdlKeyIntent.Shortcut && ev.keyDown.text.Length != 0 && MacAltKeys is ushort alt && (modifierState & alt) != 0
            && (modifierState & (SdlKeyTranslator.SDL_KMOD_CTRL | SdlKeyTranslator.SDL_KMOD_GUI)) == 0) intent = SdlKeyIntent.Text;

        if (intent == SdlKeyIntent.Shortcut)
        {
            _awaitingText = null;
            bool command = MacAltKeys.HasValue && (modifierState & SdlKeyTranslator.SDL_KMOD_GUI) != 0;
            if (command && ev.keyDown.text.Length != 0)
            {
                // Command+C is the key C with Meta: it types nothing, and its character is no shortcut letter of a control.
                ev.keyDown.text = string.Empty;
                ev.keyDown.charScan.charCode = 0;
            }
            _shortcutMayCommit = keycode is >= 0x20 and <= 0x7E && MacAltKeys is ushort altKeys && (command || (modifierState & altKeys) != 0);
            _unpublished.Remove(keycode);
            _deferred.Remove(keycode);
            if (!_held.ContainsKey(keycode))
            {
                _held.Add(keycode, ev.keyDown);
                _order.Add(keycode);
            }
            return true;
        }

        _awaitingText = keycode;
        if (!_held.ContainsKey(keycode)) _unpublished.Add(keycode);
        ev = default;
        return false;
    }

    /// <summary>
    /// Makes the awaited key release with the identity its text commit reported as the press. Returns the press
    /// to publish for the commit: the commit itself, or a waiting keypad press now carrying the committed text.
    /// </summary>
    public KeyDownEvent TextCommitted(KeyDownEvent text)
    {
        if (_awaitingText is not uint keycode) return text;
        _awaitingText = null;
        if (_keypadKey == keycode)
        {
            // One press carries the keypad identity and the text, so KeypadKeys.Normalize makes it the text and
            // never the cursor key. Its release reports the keypad identity the press reported.
            KeyDownEvent press = _keypadPress;
            press.text = text.text;
            press.controlKeyState = text.controlKeyState;
            _keypadKey = null;
            if (!_held.ContainsKey(keycode)) _order.Add(keycode);
            _held[keycode] = press;
            return press;
        }
        _unpublished.Remove(keycode);
        _deferred.Remove(keycode);
        // Unicode text reports no identity (keyCode 0); the key that typed it is still a held
        // key, and its release reports that same absence of identity.
        if (!_held.ContainsKey(keycode)) _order.Add(keycode);
        _held[keycode] = text;
        return text;
    }

    /// <summary>
    /// Takes a waiting keypad press that no text commit followed, because its event drain ended or another key
    /// event came first. It is published with its translated identity, which a release then reports.
    /// </summary>
    public bool TryTakePendingKeypadPress(out TEvent ev)
    {
        ev = default;
        if (_keypadKey is not uint keycode) return false;
        _keypadKey = null;
        if (_awaitingText == keycode) _awaitingText = null;
        ev.What = Events.evKeyDown;
        ev.keyDown = _keypadPress;
        if (!_held.ContainsKey(keycode)) _order.Add(keycode);
        _held[keycode] = _keypadPress;
        return true;
    }

    /// <summary>
    /// Releases a key. <paramref name="deferredPress"/> is a press that was held back for a text commit which
    /// never came (a Right Alt chord or a keypad key); it is published first when its <c>What</c> is set.
    /// </summary>
    public bool TryKeyUp(uint keycode, ushort modifierState, out TEvent deferredPress, out TEvent ev)
    {
        deferredPress = default;
        _shortcutMayCommit = false;
        if (_keypadKey == keycode) TryTakePendingKeypadPress(out deferredPress);
        if (_awaitingText == keycode) _awaitingText = null;
        _chords.Remove(keycode);
        uint state = SdlKeyTranslator.ToShiftState(modifierState);
        if (_deferred.Remove(keycode, out KeyDownEvent chord))
        {
            _unpublished.Remove(keycode);
            deferredPress.What = Events.evKeyDown;
            deferredPress.keyDown = chord;
            ev = MakeKeyUp(chord, state);
            return true;
        }
        if (_unpublished.Remove(keycode))
        {
            // No press was published (a dead key, a swallowed commit), so there is nothing to release.
            ev = default;
            return false;
        }
        if (!_held.Remove(keycode, out KeyDownEvent pressed))
        {
            // A key that was down before the driver saw it. Only a key whose press would have
            // carried its translated identity may release with it; a text key's layout keycode
            // is not an identity any press reports.
            if (!SdlKeyTranslator.TryTranslate(keycode, modifierState, '\0', out ev)
                || SdlTextInput.Classify(keycode, modifierState, WindowsLayouts, MacAltKeys) is not (SdlKeyIntent.Shortcut or SdlKeyIntent.KeypadText))
            {
                ev = default;
                return false;
            }
            pressed = ev.keyDown;
        }
        else
            _order.Remove(keycode);

        ev = MakeKeyUp(pressed, state);
        return true;
    }

    public IReadOnlyList<TEvent> ReleaseAll(uint controlKeyState)
    {
        _shortcutMayCommit = false;
        var releases = new List<TEvent>(_order.Count);
        foreach (uint keycode in _order)
            if (_held.TryGetValue(keycode, out KeyDownEvent pressed))
                releases.Add(MakeKeyUp(pressed, controlKeyState));
        _held.Clear();
        _order.Clear();
        _unpublished.Clear();
        _deferred.Clear();
        _chords.Clear();
        _keypadKey = null;
        _awaitingText = null;
        return releases;
    }

    private static TEvent MakeKeyUp(KeyDownEvent pressed, uint controlKeyState)
    {
        TEvent ev = default;
        ev.What = Events.evKeyUp;
        ev.keyDown.keyCode = pressed.keyCode;
        ev.keyDown.charScan = pressed.charScan;
        ev.keyDown.controlKeyState = controlKeyState;
        return ev;
    }
}
