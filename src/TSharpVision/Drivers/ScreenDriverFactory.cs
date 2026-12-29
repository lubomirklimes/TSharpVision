using TSharpVision;
using TSharpVision.Config;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;

namespace TSharpVision.Drivers;

/// <summary>Discovers and selects screen-driver implementations using platform, configuration, and registration priority.</summary>
/// <remarks>
/// <para>Discovery loads the managed assemblies beside the application and looks for <see cref="ScreenDriverAttribute"/>
/// registrations. It runs once, the first time a driver is selected (<see cref="CreateScreenDriver"/>, or the first
/// <see cref="TDisplay"/> constructed while <see cref="TDisplay.driver"/> is null); reading or setting
/// <see cref="WindowTitle"/>, <see cref="Configuration"/> or configuration sections never scans the folder.</para>
/// <para>Discovery uses reflection over assemblies loaded from files, so it is not compatible with trimming or Native
/// AOT. A trimmed or Native AOT application names its driver with
/// <see cref="TSharpVisionRuntime.UseDriver(Func{IDriver}, Func{IDriver}?)"/> (or assigns an initialized driver to
/// <see cref="TDisplay.driver"/>); see <c>samples/TSharpVision.Samples.AotDemo</c>. Without either, startup there
/// fails with an <see cref="InvalidOperationException"/> that names these paths, and discovery never runs.</para>
/// <para>Where a driver comes from, in order: an initialized driver already in <see cref="TDisplay.driver"/>; the
/// factory registered with <see cref="TSharpVisionRuntime.UseDriver(Func{IDriver}, Func{IDriver}?)"/>; discovery.</para>
/// <para>Applications rarely need this class: they configure with
/// <see cref="TSharpVisionRuntime.UseConfiguration"/> or .cfg files, name a driver with
/// <see cref="TSharpVisionRuntime.UseDriver(Func{IDriver}, Func{IDriver}?)"/> and start with
/// <see cref="TSharpVisionRuntime.Run"/>. What is here is the level below that. A driver reads its settings with
/// <see cref="RegisterConfigSection{T}"/>. All members are static; an instance of the class has no use.</para>
/// </remarks>
public class ScreenDriverFactory
{
    internal const string DiscoveryRequiresUnreferencedCode =
        "Screen-driver discovery loads assemblies from the application folder and constructs driver types by reflection. "
        + "Trimmed and Native AOT applications must name their driver with TSharpVisionRuntime.UseDriver instead.";

    /// <summary>
    /// The feature switch that turns driver discovery off. The package sets it to false for trimmed and Native AOT
    /// publishing, so the reflection behind discovery is removed and startup without a registered driver reports the
    /// explicit path instead of failing later.
    /// </summary>
    internal const string DiscoverySwitch = "TSharpVision.Drivers.ScreenDriverFactory.IsDiscoverySupported";

    /// <summary>
    /// Whether driver discovery may run: dynamic code is available (not Native AOT, not a <c>PublishAot</c> project
    /// under <c>dotnet run</c>) and <see cref="DiscoverySwitch"/> is not turned off (trimmed publishing).
    /// </summary>
    [FeatureSwitchDefinition(DiscoverySwitch)]
    internal static bool IsDiscoverySupported =>
        RuntimeFeature.IsDynamicCodeSupported
        && (!AppContext.TryGetSwitch(DiscoverySwitch, out bool enabled) || enabled);

    // The driver factory TSharpVisionRuntime.UseDriver registered, and its optional fallback; null means discovery.
    private sealed record DriverRegistration(Func<IDriver> Factory, Func<IDriver>? Fallback);
    private static DriverRegistration? s_registration;

    /// <summary>Registers the explicit driver factory (last call wins).</summary>
    internal static void RegisterDriver(Func<IDriver> factory, Func<IDriver>? fallback)
        => Volatile.Write(ref s_registration, new DriverRegistration(factory, fallback));

    /// <summary>Removes the explicit registration, so selection goes back to discovery (tests).</summary>
    internal static void ClearDriverRegistration() => Volatile.Write(ref s_registration, null);

