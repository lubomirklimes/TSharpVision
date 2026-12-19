using TSharpVision.Drivers;

namespace TSharpVision;

/// <summary>Shared screen-driver facade providing display dimensions, cursor control, and deterministic disposal hooks.</summary>
public class TDisplay : IDisposable
{
    /// <summary>Process-wide display driver, or null before initialization or after failed startup.</summary>
    /// <remarks>
    /// When it is null, the first <see cref="TDisplay"/> starts the driver named with
    /// <see cref="TSharpVisionRuntime.UseDriver(Func{IDriver}, Func{IDriver}?)"/>, or else a discovered one. An
    /// application may also construct and initialize a driver itself and assign it here before it constructs its
    /// application; that driver takes precedence, and neither the registered factory nor discovery runs. Prefer
    /// <see cref="TSharpVisionRuntime.UseDriver(Func{IDriver}, Func{IDriver}?)"/>, which also handles startup
    /// failure and fallback.
    /// <para>A driver the framework started belongs to the framework: <see cref="AppLifecycleGuard.Run"/> shuts it down
    /// and sets this to null, so the next application starts a new one. A driver assigned here belongs to the
    /// application: it is shut down at the end of the run as well, but it stays assigned, and whoever assigned it
    /// initializes or replaces it before the next application.</para>
    /// </remarks>
    public static IDriver? driver;

    // The driver started by the constructor below, while it is the active one. Never an assigned driver.
    private static IDriver? s_startedDriver;
    // The shutdown of s_startedDriver threw, so it may still hold the window or terminal.
    private static bool s_shutdownFailed;

    /// <summary>Whether <paramref name="candidate"/> is the active driver and was started by the framework.</summary>
    internal static bool IsStartedByFramework(IDriver? candidate) =>
        candidate != null && ReferenceEquals(candidate, driver) && ReferenceEquals(candidate, s_startedDriver);

    /// <summary>
    /// Shuts the active driver down at the end of an application, and forgets what that application left in the process
    /// (<see cref="ForgetApplication"/>). A driver the framework started is then released; an assigned one stays assigned.
    /// When the shutdown fails, the driver stays, so that it can still be shut down, and the exception propagates.
    /// </summary>
    internal static void EndDriver()
    {
        IDriver? ending = driver;
        bool started = IsStartedByFramework(ending);
        if (started) s_shutdownFailed = true;
        try { ending?.Shutdown(); }
        finally { ForgetApplication(); }
        if (!started) return;
        s_shutdownFailed = false;
        s_startedDriver = null;
        driver = null;
    }

    /// <summary>Drops the events an ended application has not read and the commands it enabled and disabled.</summary>
    internal static void ForgetApplication()
    {
        TEventQueue.DiscardQueued();
        TView.ResetCommands();
    }

    /// <summary>
    /// The active driver's optional presentation-theme capability, or null when the driver has none (or no driver
    /// is initialized). Evaluated on every call from <see cref="driver"/>, so it never outlives a driver change.
    /// </summary>
    public static IPresentationThemeService? PresentationThemes => driver as IPresentationThemeService;

    internal static IDriver ActiveDriver =>
        driver ?? throw new InvalidOperationException("The display driver is not initialized.");

    /// <summary>Legacy screen-mode identifiers and the optional 8-by-8 font mode bit.</summary>
    public enum SM : ushort
    {
        /// <summary>Legacy 80-column black-and-white text mode.</summary>
        BW80 = 0x0002,
        /// <summary>Legacy 80-column color text mode.</summary>
        CO80 = 0x0003,
        /// <summary>Legacy monochrome text mode.</summary>
        Mono = 0x0007,
        /// <summary>Mode bit requesting an 8-by-8-character font where supported.</summary>
        Font8x8 = 0x0100
    }

    /// <summary>Asks the active driver to clear the specified character-cell area; does nothing without a driver.</summary>
    public static void ClearScreen(ushort cols, ushort rows)
    {
        ScreenGeneration.Advance();
        driver?.ClearScreen(cols, rows);
    }

    /// <summary>Passes a cursor-shape value to the active driver; does nothing without a driver.</summary>
    public static void SetCursorType(ushort cursorType)
    {
        ScreenGeneration.NoteCursorType(cursorType);
        driver?.SetCursorType(cursorType);
    }

