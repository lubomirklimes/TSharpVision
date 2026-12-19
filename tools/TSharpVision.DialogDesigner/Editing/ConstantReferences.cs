using TSharpVision.DialogDesigner.Metadata;
using TSharpVision.DialogDesigner.Model;

namespace TSharpVision.DialogDesigner.Editing;

/// <summary>The model field an identifier reference sits in.</summary>
public enum ReferenceKind
{
    /// <summary><c>help</c> field of a dialog.</summary>
    DialogHelp,
    /// <summary><c>help=</c> of a control.</summary>
    ControlHelp,
    /// <summary><c>command=</c> of a button (or the command kept on another control kind).</summary>
    ControlCommand,
    /// <summary><c>command=</c> of a menu item.</summary>
    MenuCommand,
    /// <summary><c>command=</c> of a status item.</summary>
    StatusCommand,
}

/// <summary>Which rule of <see cref="ConstantReferences.Classify(DesignDocument, string)"/> decided a category.</summary>
public enum CategoryReason
{
    /// <summary>The script uses the constant only as a command, or only as a help context.</summary>
    Use,
    /// <summary>Not used (or used as both): the <c>cm</c>/<c>hc</c> prefix decided.</summary>
    Prefix,
    /// <summary>Used as both kinds and no prefix: Other.</summary>
    MixedUse,
    /// <summary>Not used and no prefix: Other.</summary>
    NoClue,
}

/// <summary>One place in the document that names an identifier.</summary>
/// <param name="Kind">The field.</param>
/// <param name="Identifier">The name as written.</param>
/// <param name="ResourceId">Internal id of the resource holding it.</param>
/// <param name="Location">A readable description ("dialog \"main\", button \"~O~K\"").</param>
public sealed record ConstantReference(ReferenceKind Kind, string Identifier, string ResourceId, string Location)
{
    /// <summary>What the field expects: a command or a help context.</summary>
    public ConstantCategory Expected => Kind is ReferenceKind.DialogHelp or ReferenceKind.ControlHelp
        ? ConstantCategory.HelpContext
        : ConstantCategory.Command;
}

/// <summary>
/// Finds and rewrites identifier references in the model. Only semantic fields are
/// visited (commands and help contexts of dialogs, controls, menu items and status
/// items); titles, string literals and comments are never touched, and the source text
/// changes only through the lossless writer, attribute by attribute.
/// </summary>
public static class ConstantReferences
{
    private sealed record Slot(ConstantReference Ref, Action<string> Set);

    /// <summary>Every identifier reference of the document, in document order.</summary>
    public static IReadOnlyList<ConstantReference> All(DesignDocument doc)
        => Slots(doc).Select(s => s.Ref).ToList();

    /// <summary>The references that name <paramref name="name"/>.</summary>
    public static IReadOnlyList<ConstantReference> Find(DesignDocument doc, string name)
        => Slots(doc).Where(s => s.Ref.Identifier == name).Select(s => s.Ref).ToList();

    /// <summary>
    /// Replaces every reference to <paramref name="oldName"/> with <paramref name="newName"/>
    /// in <paramref name="doc"/> (exact, case-sensitive match, as the compiler resolves).
    /// Returns the number of references changed.
    /// </summary>
    public static int Rename(DesignDocument doc, string oldName, string newName)
    {
        int count = 0;
        foreach (var slot in Slots(doc).ToList())
            if (slot.Ref.Identifier == oldName)
            {
                slot.Set(newName);
                count++;
            }
        return count;
    }

    /// <summary>
    /// How a constant is used: as a command, as a help context, both or neither.
    /// </summary>
    public static (bool AsCommand, bool AsHelp) Usage(DesignDocument doc, string name)
    {
        bool cmd = false, help = false;
        foreach (var s in Slots(doc))
        {
            if (s.Ref.Identifier != name) continue;
            if (s.Ref.Expected == ConstantCategory.Command) cmd = true;
            else help = true;
        }
        return (cmd, help);
    }