    /// <summary>Whether a driver factory is registered.</summary>
    internal static bool HasDriverRegistration => Volatile.Read(ref s_registration) is not null;

    // Discovered on first use, never in the static constructor: an application that assigns TDisplay.driver
    // and only reads WindowTitle or Configuration never scans its folder.
    private static Type[]? s_driverTypes;
    private static readonly object s_discoveryLock = new();
    private static int s_discoveryRuns;
    private static TSharpVisionConfiguration? _configuration;
    private static readonly Dictionary<Type, IConfigurationSection> _registeredSections = new();

    /// <summary>
    /// Application window / console title set at startup by
    /// <see cref="TSharpVisionRuntime.Configure"/>.
    /// Graphical drivers use it as the OS window title; text-mode drivers
    /// set the console/terminal title where the platform supports it.
    /// </summary>
    public static string? WindowTitle { get; set; }

    /// <summary>
    /// Full configuration loaded by the application at startup.
    /// Set this before the first <see cref="CreateScreenDriver"/> call
    /// (or use <see cref="TSharpVisionRuntime.Configure"/>).
    /// Assigning a new configuration clears all previously registered sections.
    /// </summary>
    /// <remarks>
    /// To configure an application, call <see cref="TSharpVisionRuntime.UseConfiguration"/> instead of setting this:
    /// <see cref="TSharpVisionRuntime.Configure"/> and <see cref="TSharpVisionRuntime.Run"/> assign it again, and only
    /// they apply the language. A value set here holds in a program that calls neither. An active driver has read its
    /// settings already.
    /// </remarks>
    public static TSharpVisionConfiguration? Configuration
    {
        get => _configuration;
        set
        {
            _configuration = value;
            _registeredSections.Clear();
        }
    }

    /// <summary>
    /// Registers a driver-specific configuration section: the object of that type in
    /// <see cref="TSharpVisionConfiguration.DriverSections"/>, else a new one bound from
    /// <see cref="Configuration"/>'s raw sections. Idempotent — repeated calls
    /// with the same type return the same instance until <see cref="Configuration"/> is assigned.
    /// </summary>
    public static T RegisterConfigSection<T>() where T : IConfigurationSection, new()
    {
        if (_registeredSections.TryGetValue(typeof(T), out var existing))
            return (T)existing;

        if (_configuration?.DriverSections.LastOrDefault(section => section is T) is T given)
        {
            _registeredSections[typeof(T)] = given;
            return given;
        }

        var instance = new T();
        if (_configuration?.GetRawSection(instance.SectionName) is { } raw)
            instance.Bind(raw);
        _registeredSections[typeof(T)] = instance;
        return instance;
    }

    /// <summary>Returns a previously registered section, or throws if not registered.</summary>
    public static T GetConfigSection<T>() where T : IConfigurationSection
    {
        if (_registeredSections.TryGetValue(typeof(T), out var section))
            return (T)section;
        throw new InvalidOperationException(
            $"Configuration section {typeof(T).Name} has not been registered. " +
            $"Call RegisterConfigSection<{typeof(T).Name}>() first.");
    }

    /// <summary>Returns a previously registered section, or null if not registered.</summary>
    public static T? TryGetConfigSection<T>() where T : class, IConfigurationSection
        => _registeredSections.TryGetValue(typeof(T), out var section) ? (T)section : null;

    /// <summary>How many times discovery has scanned the application folder in this process (0 or 1; tests).</summary>
    internal static int DiscoveryRuns => Volatile.Read(ref s_discoveryRuns);

    // The registered driver types beside the application, discovered on first use.
    private static Type[] DriverTypes
    {
        [RequiresUnreferencedCode(DiscoveryRequiresUnreferencedCode)]
        get
        {
            Type[]? types = Volatile.Read(ref s_driverTypes);
            if (types != null) return types;
            lock (s_discoveryLock)
            {
                if (s_driverTypes == null)
                {
                    types = DiscoverDriverTypes();
                    Interlocked.Increment(ref s_discoveryRuns);
                    Volatile.Write(ref s_driverTypes, types);
                }
                return s_driverTypes;
            }
        }
    }

