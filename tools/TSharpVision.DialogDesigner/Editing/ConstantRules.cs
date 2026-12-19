using System.Globalization;
using TSharpVision.DialogDesigner.Metadata;
using TSharpVision.DialogDesigner.Model;
using TSharpVision.ResourceCompiler;

namespace TSharpVision.DialogDesigner.Editing;

/// <summary>A problem with the identifiers of a document (undefined, wrong kind …).</summary>
public sealed record IdentifierProblem(string Identifier, string Message);

/// <summary>
/// Validation and numbering rules of document constants.
/// <para>
/// A <c>.trc</c> constant is a 32-bit signed integer. Used as a command or help context
/// the compiler stores it in a <c>ushort</c>, so those categories must stay in 0–65535.
/// Commands 0–99 are reserved for TSharpVision (<see cref="IdentifierCatalog.FirstUserCommand"/>),
/// and the framework uses a few higher codes (editor and file-dialog commands); help
/// contexts 0 and 1 are <c>hcNoContext</c> and <c>hcDragging</c>.
/// </para>
/// <para>
/// Value rules apply to new and changed values only, so a legacy script whose constants
/// do not follow them stays editable (renaming such a constant is allowed).
/// </para>
/// </summary>
public static class ConstantRules
{
    /// <summary>Problems with a constant name; empty when it can be used.</summary>
    /// <param name="doc">The document.</param>
    /// <param name="name">The proposed name.</param>
    /// <param name="self">The constant being renamed (excluded from the duplicate check), or null.</param>
    public static List<string> CheckName(DesignDocument doc, string name, DesignConstItem self)
    {
        var problems = new List<string>();
        if (string.IsNullOrEmpty(name))
        {
            problems.Add("A name is required.");
            return problems;
        }
        if (!AstFormatter.IsIdentifier(name))
        {
            problems.Add($"'{name}' is not an identifier (a letter or _, then letters, digits or _).");
            return problems;
        }
        if (doc.Constants.Any(c => !ReferenceEquals(c, self) && string.Equals(c.Name, name, StringComparison.Ordinal)))
            problems.Add($"'{name}' is already defined.");
        if (self?.Name != name)
        {
            if (IdentifierCatalog.IsBuiltinCommand(name))
                problems.Add($"'{name}' is a built-in command; a constant of that name would hide it.");
            else if (IdentifierCatalog.IsBuiltinHelpContext(name))
                problems.Add($"'{name}' is a built-in help context; a constant of that name would hide it.");
        }
        return problems;
    }

    /// <summary>Problems with a value for a constant of <paramref name="category"/>; empty when it can be used.</summary>
    /// <param name="doc">The document.</param>
    /// <param name="value">The proposed value (checked against the 32-bit range first).</param>
    /// <param name="category">What the constant stands for.</param>
    /// <param name="self">The constant being changed (excluded from collision checks), or null.</param>
    public static List<string> CheckValue(DesignDocument doc, long value, ConstantCategory category, DesignConstItem self)
    {
        var problems = new List<string>();
        if (value < int.MinValue || value > int.MaxValue)
        {
            problems.Add($"{value} does not fit a .trc constant ({int.MinValue} to {int.MaxValue}).");
            return problems;
        }

        switch (category)
        {
            case ConstantCategory.Command:
                if (value < IdentifierCatalog.MinValue || value > IdentifierCatalog.MaxValue)
                    problems.Add($"A command must be between {IdentifierCatalog.MinValue} and {IdentifierCatalog.MaxValue} (TSharpVision commands are ushort).");
                else if (value < IdentifierCatalog.FirstUserCommand)
                    problems.Add($"Commands 0-{IdentifierCatalog.FirstUserCommand - 1} are reserved for TSharpVision (cmFirstUserCommand = {IdentifierCatalog.FirstUserCommand}).");
                else if (IdentifierCatalog.FrameworkCommandAt((int)value) is { } fw)
                    problems.Add($"{value} is the framework command {fw}.");
                break;

            case ConstantCategory.HelpContext:
                if (value < IdentifierCatalog.MinValue || value > IdentifierCatalog.MaxValue)
                    problems.Add($"A help context must be between {IdentifierCatalog.MinValue} and {IdentifierCatalog.MaxValue}.");
                else if (value < IdentifierCatalog.FirstUserHelpContext)
                    problems.Add($"Help contexts 0 (hcNoContext) and 1 (hcDragging) are reserved.");
                break;
        }

        if (category != ConstantCategory.Other && problems.Count == 0)
        {
            var clash = doc.Constants.FirstOrDefault(c => !ReferenceEquals(c, self) && c.Value == value
                                                          && ConstantReferences.Classify(doc, c) == category);
            if (clash != null)
                problems.Add($"{clash.Name} already has the value {value.ToString(CultureInfo.InvariantCulture)}; " +
                             $"two {(category == ConstantCategory.Command ? "commands" : "help contexts")} with one value cannot be told apart.");
        }
        return problems;
    }

