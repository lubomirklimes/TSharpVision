using TSharpVision.Constants;
using TSharpVision.ResourceCompiler;

namespace TSharpVision.DialogDesigner.Metadata;

/// <summary>What a named constant of a script stands for.</summary>
public enum ConstantCategory
{
    /// <summary>A command code (<c>command=</c> of buttons, menu items, status items).</summary>
    Command,

    /// <summary>A help context (<c>help</c> of dialogs and controls).</summary>
    HelpContext,

    /// <summary>Anything else; the script does not use it as a command or help context.</summary>
    Other,
}

/// <summary>A built-in identifier the compiler resolves without a <c>const</c> declaration.</summary>
public sealed record BuiltinIdentifier(string Name, int Value, ConstantCategory Category, string Description);

/// <summary>
/// The identifiers a script can name without declaring them, and the numeric rules of
/// command and help-context values.
/// <para>
/// The built-in command names are exactly the ones the resource compiler resolves
/// (<see cref="CommandIds.BuiltinNames"/>, values from <see cref="CommandIds.TryResolve"/>),
/// and the only built-in help-context name the compiler accepts is <c>hcNoContext</c>.
/// The framework command list (values a document command must not reuse) refers to the
/// TSharpVision constants, so it follows the runtime.
/// </para>
/// </summary>
public static class IdentifierCatalog
{
    /// <summary>Smallest valid command or help-context value.</summary>
    public const int MinValue = 0;

    /// <summary>Largest valid command or help-context value: TView and TMenuItem store them as <c>ushort</c>.</summary>
    public const int MaxValue = ushort.MaxValue;

    /// <summary>First command code an application may use (<see cref="Commands.cmFirstUserCommand"/>; 0–99 are reserved).</summary>
    public const int FirstUserCommand = Commands.cmFirstUserCommand;

    /// <summary>First help context free for applications: 0 is <c>hcNoContext</c>, 1 is <c>hcDragging</c>.</summary>
    public const int FirstUserHelpContext = Views.hcDragging + 1;

    private static readonly Dictionary<string, string> CommandDescriptions = new(StringComparer.Ordinal)
    {
        ["cmValid"]   = "Validation query (no command)",
        ["cmQuit"]    = "Quit the application",
        ["cmClose"]   = "Close the window",
        ["cmHelp"]    = "Show help",
        ["cmOK"]      = "OK: accept the dialog",
        ["cmCancel"]  = "Cancel the dialog",
        ["cmYes"]     = "Yes answer",
        ["cmNo"]      = "No answer",
        ["cmDefault"] = "Press the default button",
        ["cmNext"]    = "Next window",
        ["cmPrev"]    = "Previous window",
        ["cmZoom"]    = "Zoom the window",
        ["cmResize"]  = "Move or resize the window",
        ["cmCut"]     = "Cut to the clipboard",
        ["cmCopy"]    = "Copy to the clipboard",
        ["cmPaste"]   = "Paste from the clipboard",
        ["cmUndo"]    = "Undo",
        ["cmSave"]    = "Save",
        ["cmSaveAs"]  = "Save as",
        ["cmOpen"]    = "Open",
        ["cmNew"]     = "New",
    };

    /// <summary>The built-in commands the compiler resolves, ordered by value then name.</summary>
    public static IReadOnlyList<BuiltinIdentifier> BuiltinCommands { get; } =
        CommandIds.BuiltinNames
            .Select(name =>
            {
                CommandIds.TryResolve(name, null, out ushort code);
                return new BuiltinIdentifier(name, code, ConstantCategory.Command,
                                             CommandDescriptions.TryGetValue(name, out var d) ? d : string.Empty);
            })
            .OrderBy(b => b.Value).ThenBy(b => b.Name, StringComparer.Ordinal)
            .ToList();

    /// <summary>The built-in help contexts the compiler resolves by name.</summary>
    public static IReadOnlyList<BuiltinIdentifier> BuiltinHelpContexts { get; } = new[]
    {
        new BuiltinIdentifier("hcNoContext", Views.hcNoContext, ConstantCategory.HelpContext, "No help context"),
    };

