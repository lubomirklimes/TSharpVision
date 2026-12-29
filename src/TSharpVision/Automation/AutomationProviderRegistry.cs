#pragma warning disable TSVAUTO001 // the experimental automation API refers to itself
namespace TSharpVision.Automation;

/// <summary>
/// Providers by exact view type: those of one <see cref="TAutomation"/>, or those a program shares. May be used from any thread;
/// each lookup sees the registrations as they were at one moment and never waits.
/// </summary>
internal sealed class AutomationProviderRegistry(bool shared = false)
{
    private static readonly Dictionary<Type, AutomationProvider> s_none = new();

    private readonly object _writing = new();
    private volatile Dictionary<Type, AutomationProvider> _providers = s_none;   // replaced as a whole, never changed

    public void Register(Type viewType, AutomationProvider provider)
    {
        ArgumentNullException.ThrowIfNull(viewType);
        ArgumentNullException.ThrowIfNull(provider);
        if (!typeof(TView).IsAssignableFrom(viewType))
            throw new ArgumentException($"{viewType.Name} is not a TView type.", nameof(viewType));
        lock (_writing)
        {
            var next = new Dictionary<Type, AutomationProvider>(_providers);
            if (!next.TryAdd(viewType, provider))
                throw new InvalidOperationException(shared
                    ? $"The program already shares an automation provider for {viewType.Name}."
                    : $"An automation provider is already registered for {viewType.Name}.");
            _providers = next;
        }
    }

    public bool Unregister(Type viewType)
    {
        ArgumentNullException.ThrowIfNull(viewType);
        lock (_writing)
        {
            if (!_providers.ContainsKey(viewType)) return false;
            var next = new Dictionary<Type, AutomationProvider>(_providers);
            next.Remove(viewType);
            _providers = next;
            return true;
        }
    }

    /// <summary>
    /// The provider for a view of type <paramref name="type"/>, or null for the built-in description. The most derived
    /// registered type decides, wherever it is registered; for one and the same type <paramref name="local"/> comes first.
    /// </summary>
    public static AutomationProvider? Resolve(Type type, AutomationProviderRegistry local, AutomationProviderRegistry? shared)
    {
        Dictionary<Type, AutomationProvider> own = local._providers, common = shared?._providers ?? s_none;
        if (own.Count == 0 && common.Count == 0) return null;
        for (Type? t = type; t != null && t != typeof(object); t = t.BaseType)
            if (own.TryGetValue(t, out AutomationProvider? provider) || common.TryGetValue(t, out provider)) return provider;
        return null;
    }
}
