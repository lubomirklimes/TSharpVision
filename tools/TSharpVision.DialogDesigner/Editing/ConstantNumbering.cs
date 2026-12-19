using TSharpVision.DialogDesigner.Metadata;

namespace TSharpVision.DialogDesigner.Editing;

/// <summary>
/// Where automatic numbering of new commands and help contexts starts. A designer
/// preference of the running session (Options ▸ Constant numbering), never written to the
/// script and kept in no other file: the <c>.trc</c> grammar has no place for it, and the
/// numbers it produces are ordinary <c>const</c> values.
/// <para>
/// Use it to keep the script's constants in the range the application reserved for them
/// (for example commands from 2000 when the application's own code uses 1000-1999). The
/// designer cannot see constants defined elsewhere in the application, so a value it
/// proposes is free in the script only.
/// </para>
/// </summary>
/// <param name="CommandStart">First command value to allocate; null: <see cref="IdentifierCatalog.FirstUserCommand"/>.</param>
/// <param name="HelpContextStart">First help-context value to allocate; null: <see cref="IdentifierCatalog.FirstUserHelpContext"/>.</param>
public sealed record ConstantNumbering(int? CommandStart = null, int? HelpContextStart = null)
{
    /// <summary>Numbering from the first values TSharpVision leaves to applications.</summary>
    public static ConstantNumbering Default { get; } = new();

    /// <summary>The first value to allocate for <paramref name="category"/> (never below the reserved values).</summary>
    public int StartFor(ConstantCategory category) => category switch
    {
        ConstantCategory.Command     => Math.Max(IdentifierCatalog.FirstUserCommand, CommandStart ?? IdentifierCatalog.FirstUserCommand),
        ConstantCategory.HelpContext => Math.Max(IdentifierCatalog.FirstUserHelpContext, HelpContextStart ?? IdentifierCatalog.FirstUserHelpContext),
        _                            => 1,
    };
}
