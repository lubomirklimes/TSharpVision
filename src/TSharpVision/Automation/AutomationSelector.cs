#pragma warning disable TSVAUTO001 // the experimental automation API refers to itself
using System.Diagnostics.CodeAnalysis;

namespace TSharpVision.Automation;

/// <summary>
/// Says which node of a snapshot is meant, by properties that do not depend on one run of the program; see
/// <see cref="AutomationSnapshot.Resolve"/>. A node matches when it has every property that is set.
/// </summary>
/// <remarks>
/// Texts are compared character by character (ordinal, case-sensitive). At least one of <see cref="AssignedName"/>,
/// <see cref="Role"/>, <see cref="Name"/>, <see cref="TypeName"/> and <see cref="DataKey"/> is required. The most stable
/// selector is an assigned name, the least stable one an ordinal.
/// </remarks>
[Experimental(TAutomation.DiagnosticId)]
public sealed class AutomationSelector
{
    /// <summary>The name the application gave the view (<see cref="AutomationViewExtensions.SetAutomationName"/>). Items have none.</summary>
    public string? AssignedName { get; init; }

    /// <summary>The role.</summary>
    public AutomationRole? Role { get; init; }

    /// <summary>The displayed name (<see cref="AutomationNode.Name"/>). It changes with the language of the program.</summary>
    public string? Name { get; init; }

    /// <summary>The class name of the view, without its namespace; for an item, that of the view it belongs to.</summary>
    public string? TypeName { get; init; }

    /// <summary>
    /// The application's key of an item (<see cref="AutomationNode.DataKey"/>). <see cref="Within"/> must then name the view
    /// the item belongs to, or an item of that view above it: a key has a meaning only inside its view. Within any
    /// other view, such as the dialog around a list, no item is found. It cannot be combined with <see cref="Ordinal"/> or
    /// <see cref="AssignedName"/>.
    /// </summary>
    public string? DataKey { get; init; }

    /// <summary>
    /// The scope: only nodes below the one this selector finds are looked at, at any depth, not that node itself. It must
    /// find exactly one node. Null: the whole snapshot with its root. At most 32 selectors may be nested.
    /// </summary>
    public AutomationSelector? Within { get; init; }

    /// <summary>
    /// Which one of several matching nodes, counted from 0 in the order of
    /// <see cref="AutomationNode.DescendantsAndSelf"/>. Null: there must be only one. An ordinal finds another node as soon as
    /// a matching one is added, removed or moved before it; an assigned name does not.
    /// </summary>
    public int? Ordinal { get; init; }
}

/// <summary>The outcome of <see cref="AutomationSnapshot.Resolve"/>.</summary>
[Experimental(TAutomation.DiagnosticId)]
public enum AutomationMatchStatus
{
    /// <summary>The snapshot leaves out nodes that may match, so it cannot tell. Capture with higher limits or a smaller
    /// root, or bring the item into view, and resolve again.</summary>
    Incomplete,
    /// <summary>The snapshot is complete where it matters and has no such node, or fewer than the ordinal asks for.</summary>
    NotFound,
    /// <summary>Exactly one node is meant; <see cref="AutomationMatch.Node"/> is that node.</summary>
    Found,
    /// <summary>Several nodes match and no ordinal was given, or items of the view share the data key.</summary>
    Ambiguous,
}

/// <summary>The result of <see cref="AutomationSnapshot.Resolve"/>.</summary>
[Experimental(TAutomation.DiagnosticId)]
public readonly struct AutomationMatch
{
    internal AutomationMatch(AutomationMatchStatus status) => Status = status;

    internal AutomationMatch(AutomationNode node) => (Status, Node) = (AutomationMatchStatus.Found, node);

    /// <summary>What was found out. When the scope (<see cref="AutomationSelector.Within"/>) was not found, its outcome.</summary>
    public AutomationMatchStatus Status { get; }

    /// <summary>The node, only when <see cref="Status"/> is Found.</summary>
    public AutomationNode? Node { get; }

    /// <summary>Whether exactly the node that was asked for was found.</summary>
    [MemberNotNullWhen(true, nameof(Node))]
    public bool IsFound => Node != null;

    /// <summary>The status and the node, for a log.</summary>
    public override string ToString() => IsFound ? $"{Status}: {Node}" : Status.ToString();
}