    public static bool IsBuiltinCommand(string name) => CommandIds.TryResolve(name ?? string.Empty, null, out _);

    public static bool IsBuiltinHelpContext(string name) => name == "hcNoContext";

    /// <summary>
    /// Command codes the TSharpVision framework itself uses at or above
    /// <see cref="FirstUserCommand"/> (dialogs, editors, file dialogs). Everything below
    /// <see cref="FirstUserCommand"/> is reserved as a whole.
    /// </summary>
    public static IReadOnlyList<(string Name, int Value)> FrameworkCommands { get; } = new (string, int)[]
    {
        ("cmFileFocused", Views.cmFileFocused), ("cmFileDoubleClicked", Views.cmFileDoubleClicked),
        ("cmOutlineItemSelected", Views.cmOutlineItemSelected),
        ("cmCharLeft", Views.cmCharLeft), ("cmCharRight", Views.cmCharRight), ("cmWordLeft", Views.cmWordLeft),
        ("cmWordRight", Views.cmWordRight), ("cmLineStart", Views.cmLineStart), ("cmLineEnd", Views.cmLineEnd),
        ("cmLineUp", Views.cmLineUp), ("cmLineDown", Views.cmLineDown), ("cmPageUp", Views.cmPageUp),
        ("cmPageDown", Views.cmPageDown), ("cmTextStart", Views.cmTextStart), ("cmTextEnd", Views.cmTextEnd),
        ("cmNewLine", Views.cmNewLine), ("cmBackSpace", Views.cmBackSpace), ("cmDelChar", Views.cmDelChar),
        ("cmDelWord", Views.cmDelWord), ("cmDelStart", Views.cmDelStart), ("cmDelEnd", Views.cmDelEnd),
        ("cmDelLine", Views.cmDelLine), ("cmInsMode", Views.cmInsMode), ("cmStartSelect", Views.cmStartSelect),
        ("cmHideSelect", Views.cmHideSelect), ("cmIndentMode", Views.cmIndentMode), ("cmUpdateTitle", Views.cmUpdateTitle),
        ("cmInsertText", Views.cmInsertText), ("cmDelWordLeft", Views.cmDelWordLeft), ("cmSelectAll", Views.cmSelectAll),
        ("cmFileOpen", Views.cmFileOpen), ("cmFileReplace", Views.cmFileReplace), ("cmFileClear", Views.cmFileClear),
        ("cmFileInit", Views.cmFileInit), ("cmChangeDir", Views.cmChangeDir), ("cmRevert", Views.cmRevert),
        ("cmFileSelect", Views.cmFileSelect), ("cmDirSelection", Views.cmDirSelection),
        ("cmWindowListMinimize", Views.cmWindowListMinimize),
    };

    /// <summary>The framework command using <paramref name="value"/>, or null (values below 100 count as reserved).</summary>
    public static string FrameworkCommandAt(int value)
    {
        foreach (var (name, v) in FrameworkCommands)
            if (v == value) return name;
        return null;
    }

    /// <summary>
    /// The naming convention: <c>cm</c> or <c>hc</c> followed by an upper-case letter,
    /// digit or underscore. A hint only; it never decides what is valid.
    /// </summary>
    public static ConstantCategory? CategoryFromName(string name)
    {
        if (name is not { Length: > 2 }) return null;
        bool next = char.IsUpper(name[2]) || char.IsDigit(name[2]) || name[2] == '_';
        if (!next) return null;
        if (name.StartsWith("cm", StringComparison.Ordinal)) return ConstantCategory.Command;
        if (name.StartsWith("hc", StringComparison.Ordinal)) return ConstantCategory.HelpContext;
        return null;
    }

    /// <summary>User-facing name of a category.</summary>
    public static string DisplayName(ConstantCategory c) => c switch
    {
        ConstantCategory.Command     => "Command",
        ConstantCategory.HelpContext => "Help context",
        _                            => "Other",
    };
}