    /// <summary>
    /// A free value for a new constant of <paramref name="category"/>.
    /// <para>
    /// Commands and help contexts are numbered from the start of
    /// <paramref name="numbering"/> (default: <see cref="IdentifierCatalog.FirstUserCommand"/>
    /// and <see cref="IdentifierCatalog.FirstUserHelpContext"/>): the value after the highest
    /// document value of that category at or above the start when it is free, otherwise the
    /// lowest free value at or above the start. Never a reserved or framework value, and never
    /// the value of a document constant of the same category or of an uncategorized (Other)
    /// constant, which might be meant as either. Values the application defines outside the
    /// script are not known here: the result is free in this script only.
    /// </para>
    /// </summary>
    /// <exception cref="DesignEditException">No free value is left at or above the start.</exception>
    public static int Allocate(DesignDocument doc, ConstantCategory category, ConstantNumbering numbering = null)
    {
        var classified = doc.Constants.Select(c => (c.Value, Category: ConstantReferences.Classify(doc, c))).ToList();
        var sameKind = new HashSet<int>(classified.Where(c => c.Category == category).Select(c => c.Value));

        if (category == ConstantCategory.Other)
        {
            int next = sameKind.Count == 0 ? 1 : sameKind.Max() == int.MaxValue ? 1 : sameKind.Max() + 1;
            while (sameKind.Contains(next)) next++;
            return next;
        }

        var taken = new HashSet<int>(classified.Where(c => c.Category == category || c.Category == ConstantCategory.Other)
                                               .Select(c => c.Value));
        int first = (numbering ?? ConstantNumbering.Default).StartFor(category);
        bool Free(int v) => v >= first && v <= IdentifierCatalog.MaxValue && !taken.Contains(v)
                            && (category != ConstantCategory.Command || IdentifierCatalog.FrameworkCommandAt(v) == null);

        var inRange = sameKind.Where(v => v >= first && v <= IdentifierCatalog.MaxValue).ToList();
        if (inRange.Count > 0 && inRange.Max() < IdentifierCatalog.MaxValue)
        {
            int after = inRange.Max() + 1;
            while (after <= IdentifierCatalog.MaxValue && !Free(after)) after++;
            if (after <= IdentifierCatalog.MaxValue) return after;
        }
        for (int v = first; v <= IdentifierCatalog.MaxValue; v++)
            if (Free(v)) return v;
        throw new DesignEditException(
            $"No free {IdentifierCatalog.DisplayName(category).ToLowerInvariant()} value is left from {first} to {IdentifierCatalog.MaxValue}; " +
            "enter a value, or lower the start under Options, Constant numbering.");
    }

    /// <summary>
    /// Problems with a numbering start for <paramref name="category"/>: it must be a value a
    /// new constant of that category could have (not reserved, in the ushort range).
    /// </summary>
    public static string CheckStart(ConstantCategory category, long start)
    {
        int first = category == ConstantCategory.Command ? IdentifierCatalog.FirstUserCommand : IdentifierCatalog.FirstUserHelpContext;
        if (start < first || start > IdentifierCatalog.MaxValue)
            return category == ConstantCategory.Command
                ? $"must be between {first} and {IdentifierCatalog.MaxValue} (commands below {first} are reserved for TSharpVision)"
                : $"must be between {first} and {IdentifierCatalog.MaxValue} (help contexts 0 and 1 are reserved)";
        return null;
    }

    /// <summary>
    /// A name not used yet, built from <paramref name="stem"/> (<c>cmNew</c>, <c>cmNew2</c> …).
    /// </summary>
    public static string UniqueName(DesignDocument doc, string stem)
    {
        bool Taken(string n) => doc.Constants.Any(c => c.Name == n) || IdentifierCatalog.IsBuiltinCommand(n)
                                || IdentifierCatalog.IsBuiltinHelpContext(n);
        if (!Taken(stem)) return stem;
        for (int i = 2; ; i++)
            if (!Taken(stem + i)) return stem + i;
    }

    /// <summary>
    /// Identifier problems of the whole document: references to names that are neither
    /// built in nor declared, built-in names used in the wrong kind of field, and
    /// constants used both as a command and as a help context. Legacy names that do not
    /// follow the cm/hc convention are not problems.
    /// </summary>
    public static List<IdentifierProblem> CheckReferences(DesignDocument doc)
    {
        var problems = new List<IdentifierProblem>();
        var declared = doc.Constants.Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var r in ConstantReferences.All(doc))
        {
            if (declared.Contains(r.Identifier)) continue;
            bool command = r.Expected == ConstantCategory.Command;
            if (command && IdentifierCatalog.IsBuiltinCommand(r.Identifier)) continue;
            if (!command && IdentifierCatalog.IsBuiltinHelpContext(r.Identifier)) continue;
            string kind = command ? "command" : "help context";
            problems.Add(IdentifierCatalog.IsBuiltinCommand(r.Identifier) || IdentifierCatalog.IsBuiltinHelpContext(r.Identifier)
                ? new IdentifierProblem(r.Identifier, $"{r.Location}: '{r.Identifier}' is not a {kind}.")
                : new IdentifierProblem(r.Identifier, $"{r.Location}: '{r.Identifier}' is not defined."));
        }
        foreach (var c in doc.Constants)
        {
            var (asCommand, asHelp) = ConstantReferences.Usage(doc, c.Name);
            if (asCommand && asHelp)
                problems.Add(new IdentifierProblem(c.Name, $"'{c.Name}' is used both as a command and as a help context."));
        }
        return problems;
    }
}