    [RequiresUnreferencedCode(DiscoveryRequiresUnreferencedCode)]
    private static Type[] DiscoverDriverTypes()
    {
        string currentDirectory = AppDomain.CurrentDomain.BaseDirectory;

        var assemblies = new List<Assembly>();
        foreach (var file in Directory.GetFiles(currentDirectory, "*.dll"))
        {
            // Loading an assembly and enumerating its types is the expensive part of discovery,
            // and an application directory is mostly libraries that have nothing to do with the
            // screen - and views and editors that draw on it without being drivers. Those are told
            // apart from their metadata alone and never loaded here.
            if (!MayDefineDriver(file))
                continue;

            try
            {
                assemblies.Add(Assembly.LoadFrom(file));
            }
            catch (BadImageFormatException)
            {
                // Not a valid .NET assembly (likely native DLL), skip it
            }
            catch (FileLoadException)
            {
                // Assembly could not be loaded, skip it
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Warning: Failed to load assembly '{file}': {ex.Message}");
            }
        }

        return assemblies
            .SelectMany(assembly =>
            {
                try
                {
                    return assembly.GetTypes();
                }
                catch (ReflectionTypeLoadException ex)
                {
                    return ex.Types.OfType<Type>();
                }
            })
            .Where(type => typeof(IDriver).IsAssignableFrom(type) && !type.IsInterface && !type.IsAbstract)
            .ToArray();
    }

