#pragma warning disable TSVAUTO001 // the experimental automation API refers to itself
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace TSharpVision.Automation;

/// <summary>Providers an application shares with every <see cref="TAutomation"/> of its program.</summary>
[Experimental(TAutomation.DiagnosticId)]
public static class AutomationProgramExtensions
{
    // Beside the programs: one that shares nothing pays nothing, and what is shared keeps no program alive.
    private static readonly ConditionalWeakTable<TProgram, AutomationProviderRegistry> s_shared = new();

    /// <summary>
    /// Shares <paramref name="provider"/> with every <see cref="TAutomation"/> of <paramref name="program"/>, those that exist already
    /// and those of tools and integrations in the same process included. It serves views of exactly <paramref name="viewType"/>
    /// and of its subclasses that have no provider of their own.
    /// </summary>
    /// <remarks>
    /// <para>What is registered with <see cref="TAutomation.Register(Type, AutomationProvider)"/> stays private to that instance; only
    /// this method shares. No other program sees a shared provider. The most derived registered type of a view decides,
    /// whether it was registered privately or shared; when both name the same type, an instance uses its own provider.</para>
    /// <para>Sharing is a decision of the application: whatever the provider tells about the views goes to everyone who captures the
    /// program, and what it does for an action is done for everyone. It is called on the UI thread for all of them, so it
    /// should not keep anything about one capture for the next. It needs no <see cref="TAutomation"/>, may be called from any thread,
    /// and takes effect at once: change what is shared on the UI thread, because a capture that runs meanwhile can describe some views
    /// with the former provider and some with the new one.</para>
    /// <para>To replace a provider, unregister it first; on the UI thread no capture comes in between. A view, or an item with
    /// exact identity, that the former one described is then <see cref="AutomationStatus.Stale"/> for a verified action.</para>
    /// </remarks>
    /// <param name="program">The program.</param>
    /// <param name="viewType">The type of view.</param>
    /// <param name="provider">The provider.</param>
    /// <exception cref="ArgumentException"><paramref name="viewType"/> is not a <see cref="TView"/> type.</exception>
    /// <exception cref="InvalidOperationException">The program shares a provider for that exact type already.</exception>
    public static void RegisterSharedAutomationProvider(this TProgram program, Type viewType, AutomationProvider provider)
    {
        ArgumentNullException.ThrowIfNull(program);
        s_shared.GetValue(program, static _ => new AutomationProviderRegistry(shared: true)).Register(viewType, provider);
    }

    /// <summary>Shares <paramref name="provider"/> for <typeparamref name="TViewType"/>; see
    /// <see cref="RegisterSharedAutomationProvider(TProgram, Type, AutomationProvider)"/>.</summary>
    public static void RegisterSharedAutomationProvider<TViewType>(this TProgram program, AutomationProvider provider) where TViewType : TView =>
        program.RegisterSharedAutomationProvider(typeof(TViewType), provider);

    /// <summary>
    /// Stops sharing the provider registered for exactly <paramref name="viewType"/>. Returns whether there was one. Providers that a
    /// <see cref="TAutomation"/> registered for itself stay.
    /// </summary>
    public static bool UnregisterSharedAutomationProvider(this TProgram program, Type viewType)
    {
        ArgumentNullException.ThrowIfNull(program);
        ArgumentNullException.ThrowIfNull(viewType);
        return SharedProvidersOf(program)?.Unregister(viewType) ?? false;
    }

    internal static AutomationProviderRegistry? SharedProvidersOf(TProgram program) =>
        s_shared.TryGetValue(program, out AutomationProviderRegistry? registry) ? registry : null;
}
