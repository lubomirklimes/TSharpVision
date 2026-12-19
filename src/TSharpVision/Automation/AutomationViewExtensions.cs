#pragma warning disable TSVAUTO001 // the experimental automation API refers to itself
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace TSharpVision.Automation;

/// <summary>Names an application gives its views for automation.</summary>
[Experimental(TAutomation.DiagnosticId)]
public static class AutomationViewExtensions
{
    // Beside the views: a view without a name pays nothing, and a name keeps no view alive.
    private static readonly ConditionalWeakTable<TView, string> s_names = new();

    /// <summary>
    /// Gives <paramref name="view"/> a name by which automation finds it again, such as <c>"login.submit"</c>; null takes
    /// the name away. Snapshots taken from then on show it as <see cref="AutomationNode.AssignedName"/>.
    /// </summary>
    /// <remarks>
    /// The name belongs to this one object. It is never shown to the user, does not change with the language, and is neither
    /// copied nor written to a resource or stream. It needs no <see cref="TAutomation"/> and may be set before the view is
    /// inserted. Names should be unique, but nothing enforces that: <see cref="AutomationSnapshot.Resolve"/> reports two
    /// views with the same name as ambiguous. A name is visible in every snapshot, also that of a masked input line: never
    /// make it from user data or a secret.
    /// </remarks>
    /// <param name="view">The view.</param>
    /// <param name="name">The name, or null for none.</param>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty or white space.</exception>
    public static void SetAutomationName(this TView view, string? name)
    {
        ArgumentNullException.ThrowIfNull(view);
        if (name == null)
        {
            s_names.Remove(view);
            return;
        }
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("An automation name must not be empty; use null for none.", nameof(name));
        s_names.AddOrUpdate(view, name);
    }

    /// <summary>The name given with <see cref="SetAutomationName"/>, or null.</summary>
    public static string? GetAutomationName(this TView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        return s_names.TryGetValue(view, out string? name) ? name : null;
    }
}