/// <summary>What a node of a snapshot does not list, as far as it is known, so that a search does not promise too much.</summary>
[Flags]
internal enum AutomationOmission
{
    None = 0,
    /// <summary>Subviews, with everything in them.</summary>
    Views = 1 << 0,
    /// <summary>Items of any role: a provider of the application did not list all.</summary>
    Items = 1 << 1,
    ListItems = 1 << 2,
    TreeItems = 1 << 3,
    MenuItems = 1 << 4,
    StatusItems = 1 << 5,
    CheckBoxes = 1 << 6,
    RadioButtons = 1 << 7,
    TableRows = 1 << 8,
    /// <summary>The name of the node itself: a placeholder stands for it, as for a row that is not loaded yet.</summary>
    OwnName = 1 << 9,
    TableColumns = 1 << 10,
    /// <summary>The end of the name of the node itself: its text was cut at the longest that is read.</summary>
    NameEnd = 1 << 11,
}

internal static class AutomationResolver
{
    private const int MaxNesting = 32;

    public static AutomationMatch Resolve(AutomationNode root, AutomationSelector selector)
    {
        var chain = new List<AutomationSelector>();
        for (AutomationSelector? s = selector; s != null; s = s.Within)
        {
            if (chain.Count == MaxNesting) throw Invalid($"More than {MaxNesting} selectors are nested.");
            Validate(s);
            chain.Add(s);
        }

        AutomationNode? scope = null;
        for (int i = chain.Count - 1; i >= 0; i--)
        {
            AutomationMatch match = Search(root, scope, chain[i]);
            if (!match.IsFound) return match;
            scope = match.Node;
        }
        return new(scope!);
    }

    // The messages say what is wrong and never quote the selector: a name or a key is data of the application.
    private static void Validate(AutomationSelector s)
    {
        if (s.AssignedName == null && s.Role == null && s.Name == null && s.TypeName == null && s.DataKey == null)
            throw Invalid("A selector needs an assigned name, role, name, type name or data key.");
        if (s.AssignedName is { } assigned && string.IsNullOrWhiteSpace(assigned)) throw Invalid("The assigned name is empty.");
        if (s.TypeName is "") throw Invalid("The type name is empty.");
        if (s.DataKey is "") throw Invalid("The data key is empty.");
        if (s.Ordinal < 0) throw Invalid("The ordinal is negative.");
        if (s.DataKey != null && s.Within == null) throw Invalid("A data key needs a scope: the view the item belongs to.");
        if (s.DataKey != null && s.Ordinal != null) throw Invalid("A data key and an ordinal cannot be combined.");
        if (s.DataKey != null && s.AssignedName != null) throw Invalid("An item has a data key and a view an assigned name; no node has both.");
    }

    private static ArgumentException Invalid(string message) => new(message, "selector");