    // The caret position core sends (TView.ResetCursor), noted for ScreenGeneration.
    internal static void SetCaretPosition(int x, int y)
    {
        ScreenGeneration.NoteCaret(x, y);
        driver?.SetCaretPosition(x, y);
    }

    /// <summary>Returns the active driver's cursor-shape value, or zero without a driver.</summary>
    public static ushort GetCursorType()
    {
        return driver?.GetCursorType() ?? 0;
    }

    /// <summary>Returns the initialized driver's display height in character cells.</summary>
    public static ushort GetRows()
    {
        return ActiveDriver.GetRows();
    }

    /// <summary>Returns the initialized driver's display width in character cells.</summary>
    public static ushort GetCols()
    {
        return ActiveDriver.GetCols();
    }

    /// <summary>
    /// Passes a screen-mode request to the initialized driver. Whether the backend changes anything is the driver's
    /// decision: every shipped driver keeps its display as it is and goes on reporting <see cref="TDisplay.SM.CO80"/> from
    /// <see cref="GetCrtMode"/>, because terminals, consoles and SDL windows have no BIOS video modes to switch.
    /// </summary>
    /// <remarks>
    /// This is the physical layer only. The logical Color / BlackWhite / Monochrome choice an application sees is
    /// <see cref="TScreen.ScreenMode"/>, set by <see cref="TScreen.SetVideoMode"/> and applied by
    /// <c>TProgram.SetScreenMode</c>.
    /// </remarks>
    /// <exception cref="InvalidOperationException">The display driver is not initialized.</exception>
    public static void SetCrtMode(SM mode)
    {
        ActiveDriver.SetScreenMode(mode);
    }

    /// <summary>Returns the initialized driver's current screen-mode identifier.</summary>
    public static SM GetCrtMode()
    {
        return (SM)ActiveDriver.GetScreenMode();
    }


    /// <summary>Initializes a newly created shared driver when none exists, otherwise reuses it; a failed initialization clears the shared reference and rethrows.</summary>
    /// <exception cref="InvalidOperationException">The driver of the previous application could not be shut down.</exception>
    protected TDisplay()
    {
        if (s_shutdownFailed && IsStartedByFramework(driver))
        {
            // Perhaps only refused then (another thread, a frame being drawn). It is never used again as it is.
            try { EndDriver(); }
            catch (Exception ex)
            {
                throw new InvalidOperationException("The screen driver of the previous application could not be shut down.", ex);
            }
        }
        if (driver == null)
        {
            try
            {
                // Starts the registered driver (TSharpVisionRuntime.UseDriver) or a discovered one; a GPU driver that
                // cannot get a device is replaced by its fallback once (ScreenDriverFactory.InitializeWithFallback).
                driver = ScreenDriverFactory.CreateAndInitializeScreenDriver();
                s_startedDriver = driver;
                s_shutdownFailed = false;
            }
            catch
            {
                // A later application must not reuse a driver whose startup failed.
                driver = null;
                throw;
            }
        }
        // Driver already initialized by an earlier TDisplay/TScreen
        // construction (or by the host harness); reuse it. Upstream
        // tvision allocates TScreen as part of TApplication's lifetime
        // without re-initializing the global driver state.

        //UpdateIntlChars(); Not needed
    }

    /// <summary>Creates a display facade without initializing or copying driver state; the supplied instance is unused.</summary>
    protected TDisplay(TDisplay other)
    {
        //UpdateIntlChars(); Not needed
    }

    //private static void UpdateIntlChars()
    //{
    //    // Aktualizace znaků specifických pro dané mezinárodní nastavení
    //    if (getCodePage() != 437)
    //        TFrame::frameChars[30] = '\xCD';
    //}

    //private static ushort[] equipment;
    //private static byte[] crtInfo;
    //private static byte[] crtRows;
    private bool disposedValue;

    /// <summary>Marks this facade disposed; derived implementations may release state during deterministic disposal.</summary>
    protected virtual void Dispose(bool disposing)
    {
        if (!disposedValue)
        {
            if (disposing)
            {
                // TODO: dispose managed state (managed objects)
            }

            // TODO: free unmanaged resources (unmanaged objects) and override finalizer
            // TODO: set large fields to null
            disposedValue = true;
        }
    }

    // No finalizer: nothing here owns an unmanaged resource, and the derived TScreen's
    // Dispose drives the shared driver, which must not happen on the finalizer thread.

    /// <summary>Invokes deterministic disposal and suppresses finalization for this facade.</summary>
    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }
}
