using System.Globalization;
using TSharpVision.Constants;
using TSharpVision.ResourceCompiler;

namespace TSharpVision.DialogDesigner.Metadata;

/// <summary>The groups the key picker shows.</summary>
public enum KeyFamily
{
    /// <summary>No shortcut (the <c>key=</c> attribute is left out).</summary>
    None,
    /// <summary>F1–F12.</summary>
    Function,
    /// <summary>Shift+F1–Shift+F12.</summary>
    ShiftFunction,
    /// <summary>Ctrl+F1–Ctrl+F12.</summary>
    CtrlFunction,
    /// <summary>Alt+F1–Alt+F12.</summary>
    AltFunction,
    /// <summary>Alt+A–Alt+Z.</summary>
    AltLetter,
    /// <summary>Ctrl+A–Ctrl+Z.</summary>
    CtrlLetter,
    /// <summary>Tab, Shift+Tab, Enter, Esc.</summary>
    Navigation,
    /// <summary>Ctrl+Ins, Shift+Ins, Ctrl+Del, Shift+Del, Alt+Back.</summary>
    Editing,
}

/// <summary>
/// One key a <c>.trc</c> file can name: <see cref="Name"/> is the text written in
/// <c>key="…"</c>, <see cref="Display"/> the readable form, <see cref="Code"/> the
/// runtime key code the compiler stores and <c>TMenuView</c>/<c>TStatusLine</c> compare.
/// </summary>
public sealed record KeyEntry(string Name, string Display, KeyFamily Family, ushort Code)
{
    /// <summary>The Shift, Ctrl and Alt bits the name contains.</summary>
    public uint Modifiers
    {
        get
        {
            uint m = 0;
            if (Name.StartsWith("Shift+", StringComparison.Ordinal)) m |= Keys.kbShift;
            if (Name.StartsWith("Ctrl+", StringComparison.Ordinal)) m |= Keys.kbCtrlShift;
            if (Name.StartsWith("Alt+", StringComparison.Ordinal)) m |= Keys.kbAltShift;
            return m;
        }
    }
}

/// <summary>What a captured key press means for a <c>.trc</c> key.</summary>
public sealed record KeyCapture(KeyEntry Entry, string Pressed, string Problem, string Note)
{
    /// <summary>True when the press can be stored: it is a key the compiler accepts.</summary>
    public bool IsValid => Entry != null;
}

/// <summary>
/// The keys menu items and status items can use, taken from the resource compiler
/// itself: the names are exactly <see cref="CommandIds.KeyNames"/> and the codes come from
/// <see cref="CommandIds.TryResolveKey"/>, the resolver <c>svrc</c> uses. Nothing here
/// adds a name the compiler would reject. The compiler's names are matched without
/// regard to case, as the compiler does.
/// </summary>
public static class KeyCatalog
{
    private static readonly Lazy<IReadOnlyList<KeyEntry>> _all = new(Build);

    /// <summary>Every key the compiler accepts, grouped by family, in picker order.</summary>
    public static IReadOnlyList<KeyEntry> All => _all.Value;

    /// <summary>The families in picker order (<see cref="KeyFamily.None"/> first).</summary>
    public static IReadOnlyList<KeyFamily> Families { get; } =
    [
        KeyFamily.None, KeyFamily.Function, KeyFamily.ShiftFunction, KeyFamily.CtrlFunction, KeyFamily.AltFunction,
        KeyFamily.AltLetter, KeyFamily.CtrlLetter, KeyFamily.Navigation, KeyFamily.Editing,
    ];

    /// <summary>The readable name of a family.</summary>
    public static string FamilyName(KeyFamily family) => family switch
    {
        KeyFamily.None          => "No shortcut",
        KeyFamily.Function      => "Function keys",
        KeyFamily.ShiftFunction => "Shift+function keys",
        KeyFamily.CtrlFunction  => "Ctrl+function keys",
        KeyFamily.AltFunction   => "Alt+function keys",
        KeyFamily.AltLetter     => "Alt+letter",
        KeyFamily.CtrlLetter    => "Ctrl+letter",
        KeyFamily.Navigation    => "Navigation",
        KeyFamily.Editing       => "Editing",
        _                       => family.ToString(),
    };

    /// <summary>The keys of one family, in picker order.</summary>
    public static IReadOnlyList<KeyEntry> InFamily(KeyFamily family) => All.Where(e => e.Family == family).ToList();