    /// <summary>
    /// The category of a declared constant, derived from the script alone so that it is
    /// the same before saving and after reopening (a <c>.trc</c> file has no category
    /// syntax, and the designer keeps no other record of it):
    /// <list type="number">
    /// <item>how the script uses it, when that is unambiguous (only in command fields, or
    /// only in help fields);</item>
    /// <item>otherwise (unused, or used as both) the naming convention: <c>cm</c> + capital
    /// letter, digit or <c>_</c> is a command, <c>hc</c> + the same is a help context;</item>
    /// <item>otherwise <see cref="ConstantCategory.Other"/>: the script gives no safe clue.</item>
    /// </list>
    /// The compiler's resolution rules do not depend on it. <see cref="Explain"/> says which
    /// rule decided.
    /// </summary>
    public static ConstantCategory Classify(DesignDocument doc, DesignConstItem constant)
        => Classify(doc, constant.Name).Category;

    /// <summary>The category of the name <paramref name="name"/> and the rule that decided it.</summary>
    public static (ConstantCategory Category, CategoryReason Reason) Classify(DesignDocument doc, string name)
    {
        var (asCommand, asHelp) = Usage(doc, name);
        if (asCommand && !asHelp) return (ConstantCategory.Command, CategoryReason.Use);
        if (asHelp && !asCommand) return (ConstantCategory.HelpContext, CategoryReason.Use);
        if (IdentifierCatalog.CategoryFromName(name) is { } byName) return (byName, CategoryReason.Prefix);
        return (ConstantCategory.Other, asCommand ? CategoryReason.MixedUse : CategoryReason.NoClue);
    }

    /// <summary>A sentence for the user: why <paramref name="name"/> has its category.</summary>
    public static string Explain(DesignDocument doc, string name)
    {
        var (category, reason) = Classify(doc, name);
        string kind = IdentifierCatalog.DisplayName(category).ToLowerInvariant();
        return reason switch
        {
            CategoryReason.Use      => $"a {kind}: the script uses it as one",
            CategoryReason.Prefix   => $"a {kind} by its '{name[..2]}' prefix" +
                                       (Usage(doc, name) is (true, true) ? " (used as both kinds)" : ", not used yet"),
            CategoryReason.MixedUse => "other: used both as a command and as a help context, and the name has no cm/hc prefix",
            _                       => "other: not used, and the name has no cm/hc prefix",
        };
    }

    /// <summary>
    /// When a new constant named <paramref name="name"/> created as <paramref name="intended"/>
    /// will not be listed as that while the script does not use it (the name's prefix says
    /// otherwise, or it has none), the explanation; otherwise null. A <c>.trc</c> file stores
    /// no category, so this holds now and after reopening.
    /// </summary>
    public static string CategoryNote(string name, ConstantCategory intended)
    {
        var byName = IdentifierCatalog.CategoryFromName(name) ?? ConstantCategory.Other;
        if (byName == intended) return null;
        string want = IdentifierCatalog.DisplayName(intended).ToLowerInvariant();
        string shown = IdentifierCatalog.DisplayName(byName).ToLowerInvariant();
        string hint = intended switch
        {
            ConstantCategory.Command     => " Start the name with 'cm' (for example cm" + Capitalized(name) + ") to keep it a command.",
            ConstantCategory.HelpContext => " Start the name with 'hc' (for example hc" + Capitalized(name) + ") to keep it a help context.",
            _                            => " Use a name without a cm/hc prefix to keep it under Other.",
        };
        return $"A .trc file stores no category. Until the script uses '{name}' as a {want}, " +
               $"it is listed as {shown}, now and after reopening.{hint}";
    }

    private static string Capitalized(string name)
    {
        string stem = name.Length > 2 && (name.StartsWith("cm", StringComparison.Ordinal) || name.StartsWith("hc", StringComparison.Ordinal))
                      && IdentifierCatalog.CategoryFromName(name) != null ? name[2..] : name;
        return stem.Length == 0 ? "Name" : char.ToUpperInvariant(stem[0]) + stem[1..];
    }

    // ── Walking the model ─────────────────────────────────────────────────

