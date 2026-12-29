using System.Reflection;
using TSharpVision.Config;
using TSharpVision.Drivers;

namespace TSharpVision;

/// <summary>
/// Entry point for application-level TSharpVision initialisation.
/// </summary>
public static class TSharpVisionRuntime
{
    /// <summary>
    /// Loads configuration from .cfg files, applies it to
    /// <see cref="ScreenDriverFactory.Configuration"/>, applies the
    /// <c>[localization] language</c> setting, and sets the application
    /// window / console title.
    /// Call once at startup, before the first
    /// <see cref="ScreenDriverFactory.CreateScreenDriver"/> call.
    /// </summary>
    /// <remarks>
    /// The configured language installs the matching built-in framework translation
    /// (with English as the fallback for missing keys) only while
    /// <see cref="TSharpVisionIntl.Current"/> still holds the built-in English provider.
    /// A provider the application assigned before or after this call is never replaced.
    /// A missing, empty, <c>en</c> or unknown language keeps English. The operating-system
    /// UI culture is not consulted.
    /// </remarks>
    /// <param name="title">
    /// Window / console title passed to the screen driver.
    /// When <see langword="null"/> the entry assembly name is used as the title.
    /// </param>
    /// <returns>The loaded configuration (useful if the caller needs to inspect it).</returns>
    /// <remarks>
    /// After <see cref="UseConfiguration"/> no file is read: the configuration given there is applied instead.
    /// </remarks>
    public static TSharpVisionConfiguration Configure(string? title = null)
    {
        var config = Volatile.Read(ref s_codeConfiguration) ?? TSharpVisionConfigurationLoader.Load();
        Apply(config, title);
        return config;
    }

    // The configuration UseConfiguration registered; null means the .cfg files are read.
    private static TSharpVisionConfiguration? s_codeConfiguration;

    /// <summary>
    /// Configures TSharpVision from code only: from now on <see cref="Configure"/> and <see cref="Run"/> apply
    /// <paramref name="configuration"/> and never look for, open or parse a TSharpVision <c>.cfg</c> file (neither
    /// <c>~/.tsvision.cfg</c> nor <c>&lt;AssemblyName&gt;.cfg</c> beside the executable).
    /// </summary>
    /// <param name="configuration">
    /// The complete configuration. <c>new TSharpVisionConfiguration()</c> gives the defaults: English, the title
    /// passed to <see cref="Configure"/> or <see cref="Run"/> (else the entry assembly name), automatic driver
    /// selection unless <see cref="UseDriver"/> names one, and default fonts and display settings. Settings of a
    /// driver, such as <c>SdlDriverConfiguration</c>, go in <see cref="TSharpVisionConfiguration.DriverSections"/>.
    /// </param>
    /// <remarks>
    /// <para>Call it once at startup, before <see cref="Configure"/> or <see cref="Run"/>; a later call replaces the
    /// configuration for the next <see cref="Configure"/>. It holds for the rest of the process. The instance is
    /// applied as given, not merged with anything, and becomes <see cref="ScreenDriverFactory.Configuration"/>.</para>
    /// <para>Scope: this removes TSharpVision's own configuration files as an input, so a <c>.cfg</c> file placed
    /// beside the executable or in the working directory has no effect. It does not isolate the process from its
    /// environment: under driver discovery the <c>TSHARPVISION_DRIVER</c> variable still selects the driver, and
    /// drivers still read their documented diagnostic variables (for example <c>TSHARPVISION_SDLGPU_BACKEND</c>).
    /// A driver named with <see cref="UseDriver"/> is never replaced by configuration, discovery,
    /// <c>TSHARPVISION_DRIVER</c> or a driver decorator.</para>
    /// <example>
    /// <code>
    /// TSharpVisionRuntime.UseConfiguration(new TSharpVisionConfiguration
    /// {
    ///     Localization = new LocalizationConfiguration { Language = "cs" },
    /// });
    /// TSharpVisionRuntime.UseDriver(() => new Win32ConsoleDriver());
    /// return TSharpVisionRuntime.Run(() => new MyApp(), "My application");
    /// </code>
    /// </example>
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="configuration"/> is <see langword="null"/>.</exception>
    public static void UseConfiguration(TSharpVisionConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        Volatile.Write(ref s_codeConfiguration, configuration);
    }

    /// <summary>Goes back to reading the .cfg files (tests).</summary>
    internal static void ClearCodeConfiguration() => Volatile.Write(ref s_codeConfiguration, null);

    // Shared by Configure and tests: everything Configure does after the files are read.
    internal static void Apply(TSharpVisionConfiguration config, string? title)
    {
        ScreenDriverFactory.Configuration = config;
        ScreenDriverFactory.WindowTitle   = title
            ?? Assembly.GetEntryAssembly()?.GetName().Name
            ?? "TSharpVision";
        TSharpVisionLocalization.ApplyConfiguredLanguage(config.Localization.Language);
    }