    /// <summary>
    /// Whether the file at <paramref name="file"/> could contain a selectable screen driver: it is
    /// this assembly, or a managed assembly that uses <see cref="ScreenDriverAttribute"/>.
    /// </summary>
    /// <remarks>
    /// A driver is only ever selected through a <see cref="ScreenDriverAttribute"/> on its own
    /// class - the attribute is not inherited - so an assembly that never names that attribute
    /// cannot contribute one. Only the file's metadata is read; nothing is loaded. A file that is
    /// not a managed assembly is not a candidate - loading it would have failed and been skipped.
    /// A file whose metadata cannot be read is left to the loader, which decides as it always did.
    /// </remarks>
    private static bool MayDefineDriver(string file)
    {
        Type marker = typeof(ScreenDriverAttribute);
        string core = marker.Assembly.GetName().Name!;

        try
        {
            using var stream = new FileStream(
                file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            using var image = new PEReader(stream);

            if (!image.HasMetadata)
                return false;

            MetadataReader metadata = image.GetMetadataReader();
            if (!metadata.IsAssembly)
                return false;

            if (metadata.StringComparer.Equals(metadata.GetAssemblyDefinition().Name, core))
                return true;

            foreach (TypeReferenceHandle handle in metadata.TypeReferences)
            {
                TypeReference reference = metadata.GetTypeReference(handle);
                if (metadata.StringComparer.Equals(reference.Name, marker.Name)
                    && metadata.StringComparer.Equals(reference.Namespace, marker.Namespace!))
                    return true;
            }

            return false;
        }
        catch (BadImageFormatException)
        {
            // Not a portable executable at all.
            return false;
        }
        catch (Exception)
        {
            return true;
        }
    }

    private static Platform GetCurrentPlatform() => ClassifyPlatform(
        OperatingSystem.IsWindows(), OperatingSystem.IsMacOS(), OperatingSystem.IsLinux());

    private static Platform ClassifyPlatform(bool windows, bool macOS, bool linux)
    {
        if (windows) return Platform.Windows;
        if (macOS) return Platform.MacOS;
        if (linux) return Platform.Linux;
        throw new PlatformNotSupportedException("Unsupported platform.");
    }

    /// <summary>The environment variable that overrides <c>[driver] name</c>.</summary>
    internal const string DriverEnvironmentVariable = "TSHARPVISION_DRIVER";

    [RequiresUnreferencedCode(DiscoveryRequiresUnreferencedCode)]
    private static Type? GetDriverTypeForPlatform(Platform platform) => SelectDriverForPlatform(platform).Type;

    /// <summary>
    /// The driver type for <paramref name="platform"/> and whether its startup may fall back to the driver a
    /// <see cref="DriverStartupFallbackException"/> names: only for automatic selection (nothing requested, or a name
    /// that is not registered) and for the portable <c>sdl</c> alias, never with a driver decorator configured.
    /// </summary>
    [RequiresUnreferencedCode(DiscoveryRequiresUnreferencedCode)]
    private static (Type? Type, bool AllowsFallback) SelectDriverForPlatform(Platform platform)
    {
        var registrations = DriverTypes
            .SelectMany(type => type
                .GetCustomAttributes<ScreenDriverAttribute>()
                .Select(attribute => (type, attribute)));

        string? requested = SelectRequestedName(
            Environment.GetEnvironmentVariable(DriverEnvironmentVariable),
            _configuration?.Driver.Name);

        // Diagnostic activation must never qualify an unintended fallback backend.
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(DecoratorEnvironmentVariable))
            && requested is not null)
        {
            string name = ResolveAlias(platform, requested);
            return (registrations.FirstOrDefault(x => x.attribute.System == platform
                && string.Equals(x.attribute.Driver, name, StringComparison.OrdinalIgnoreCase)).type
                ?? throw new InvalidOperationException($"Requested backend '{requested}' is unavailable; no fallback performed."), false);
        }
        Type? type = ResolveDriverType(platform, registrations, requested, Console.Error);
        return (type, AllowsStartupFallback(platform, registrations.Select(x => x.attribute), requested));
    }

    /// <summary>
    /// Whether a startup fallback is allowed for <paramref name="requested"/>: nothing requested, the portable
    /// <c>sdl</c> alias, or a name no driver is registered under for <paramref name="platform"/> (selection is then
    /// automatic). An exact registered name is the user's explicit choice and fails fast.
    /// </summary>
    internal static bool AllowsStartupFallback(Platform platform, IEnumerable<ScreenDriverAttribute> registrations, string? requested)
    {
        requested = requested?.Trim();
        if (string.IsNullOrEmpty(requested)) return true;
        if (string.Equals(requested, "sdl", StringComparison.OrdinalIgnoreCase)) return true;
        string name = ResolveAlias(platform, requested);
        return !registrations.Any(a => a.System == platform && string.Equals(a.Driver, name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Selects, constructs and initializes the screen driver (what <see cref="TDisplay"/> does at startup). When the
    /// selected driver fails with a <see cref="DriverStartupFallbackException"/> and the selection allows it, the
    /// failed driver is disposed and the named fallback is constructed and initialized once.
    /// </summary>
    /// <remarks>
    /// A factory registered with <see cref="TSharpVisionRuntime.UseDriver(Func{IDriver}, Func{IDriver}?)"/> takes
    /// precedence, and discovery does not run (see <see cref="StartRegisteredDriver"/>). Without one, under Native AOT
    /// or trimming there are no managed driver assemblies to discover, so this throws the error that names the
    /// explicit path without scanning. The check is a constant there, so the reflection-based discovery behind it is
    /// not compiled into the application. The same check applies under the JIT when the application turned dynamic
    /// code off (a <c>PublishAot</c> project run with <c>dotnet run</c> does), so such a project meets the Native AOT
    /// requirement before it is published.
    /// </remarks>
    [UnconditionalSuppressMessage("Trimming", "IL2026:RequiresUnreferencedCode",
        Justification = "Discovery runs only while IsDiscoverySupported. That feature switch is false under Native AOT "
            + "(no dynamic code) and is set to false by the package for trimmed publishing, so the trimmer removes the call.")]
    internal static IDriver CreateAndInitializeScreenDriver()
    {
        if (Volatile.Read(ref s_registration) is { } registration)
            return StartRegisteredDriver(registration.Factory, registration.Fallback, Console.Error);
        if (!IsDiscoverySupported)
            throw NoDiscoverableDriver(GetCurrentPlatform());
        return DiscoverAndInitializeScreenDriver();
    }

    /// <summary>
    /// Constructs a driver with <paramref name="factory"/> and initializes it. When initialization fails with the
    /// startup-fallback signal (a GPU driver that cannot get a device) and <paramref name="fallback"/> is given, the
    /// failed driver is disposed and the fallback is constructed and initialized once, as automatic selection does.
    /// Every other failure propagates unchanged after the driver that failed is disposed; nothing is retried, and
    /// discovery never runs.
    /// </summary>
    internal static IDriver StartRegisteredDriver(Func<IDriver> factory, Func<IDriver>? fallback, TextWriter? log)
    {
        IDriver driver = factory()
            ?? throw new InvalidOperationException("The driver factory passed to TSharpVisionRuntime.UseDriver returned null.");
        bool primaryReleased = false;
        try
        {
            return InitializeWithFallback(driver, allowFallback: fallback is not null, _ =>
            {
                // InitializeWithFallback has disposed the failed driver before it asks for the fallback.
                primaryReleased = true;
                return fallback!()
                    ?? throw new InvalidOperationException(
                        "The fallback driver factory passed to TSharpVisionRuntime.UseDriver returned null.");
            }, log);
        }
        catch (Exception failure) when (!primaryReleased)
        {
            try { (driver as IDisposable)?.Dispose(); }
            catch (Exception cleanup)
            {
                throw new AggregateException($"{driver.GetType().Name} could not start, and its cleanup failed.", failure, cleanup);
            }
            throw;
        }
    }

    [RequiresUnreferencedCode(DiscoveryRequiresUnreferencedCode)]
    private static IDriver DiscoverAndInitializeScreenDriver()
    {
        Platform platform = GetCurrentPlatform();
        var (driverType, allowsFallback) = SelectDriverForPlatform(platform);
        IDriver driver = ConstructDriver(platform, driverType);
        bool decorated = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(DecoratorEnvironmentVariable));
        return InitializeWithFallback(driver, allowsFallback && !decorated,
            name => CreateRegisteredDriver(platform, name), Console.Error);
    }

    /// <summary>
    /// Initializes <paramref name="driver"/>; on a <see cref="DriverStartupFallbackException"/> with
    /// <paramref name="allowFallback"/>, disposes it and initializes the driver <paramref name="createFallback"/>
    /// returns for the named fallback, once. Every other failure propagates unchanged. If the fallback fails too, both
    /// errors are reported together.
    /// </summary>
    internal static IDriver InitializeWithFallback(IDriver driver, bool allowFallback,
                                                   Func<string, IDriver?> createFallback, TextWriter? log)
    {
        try
        {
            driver.Initialize();
            return driver;
        }
        catch (DriverStartupFallbackException failure)
        {
            // Without a fallback the caller sees the driver's ordinary startup error, not the request for another driver.
            if (!allowFallback) throw new InvalidOperationException(failure.Message, failure.InnerException);
            string failed = driver.GetType().Name;
            (driver as IDisposable)?.Dispose();
            IDriver? fallback = createFallback(failure.FallbackDriver ?? "");
            if (fallback is null) throw new InvalidOperationException(failure.Message, failure.InnerException);

            log?.WriteLine($"[driver] {failed} could not start: {failure.InnerException?.Message ?? failure.Message}");
            log?.WriteLine($"[driver] Starting {fallback.GetType().Name} instead.");
            try
            {
                fallback.Initialize();
            }
            catch (Exception second)
            {
                try { (fallback as IDisposable)?.Dispose(); }
                catch (Exception cleanup)
                {
                    throw new AggregateException(
                        $"Neither {failed} nor {fallback.GetType().Name} could start, and cleanup failed.", failure, second, cleanup);
                }
                // AggregateException appends both messages.
                throw new AggregateException($"Neither {failed} nor {fallback.GetType().Name} could start.", failure, second);
            }
            log?.WriteLine($"[driver] {fallback.GetType().Name} started (fallback from {failed}).");
            return fallback;
        }
    }

    // The registered driver named exactly name for platform, constructed (not initialized); null when absent.
    [RequiresUnreferencedCode(DiscoveryRequiresUnreferencedCode)]
    private static IDriver? CreateRegisteredDriver(Platform platform, string name)
    {
        Type? type = DriverTypes.FirstOrDefault(t => t.GetCustomAttributes<ScreenDriverAttribute>()
            .Any(a => a.System == platform && string.Equals(a.Driver, name, StringComparison.OrdinalIgnoreCase)));
        return type is null ? null : ConstructDriver(platform, type);
    }

    /// <summary>
    /// The one requested driver name, wherever it came from: <c>TSHARPVISION_DRIVER</c> takes
    /// precedence over <c>[driver] name</c> (useful for CI/tests). Both are trimmed; a blank
    /// value means "not set". Null means automatic selection.
    /// </summary>
    internal static string? SelectRequestedName(string? environmentValue, string? configuredValue)
    {
        if (!string.IsNullOrWhiteSpace(environmentValue))
            return environmentValue.Trim();
        if (!string.IsNullOrWhiteSpace(configuredValue))
            return configuredValue.Trim();
        return null;
    }

    /// <summary>
    /// Maps a portable alias to the exact driver name it stands for on <paramref name="platform"/>;
    /// any other name is returned unchanged and is matched literally.
    /// </summary>
    /// <remarks>
    /// <c>sdl</c> is the GPU SDL driver everywhere. <c>console</c> and <c>terminal</c> are the same
    /// portable choice - the platform's native text driver - so one config file works on every OS.
    /// Exact names are never reinterpreted: <c>Win32ConsoleDriver</c> does not become
    /// <c>AnsiTerminalDriver</c> on Unix, nor the other way round.
    /// </remarks>
    internal static string ResolveAlias(Platform platform, string requested)
    {
        if (string.Equals(requested, "sdl", StringComparison.OrdinalIgnoreCase))
            return "SDLGpuDriver";

        if (string.Equals(requested, "console", StringComparison.OrdinalIgnoreCase)
            || string.Equals(requested, "terminal", StringComparison.OrdinalIgnoreCase))
            return platform == Platform.Windows ? "Win32ConsoleDriver" : "AnsiTerminalDriver";

        return requested;
    }

    /// <summary>
    /// Picks the driver for <paramref name="platform"/> among <paramref name="registrations"/>.
    /// A requested name (alias or exact, case-insensitive) wins when it is registered for the
    /// platform; an unknown one is reported to <paramref name="warnings"/> and selection falls
    /// back to the highest-priority registration, as it does when nothing is requested.
    /// </summary>
    internal static Type? ResolveDriverType(
        Platform platform,
        IEnumerable<(Type Type, ScreenDriverAttribute Attribute)> registrations,
        string? requested,
        TextWriter? warnings)
    {
        var candidates = registrations
            .Where(x => x.Attribute.System == platform)
            .ToList();

        requested = requested?.Trim();
        if (!string.IsNullOrEmpty(requested))
        {
            string driverName = ResolveAlias(platform, requested);

            var requestedType = candidates
                .FirstOrDefault(x =>
                    string.Equals(
                        x.Attribute.Driver,
                        driverName,
                        StringComparison.OrdinalIgnoreCase))
                .Type;

            if (requestedType is not null)
                return requestedType;

            string shown = string.Equals(driverName, requested, StringComparison.OrdinalIgnoreCase)
                ? $"'{requested}'"
                : $"'{requested}' ({driverName})";
            warnings?.WriteLine(
                $"Warning: no driver named {shown} found for platform {platform}; using default.");
        }

        return candidates
            .OrderByDescending(x => x.Attribute.Priority)
            .FirstOrDefault()
            .Type;
    }

    /// <summary>Constructs the selected driver for the current platform without initializing it; throws InvalidOperationException if none is available.</summary>
    /// <remarks>
    /// Selection discovers drivers by reflection over the application folder, which trimming and Native AOT do not
    /// support. There this throws the error that names the explicit path,
    /// <see cref="TSharpVisionRuntime.UseDriver(Func{IDriver}, Func{IDriver}?)"/>. This method always discovers: it
    /// does not use a registered factory.
    /// </remarks>
    [RequiresUnreferencedCode(DiscoveryRequiresUnreferencedCode)]
    public static IDriver CreateScreenDriver()
    {
        Platform platform = GetCurrentPlatform();
        if (!IsDiscoverySupported)
            throw NoDiscoverableDriver(platform);
        return ConstructDriver(platform, GetDriverTypeForPlatform(platform));
    }

    /// <summary>
    /// The startup error of a trimmed or Native AOT application that registered no driver: discovery has no managed
    /// assemblies to load there, so it names the explicit registration path instead.
    /// </summary>
    internal static InvalidOperationException NoDiscoverableDriver(Platform platform) => new(
        $"No screen driver is registered for platform {platform}. Driver discovery is unavailable because this "
        + "application is trimmed or does not support dynamic code (Native AOT, or a PublishAot project under dotnet run). "
        + "Name the driver before the application starts, for example "
        + "TSharpVisionRuntime.UseDriver(() => new Win32ConsoleDriver()) (or NullDriver, AnsiTerminalDriver, "
        + "SDLGpuDriver, SDLDriver), or assign an initialized driver to TDisplay.driver. "
        + "See samples/TSharpVision.Samples.AotDemo.");

    [RequiresUnreferencedCode(DiscoveryRequiresUnreferencedCode)]
    private static IDriver ConstructDriver(Platform platform, Type? driverType)
    {
        if (driverType != null)
        {
            object instance = Activator.CreateInstance(driverType)
                ?? throw new InvalidOperationException($"Driver type '{driverType.FullName}' could not be constructed.");
            if (instance is not IDriver backend)
            {
                (instance as IDisposable)?.Dispose();
                throw new InvalidOperationException($"Driver type '{driverType.FullName}' does not implement IDriver.");
            }
            string? providerName = Environment.GetEnvironmentVariable(DecoratorEnvironmentVariable);
            if (string.IsNullOrWhiteSpace(providerName)) return backend;
            // Resolve only after ordinary backend selection; no recursive factory call.
            return Decorate(backend, providerName, SelectRequestedName(
                Environment.GetEnvironmentVariable(DriverEnvironmentVariable), _configuration?.Driver.Name));
        }

        throw new InvalidOperationException(
            $"No screen driver found for platform {platform}. Reference a driver package (for example "
            + "TSharpVision.Drivers.Console, TSharpVision.Drivers.Terminal or TSharpVision.Drivers.SDL) so its assembly is "
            + "deployed beside the application, or name the driver with TSharpVisionRuntime.UseDriver before the "
            + "application starts.");
    }

    /// <summary>The environment variable naming an <see cref="IDriverDecorator"/> provider type.</summary>
    internal const string DecoratorEnvironmentVariable = "TSHARPVISION_DRIVER_DECORATOR";

    /// <summary>
    /// Hands <paramref name="backend"/> to the named provider. Ownership moves only when a non-null driver
    /// comes back; on every failure the never-initialized backend is disposed here and the error rethrown.
    /// </summary>
    /// <remarks>A diagnostics hook of discovery: the provider is found by type name, which trimming and Native AOT do
    /// not support.</remarks>
    [RequiresUnreferencedCode(DiscoveryRequiresUnreferencedCode)]
    internal static IDriver Decorate(IDriver backend, string providerName, string? requestedBackend)
    {
        try
        {
            Type providerType = Type.GetType(providerName.Trim(), throwOnError: true)!;
            var provider = Activator.CreateInstance(providerType) as IDriverDecorator
                ?? throw new InvalidOperationException("Driver decorator must implement IDriverDecorator.");
            return provider.Decorate(backend, requestedBackend)
                ?? throw new InvalidOperationException("Driver decorator returned null.");
        }
        catch (Exception failure)
        {
            try { (backend as IDisposable)?.Dispose(); }
            catch (Exception cleanup)
            {
                throw new AggregateException("Driver decoration and backend cleanup failed.", failure, cleanup);
            }
            throw;
        }
    }
}