    /// <summary>The entry named <paramref name="text"/> (any case, surrounding blanks ignored), or null.</summary>
    public static KeyEntry Find(string text)
    {
        text = text?.Trim();
        if (string.IsNullOrEmpty(text)) return null;
        return All.FirstOrDefault(e => string.Equals(e.Name, text, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The entry the compiler stores as <paramref name="code"/>, or null.</summary>
    public static KeyEntry FromCode(ushort code) => code == Keys.kbNoKey ? null : All.FirstOrDefault(e => e.Code == code);

    /// <summary>
    /// A note for keys that dialogs or the program use themselves, so a shortcut on them
    /// only works where nothing takes the key first; null for other keys.
    /// </summary>
    public static string UsageNote(KeyEntry entry) => entry?.Code switch
    {
        Keys.kbTab or Keys.kbShiftTab => "Dialogs move the focus with this key; it reaches the menu or status line only where no dialog is active.",
        Keys.kbEnter                  => "Dialogs and list boxes use Enter themselves; it reaches the menu or status line only where nothing takes it.",
        Keys.kbEsc                    => "Dialogs and menus close with Esc; it reaches the menu or status line only where nothing takes it.",
        Keys.kbF10                    => "F10 opens the menu bar in the default status line of a program.",
        Keys.kbAltX                   => "Alt+X is the usual Exit shortcut of a program.",
        _                             => null,
    };

    /// <summary>
    /// Interprets a key press for the capture: the key the compiler would store, or why
    /// the press cannot be stored. A press of a modifier alone is not a key (null).
    /// </summary>
    public static KeyCapture Interpret(in KeyDownEvent key)
    {
        if (key.keyCode == Keys.kbNoKey && string.IsNullOrEmpty(key.text) && key.charScan.charCode == 0) return null;

        uint held = key.controlKeyState & (Keys.kbShift | Keys.kbCtrlShift | Keys.kbAltShift);
        var entry = FromCode(key.keyCode);
        if (entry != null)
        {
            uint extra = held & ~entry.Modifiers;
            string note = extra == 0 ? UsageNote(entry)
                : $"{ModifierText(extra).TrimEnd('+')} was also held: the program compares the key code only, so the shortcut is {entry.Display}.";
            return new KeyCapture(entry, ModifierText(extra) + entry.Display, null, note);
        }

        string pressed = Describe(key);
        string problem = IsCharacter(key)
            ? "A plain character cannot be a shortcut in a .trc file; use Alt or Ctrl with a letter, or a function key."
            : "The resource compiler has no name for this key, so a .trc file cannot store it.";
        return new KeyCapture(null, pressed, problem, null);
    }

    /// <summary>A readable name for any key press (also keys the compiler cannot name).</summary>
    public static string Describe(in KeyDownEvent key)
    {
        var entry = FromCode(key.keyCode);
        if (entry != null) return entry.Display;
        uint held = key.controlKeyState & (Keys.kbShift | Keys.kbCtrlShift | Keys.kbAltShift);
        if (OtherKeys.TryGetValue(key.keyCode, out string name))
        {
            // The names of combined codes (Ctrl+Left …) already say which modifier they need.
            uint named = 0;
            if (name.Contains("Shift+", StringComparison.Ordinal)) named |= Keys.kbShift;
            if (name.Contains("Ctrl+", StringComparison.Ordinal)) named |= Keys.kbCtrlShift;
            if (name.Contains("Alt+", StringComparison.Ordinal)) named |= Keys.kbAltShift;
            return ModifierText(held & ~named) + name;
        }
        if (IsCharacter(key))
        {
            string text = !string.IsNullOrEmpty(key.text) ? key.text : ((char)key.charScan.charCode).ToString();
            return ModifierText(held & ~Keys.kbShift) + "'" + text + "'";
        }
        return ModifierText(held) + "key code 0x" + key.keyCode.ToString("X4", CultureInfo.InvariantCulture);
    }

    private static bool IsCharacter(in KeyDownEvent key)
        => !string.IsNullOrEmpty(key.text) || key.charScan.charCode >= 32 && key.charScan.charCode != 127
           && !OtherKeys.ContainsKey(key.keyCode);

    private static string ModifierText(uint mods)
        => ((mods & Keys.kbCtrlShift) != 0 ? "Ctrl+" : string.Empty)
           + ((mods & Keys.kbAltShift) != 0 ? "Alt+" : string.Empty)
           + ((mods & Keys.kbShift) != 0 ? "Shift+" : string.Empty);

    // Names for key codes the compiler cannot store, only to tell the user what was pressed.
    private static readonly Dictionary<ushort, string> OtherKeys = new()
    {
        [Keys.kbHome] = "Home", [Keys.kbEnd] = "End", [Keys.kbPgUp] = "Page Up", [Keys.kbPgDn] = "Page Down",
        [Keys.kbUp] = "Up", [Keys.kbDown] = "Down", [Keys.kbLeft] = "Left", [Keys.kbRight] = "Right",
        [Keys.kbIns] = "Insert", [Keys.kbDel] = "Delete", [Keys.kbBack] = "Backspace", [Keys.kbSpace] = "Space",
        [Keys.kbCtrlBack] = "Ctrl+Backspace", [Keys.kbCtrlEnter] = "Ctrl+Enter", [Keys.kbAltSpace] = "Alt+Space",
        [Keys.kbCtrlShiftIns] = "Ctrl+Shift+Insert", [Keys.kbCtrlShiftDel] = "Ctrl+Shift+Delete",
        [Keys.kbCtrlLeft] = "Ctrl+Left", [Keys.kbCtrlRight] = "Ctrl+Right", [Keys.kbCtrlHome] = "Ctrl+Home",
        [Keys.kbCtrlEnd] = "Ctrl+End", [Keys.kbCtrlPgUp] = "Ctrl+Page Up", [Keys.kbCtrlPgDn] = "Ctrl+Page Down",
        [Keys.kbCtrlPrtSc] = "Ctrl+Print Screen", [Keys.kbAltMinus] = "Alt+-", [Keys.kbAltEqual] = "Alt+=",
        [Keys.kbAlt0] = "Alt+0", [Keys.kbAlt1] = "Alt+1", [Keys.kbAlt2] = "Alt+2", [Keys.kbAlt3] = "Alt+3",
        [Keys.kbAlt4] = "Alt+4", [Keys.kbAlt5] = "Alt+5", [Keys.kbAlt6] = "Alt+6", [Keys.kbAlt7] = "Alt+7",
        [Keys.kbAlt8] = "Alt+8", [Keys.kbAlt9] = "Alt+9", [Keys.kbGrayMinus] = "Keypad -", [Keys.kbGrayPlus] = "Keypad +",
    };

    private static IReadOnlyList<KeyEntry> Build()
    {
        var entries = new List<KeyEntry>();
        foreach (string name in CommandIds.KeyNames)
        {
            if (!CommandIds.TryResolveKey(name, out ushort code) || code == Keys.kbNoKey) continue;
            entries.Add(new KeyEntry(name, Readable(name), FamilyOf(name), code));
        }
        return entries.OrderBy(e => Array.IndexOf(Families.ToArray(), e.Family))
                      .ThenBy(e => SortKey(e.Name), StringComparer.Ordinal)
                      .ToList();
    }

    private static KeyFamily FamilyOf(string name)
    {
        int plus = name.IndexOf('+');
        string mod = plus < 0 ? string.Empty : name[..plus];
        string key = plus < 0 ? name : name[(plus + 1)..];
        bool function = key.Length >= 2 && key[0] == 'F' && key[1..].All(char.IsDigit);
        bool letter = key.Length == 1 && char.IsLetter(key[0]);
        return (mod, function, letter) switch
        {
            ("", true, _)       => KeyFamily.Function,
            ("Shift", true, _)  => KeyFamily.ShiftFunction,
            ("Ctrl", true, _)   => KeyFamily.CtrlFunction,
            ("Alt", true, _)    => KeyFamily.AltFunction,
            ("Alt", _, true)    => KeyFamily.AltLetter,
            ("Ctrl", _, true)   => KeyFamily.CtrlLetter,
            _ when key is "Tab" or "Enter" or "Esc" => KeyFamily.Navigation,
            _                   => KeyFamily.Editing,
        };
    }

    // F2 before F10; letters in order; the few other keys in a fixed, readable order.
    private static string SortKey(string name)
    {
        int plus = name.IndexOf('+');
        string key = plus < 0 ? name : name[(plus + 1)..];
        if (key.Length >= 2 && key[0] == 'F' && int.TryParse(key[1..], NumberStyles.None, CultureInfo.InvariantCulture, out int n))
            return n.ToString("D2", CultureInfo.InvariantCulture);
        int fixedOrder = Array.IndexOf(FixedOrder, name);
        return fixedOrder >= 0 ? "~" + fixedOrder.ToString("D2", CultureInfo.InvariantCulture) : key;
    }

    private static readonly string[] FixedOrder =
        { "Tab", "Shift+Tab", "Enter", "Esc", "Ctrl+Ins", "Shift+Ins", "Ctrl+Del", "Shift+Del", "Alt+Back" };

    /// <summary>The readable form of a compiler key name (Ins → Insert, Back → Backspace …).</summary>
    public static string Readable(string name)
    {
        int plus = name.IndexOf('+');
        string prefix = plus < 0 ? string.Empty : name[..(plus + 1)];
        string key = plus < 0 ? name : name[(plus + 1)..];
        key = key switch
        {
            "Ins"  => "Insert",
            "Del"  => "Delete",
            "Back" => "Backspace",
            "Esc"  => "Escape",
            _      => key,
        };
        return prefix + key;
    }
}