    /// <summary>
    /// Full application bootstrap in one call:
    /// registers streamable types, loads configuration, sets the window title,
    /// constructs the application via <paramref name="appFactory"/>, and runs it
    /// under <see cref="AppLifecycleGuard.Run"/>.
    /// </summary>
    /// <param name="appFactory">
    /// Factory that produces the application instance.
    /// Invoked after configuration is loaded so the constructor can already
    /// access <see cref="ScreenDriverFactory.Configuration"/>.
    /// </param>
    /// <param name="title">
    /// Window / console title. When <see langword="null"/> the entry assembly
    /// name is used.
    /// </param>
    /// <remarks>
    /// The driver is selected when the application is constructed: the one named with <see cref="UseDriver"/>, or
    /// otherwise by discovery, which the TSHARPVISION_DRIVER environment variable and the <c>[driver]</c> configuration
    /// section steer (the driver package must be installed). Native AOT and trimmed applications must call
    /// <see cref="UseDriver"/> first. An initialized driver already assigned to <see cref="TDisplay.driver"/> is kept.
    /// Configuration comes from the .cfg files, or only from code after <see cref="UseConfiguration"/>.
    /// Event-loop exceptions are rethrown after application and driver shutdown.
    /// Configuration, driver-startup and application-construction exceptions propagate to the caller; a driver that was
    /// started for an application whose construction failed is shut down first.
    /// <para>It may be called again after it returned or threw, for example each time a host opens its TSharpVision
    /// interface: every call reads the configuration again and starts its own driver, with the factory registered at
    /// that time, and begins with an empty event queue and the initial set of enabled commands. Only one application
    /// runs at a time. A driver assigned to <see cref="TDisplay.driver"/> is the caller's: it is shut down when the
    /// application ends but stays assigned, so the caller initializes it again, or assigns another one or null, before
    /// the next call.</para>
    /// </remarks>
    /// <returns>0 on clean exit.</returns>
    public static int Run(Func<TApplication> appFactory, string? title = null)
    {
        StreamableRegistration.RegisterAll();
        Configure(title);
        IDriver? before = TDisplay.driver;
        TProgram? earlier = TProgram.Newest;
        TApplication app;
        try
        {
            app = appFactory();
            ArgumentNullException.ThrowIfNull(app);
        }
        catch
        {
            TProgram.EndUnfinished(earlier);
            // Nobody else can shut this driver down: there is no application to run. One that was active before stays.
            if (!ReferenceEquals(before, TDisplay.driver) && TDisplay.IsStartedByFramework(TDisplay.driver))
            {
                try { TDisplay.EndDriver(); }
                catch (Exception ex) { InputTrace.Log("Shutdown", $"the driver refused: {ex.GetType().Name}: {ex.Message}"); }
            }
            throw;
        }
        return AppLifecycleGuard.Run(app);
    }

    /// <summary>
    /// Names the screen driver the application starts with, instead of discovering one. Required for Native AOT and
    /// trimmed applications; optional under the JIT.
    /// </summary>
    /// <param name="factory">
    /// Constructs the driver, without initializing it. It is called when the first <see cref="TDisplay"/> (the
    /// application's screen) is constructed and no driver is active, so the configuration and window title set by
    /// <see cref="Configure"/> are in place, whichever of the two calls came first.
    /// </param>
    /// <param name="fallback">
    /// Optional. Constructs the driver to start instead when <paramref name="factory"/>'s driver reports that it cannot
    /// start on this machine but another driver can (<see cref="DriverStartupFallbackException"/>), as
    /// <c>SDLGpuDriver</c> does when no GPU device is available. It is used once; no other failure triggers it.
    /// </param>
    /// <remarks>
    /// <para>The framework owns the driver from then on: it calls <see cref="IDriver.Initialize"/>, and when
    /// initialization fails it disposes the driver (if it implements <see cref="IDisposable"/>) and rethrows; the next
    /// application constructed calls the factory again. A started driver is shut down and released by
    /// <see cref="AppLifecycleGuard.Run"/> as a discovered one is, and the next application calls the factory again.
    /// A driver that has run is not disposed, so <see cref="IDriver.Shutdown"/> has to release all that it holds.
    /// Driver discovery, the TSHARPVISION_DRIVER variable, the <c>[driver]</c> configuration section and the driver
    /// decorator do not apply to a registered factory; read them in the factory if the application wants them.</para>
    /// <para>An initialized driver already assigned to <see cref="TDisplay.driver"/> takes precedence, and the factory
    /// is not called. Call this once at startup, before the application is constructed; a later call replaces the
    /// factory for drivers started after it and does not affect an active driver.</para>
    /// <para>The factory refers to the driver type directly, so Native AOT compiles exactly that driver. Registration
    /// is Native AOT compatible; whether a particular driver works under Native AOT depends on the driver.</para>
    /// </remarks>
    /// <example>
    /// <code>
    /// TSharpVisionRuntime.UseDriver(() => new SDLGpuDriver(), fallback: () => new SDLDriver());
    /// return TSharpVisionRuntime.Run(() => new MyApp(), "My application");
    /// </code>
    /// A custom driver needs no parameterless constructor:
    /// <code>
    /// TSharpVisionRuntime.UseDriver(() => new SerialTerminalDriver(port: "COM3", baudRate: 115200)); // the application's own IDriver
    /// </code>
    /// </example>
    /// <exception cref="ArgumentNullException"><paramref name="factory"/> is <see langword="null"/>.</exception>
    public static void UseDriver(Func<IDriver> factory, Func<IDriver>? fallback = null)
    {
        ArgumentNullException.ThrowIfNull(factory);
        ScreenDriverFactory.RegisterDriver(factory, fallback);
    }
}
