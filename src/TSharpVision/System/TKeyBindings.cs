using TSharpVision.Constants;

namespace TSharpVision;

/// <summary>
/// The keys of one program that mean a command, beside the keys of its menus, its status line and its controls. See
/// <see cref="TProgram.KeyBindings"/>.
/// </summary>
/// <remarks>
/// <para>
/// A binding is a key with its Shift, Ctrl, Alt and Meta state, as an <c>evKeyDown</c> event reports them, and one command.
/// Several keys may mean the same command. A letter is given as a character in either case, or as the Ctrl or Alt key code
/// of that letter; Shift counts only as a modifier. Left and right modifier keys and the lock keys are not told apart.
/// </para>
/// <para>
/// A focused editor, input line or terminal view asks for the commands it carries out itself (<c>cmCut</c>, <c>cmCopy</c>,
/// <c>cmPaste</c>, <c>cmUndo</c>, <c>cmRedo</c>, <c>cmSelectAll</c>), also inside a dialog. A key that no view has used
/// then becomes its command as a menu shortcut does: only if the command is enabled, and not while a dialog runs. A key
/// that types text in a control is never taken from it.
/// </para>
/// <para>
/// On macOS a new program has Command+C, X, V, A, Z and Shift+Command+Z; elsewhere the table is empty. Use it on the
/// thread of the event loop.
/// </para>
/// </remarks>
public sealed class TKeyBindings
{
    // The key and its modifiers in one number, each in its one form (see Chord).
    private readonly Dictionary<uint, ushort> _commands = new();

    internal TKeyBindings(bool macDefaults)
    {
        if (!macDefaults) return;
        Bind('C', Keys.kbMetaShift, Views.cmCopy);
        Bind('X', Keys.kbMetaShift, Views.cmCut);
        Bind('V', Keys.kbMetaShift, Views.cmPaste);
        Bind('A', Keys.kbMetaShift, Views.cmSelectAll);
        Bind('Z', Keys.kbMetaShift, Views.cmUndo);
        Bind('Z', Keys.kbMetaShift | Keys.kbShift, Views.cmRedo);
    }

    /// <summary>How many keys are bound.</summary>
    public int Count => _commands.Count;

    /// <summary>Lets a key mean a command. A key that is bound already gets the new command.</summary>
    /// <param name="keyCode">A key code, or an ASCII character such as <c>'S'</c>.</param>
    /// <param name="modifiers">The modifiers held, such as <see cref="Keys.kbMetaShift"/>. For a function or cursor key these include the ones its code names, as in
    /// <c>Bind(Keys.kbCtrlF5, Keys.kbCtrlShift, command)</c>.</param>
    /// <param name="command">The command, not zero.</param>
    /// <exception cref="ArgumentOutOfRangeException">The key code or the command is zero.</exception>
    public void Bind(ushort keyCode, uint modifiers, ushort command)
    {
        ArgumentOutOfRangeException.ThrowIfZero(keyCode);
        ArgumentOutOfRangeException.ThrowIfZero(command);
        _commands[Chord(keyCode, modifiers)] = command;
    }

    /// <summary>Removes the binding of a key and returns whether there was one.</summary>
    public bool Unbind(ushort keyCode, uint modifiers) => _commands.Remove(Chord(keyCode, modifiers));

    /// <summary>Removes every binding.</summary>
    public void Clear() => _commands.Clear();

    /// <summary>Finds the command of a pressed key.</summary>
    public bool TryGetCommand(in KeyDownEvent key, out ushort command)
    {
        command = 0;
        return _commands.Count != 0 && key.keyCode != 0
            && _commands.TryGetValue(Chord(key.keyCode, key.controlKeyState), out command);
    }

    private static uint Chord(ushort keyCode, uint modifiers)
    {
        uint chord = 0;
        if ((modifiers & Keys.kbShift) != 0) chord |= 1u << 16;
        if ((modifiers & Keys.kbCtrlShift) != 0) chord |= 1u << 17;
        if ((modifiers & Keys.kbAltShift) != 0) chord |= 1u << 18;
        if ((modifiers & Keys.kbMetaShift) != 0) chord |= 1u << 19;

        // One form for a letter or digit, however the modifiers have changed its key code. That code implies the modifier.
        if (keyCode is >= Keys.kbCtrlA and <= Keys.kbCtrlZ)
        {
            keyCode = (ushort)('A' + (keyCode - Keys.kbCtrlA));
            chord |= 1u << 17;
        }
        else if (KeyboardCompatibility.AltCharacter(keyCode) is var alt and not '\0')
        {
            keyCode = char.ToUpperInvariant(alt);
            chord |= 1u << 18;
        }
        else if (keyCode is >= 'a' and <= 'z')
            keyCode -= 'a' - 'A';
        return chord | keyCode;
    }
}