    private static AutomationMatch Search(AutomationNode root, AutomationNode? scope, AutomationSelector s)
    {
        AutomationNode? found = null;
        int matches = 0;
        bool incomplete = false;
        foreach (AutomationNode node in (scope ?? root).DescendantsAndSelf())
        {
            // A node stands before what it left out, so what was found up to here is certain.
            if (!ReferenceEquals(node, scope))
            {
                if (s.DataKey != null)
                {
                    if (node.Id.View != scope!.Id.View || node.Id.Item == null) continue;
                    if (node.SharedKey == s.DataKey && Matches(node, s)) return new(AutomationMatchStatus.Ambiguous);
                    // Nothing but its place is known of the item, for example of a row that is not loaded yet.
                    if (node.DataKey == null && node.SharedKey == null && node.ItemIdentity == AutomationItemIdentity.Positional
                        && (s.Role == null || s.Role == node.Role) && (s.TypeName == null || s.TypeName == node.TypeName)) incomplete = true;
                }
                if ((s.DataKey == null || node.DataKey == s.DataKey) && Matches(node, s))
                {
                    if (s.Ordinal == matches) return new(node);
                    if (++matches > 1 && s.Ordinal == null) return new(AutomationMatchStatus.Ambiguous);
                    found = node;
                }
            }
            if (!incomplete && node.Omission != AutomationOmission.None)
                incomplete = MayBeLeftOut(node, s) || (!ReferenceEquals(node, scope) && MayBeCalled(node, s));
            if (incomplete && s.Ordinal != null) return new(AutomationMatchStatus.Incomplete);
        }

        // A data key names one item of the whole view, listed or not; that is the contract of AutomationProvider.GetDataKey.
        if (s.Ordinal == null && found != null && (!incomplete || s.DataKey != null)) return new(found);
        return new(incomplete ? AutomationMatchStatus.Incomplete : AutomationMatchStatus.NotFound);
    }

    private static bool Matches(AutomationNode node, AutomationSelector s) =>
        (s.AssignedName == null || node.AssignedName == s.AssignedName)
        && (s.Role == null || node.Role == s.Role)
        && (s.Name == null || node.Name == s.Name)
        && (s.TypeName == null || node.TypeName == s.TypeName);

    // How much of a cut text is compared. Its last characters are not: a list may end it with an ellipsis.
    private const int CertainLength = 100;
    private static int CertainPart(string? name) => Math.Clamp((name?.Length ?? 0) - 3, 0, CertainLength);

    // Whether the node itself could match if its whole name were known.
    private static bool MayBeCalled(AutomationNode node, AutomationSelector s) =>
        s.Name != null && s.Name != node.Name
        && ((node.Omission & AutomationOmission.OwnName) != 0
            || ((node.Omission & AutomationOmission.NameEnd) != 0 && string.CompareOrdinal(s.Name, 0, node.Name, 0, CertainPart(node.Name)) == 0)) && (s.DataKey == null || s.DataKey == node.DataKey || s.DataKey == node.SharedKey)
        && s.AssignedName == null && (s.Role == null || s.Role == node.Role) && (s.TypeName == null || s.TypeName == node.TypeName);

    // Whether one of the nodes that this one does not list could match.
    private static bool MayBeLeftOut(AutomationNode node, AutomationSelector s)
    {
        AutomationOmission left = node.Omission;
        if ((left & AutomationOmission.Views) != 0 && s.DataKey == null) return true;
        left &= ~(AutomationOmission.Views | AutomationOmission.OwnName | AutomationOmission.NameEnd);
        if (left == 0 || s.AssignedName != null) return false;                  // items have no assigned name
        if (s.TypeName != null && s.TypeName != node.TypeName) return false;    // and the type name of their view
        return s.Role is not { } role || (left & (AutomationOmission.Items | OmissionOf(role))) != 0;
    }

    /// <summary>What is missing when the framework leaves out an item of this role.</summary>
    public static AutomationOmission OmissionOf(AutomationRole role) => role switch
    {
        AutomationRole.ListItem => AutomationOmission.ListItems,
        AutomationRole.TreeItem => AutomationOmission.TreeItems,
        AutomationRole.MenuItem => AutomationOmission.MenuItems,
        AutomationRole.StatusItem => AutomationOmission.StatusItems,
        AutomationRole.CheckBox => AutomationOmission.CheckBoxes,
        AutomationRole.RadioButton => AutomationOmission.RadioButtons,
        AutomationRole.TableRow => AutomationOmission.TableRows,
        AutomationRole.TableColumn => AutomationOmission.TableColumns,
        _ => AutomationOmission.Items,
    };
}