    private static IEnumerable<Slot> Slots(DesignDocument doc)
    {
        foreach (var r in doc.Resources)
        {
            switch (r)
            {
                case DesignDialogData d:
                {
                    string where = $"dialog \"{d.Key}\"";
                    if (IsIdentifier(d.Help))
                        yield return new Slot(new ConstantReference(ReferenceKind.DialogHelp, d.Help, d.Id, where + ", help"),
                                              v => d.Help = v);
                    foreach (var c in d.Controls)
                    {
                        string cw = where + ", " + DescribeControl(c);
                        if (IsIdentifier(c.Help))
                            yield return new Slot(new ConstantReference(ReferenceKind.ControlHelp, c.Help, d.Id, cw + ", help"),
                                                  v => c.Help = v);
                        foreach (var slot in ControlCommands(c, d.Id, cw))
                            yield return slot;
                    }
                    break;
                }
                case DesignMenuData m:
                    foreach (var slot in MenuSlots(m.Items, m.Id, $"menu \"{m.Key}\""))
                        yield return slot;
                    break;
                case DesignStatusBarData s:
                    foreach (var range in s.Ranges)
                        foreach (var item in range.Items)
                            if (!string.IsNullOrEmpty(item.Command))
                                yield return new Slot(new ConstantReference(ReferenceKind.StatusCommand, item.Command, s.Id,
                                                          $"status line \"{s.Key}\", range {range.Min}-{range.Max}, item \"{item.Text}\""),
                                                      v => item.Command = v);
                    break;
            }
        }
    }

    private static IEnumerable<Slot> ControlCommands(DesignControlData c, string resourceId, string where)
    {
        switch (c)
        {
            case DesignButtonData b when !string.IsNullOrEmpty(b.Command):
                yield return new Slot(new ConstantReference(ReferenceKind.ControlCommand, b.Command, resourceId, where + ", command"),
                                      v => b.Command = v);
                break;
            case DesignInputLineData i when !string.IsNullOrEmpty(i.Command):
                yield return new Slot(new ConstantReference(ReferenceKind.ControlCommand, i.Command, resourceId, where + ", command"),
                                      v => i.Command = v);
                break;
            case DesignClusterData cl when !string.IsNullOrEmpty(cl.Command):
                yield return new Slot(new ConstantReference(ReferenceKind.ControlCommand, cl.Command, resourceId, where + ", command"),
                                      v => cl.Command = v);
                break;
        }
        // Commands written on control kinds that ignore them are kept for the round trip;
        // they are still identifier references of the source.
        if (c.Carried is { Command: { Length: > 0 } carried } kept)
            yield return new Slot(new ConstantReference(ReferenceKind.ControlCommand, carried, resourceId, where + ", command (unused)"),
                                  v => kept.Command = v);
    }

    private static IEnumerable<Slot> MenuSlots(List<DesignMenuEntry> entries, string resourceId, string where)
    {
        foreach (var e in entries)
        {
            if (e.Kind == DesignMenuEntryKind.Item && !string.IsNullOrEmpty(e.Command))
                yield return new Slot(new ConstantReference(ReferenceKind.MenuCommand, e.Command, resourceId,
                                                            $"{where}, item \"{e.Title}\""),
                                      v => e.Command = v);
            if (e.Kind == DesignMenuEntryKind.Submenu)
                foreach (var slot in MenuSlots(e.Children, resourceId, $"{where} > \"{e.Title}\""))
                    yield return slot;
        }
    }

    private static string DescribeControl(DesignControlData c)
    {
        string kind = DocumentEditor.DisplayName(c.ControlType).ToLowerInvariant();
        string text = c switch
        {
            DesignButtonData b     => b.Text,
            DesignLabelData l      => l.Text,
            DesignStaticTextData s => s.Text,
            _                      => null,
        };
        string s2 = kind;
        if (!string.IsNullOrEmpty(text)) s2 += $" \"{text}\"";
        if (!string.IsNullOrEmpty(c.Name)) s2 += $" ({c.Name})";
        return s2;
    }

    /// <summary>A help value is a reference only when it is an identifier (a number is a literal value).</summary>
    private static bool IsIdentifier(string text)
        => !string.IsNullOrEmpty(text) && ResourceCompiler.AstFormatter.IsIdentifier(text);
}
