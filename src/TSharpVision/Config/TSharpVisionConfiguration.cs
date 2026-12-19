namespace TSharpVision.Config;

/// <summary>
/// Runtime configuration for TSharpVision loaded from .cfg files.
///
/// Core sections (<see cref="Driver"/>, <see cref="Graphics"/>, <see cref="Localization"/>)
/// are typed and owned by the core assembly.
///
/// Driver-specific sections (e.g. <c>[sdl]</c>) belong to the driver assemblies. In code they are typed objects in
/// <see cref="DriverSections"/>; a .cfg file fills <see cref="RawSections"/>, from which a driver binds its own type.
/// </summary>
public sealed class TSharpVisionConfiguration
{
    /// <summary>Typed <c>[driver]</c> section — used by core to select the screen driver.</summary>
    public DriverConfiguration Driver { get; init; } = new();

    /// <summary>Typed <c>[graphics]</c> section — font settings shared by all graphical drivers.</summary>
    public GraphicsDriverConfiguration Graphics { get; init; } = new();

    /// <summary>Typed <c>[localization]</c> section.</summary>
    public LocalizationConfiguration Localization { get; init; } = new();

    /// <summary>
    /// The settings of drivers as the driver's own type, such as <c>SdlDriverConfiguration</c>. A driver uses the last
    /// object of its type here; <see cref="RawSections"/> then does not matter for that driver, not even for the
    /// options the object leaves out. Empty by default and for a configuration read from files.
    /// </summary>
    /// <exception cref="ArgumentNullException">The list, or an object in it, is null.</exception>
    public IReadOnlyList<IConfigurationSection> DriverSections
    {
        get => _driverSections;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            foreach (IConfigurationSection section in value) ArgumentNullException.ThrowIfNull(section, nameof(value));
            _driverSections = [.. value];
        }
    }

    private readonly IReadOnlyList<IConfigurationSection> _driverSections = [];

    /// <summary>
    /// All raw sections parsed from the .cfg file (case-insensitive section and key names).
    /// Driver assemblies use this to bind their own <see cref="IConfigurationSection"/> instances.
    /// </summary>
    /// <remarks>
    /// A dictionary given in code is copied, so its comparer does not matter: names differing only in case are one
    /// section or key, as in a file, and the later value wins. Driver settings are easier to give in
    /// <see cref="DriverSections"/>.
    /// </remarks>
    /// <exception cref="ArgumentNullException">The dictionary is null.</exception>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> RawSections
    {
        get => _rawSections;
        init => _rawSections = IgnoreCase(value);
    }

    private readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> _rawSections
        = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.OrdinalIgnoreCase);

    private static IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> IgnoreCase(
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> sections)
    {
        ArgumentNullException.ThrowIfNull(sections);
        var copy = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        foreach ((string name, IReadOnlyDictionary<string, string>? values) in sections)
        {
            if (values == null) continue;   // as an absent section
            var merged = copy.TryGetValue(name, out var earlier)
                ? (Dictionary<string, string>)earlier
                : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach ((string key, string value) in values) merged[key] = value;
            copy[name] = merged;
        }
        return copy;
    }

    /// <summary>Returns the raw key/value pairs for <paramref name="section"/>, or null if absent.</summary>
    public IReadOnlyDictionary<string, string>? GetRawSection(string section)
        => RawSections.TryGetValue(section, out var s) ? s : null;
}
