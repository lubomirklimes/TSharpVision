namespace TSharpVision.Drivers;

/// <summary>
/// Thrown by <see cref="IDriver.Initialize"/> when the driver cannot work on this machine but another driver can:
/// a graphics driver without a graphics device, for example. The framework then starts the other driver instead, if
/// the way the driver was chosen allows that. Any driver may throw it; <c>SDLGpuDriver</c> does, in favour of
/// <c>SDLDriver</c>.
/// </summary>
/// <remarks>
/// <para>The driver releases everything it started before it throws. Before it initializes the other driver, once, the
/// framework disposes this one, if it is <see cref="IDisposable"/>.</para>
/// <para>The other driver is the one from the <c>fallback</c> factory of
/// <see cref="TSharpVisionRuntime.UseDriver(Func{IDriver}, Func{IDriver}?)"/>, whatever
/// <see cref="FallbackDriver"/> says. Under automatic driver selection it is the installed driver registered with the
/// name <see cref="FallbackDriver"/>. There is none when the application gave no fallback factory, when no such driver
/// is installed, when the user asked for the failing driver by its exact name, or when a driver decorator is active;
/// then the startup fails with an <see cref="InvalidOperationException"/> that has this message and inner exception.</para>
/// <para>Every other exception from <see cref="IDriver.Initialize"/> ends the startup as it is. Throw this one only
/// for a cause that the other driver does not share, not for an error in the settings or in the program.</para>
/// </remarks>
public sealed class DriverStartupFallbackException : InvalidOperationException
{
    /// <summary>Creates the exception.</summary>
    /// <param name="message">What the driver could not do; the user sees it.</param>
    /// <param name="fallbackDriver">
    /// The registered name (<see cref="ScreenDriverAttribute.Driver"/>) of the driver to start instead, or null to leave
    /// the choice to the application's fallback factory.
    /// </param>
    /// <param name="innerException">The cause, or null.</param>
    public DriverStartupFallbackException(string message, string? fallbackDriver = null, Exception? innerException = null)
        : base(message, innerException)
    {
        FallbackDriver = fallbackDriver;
    }

    /// <summary>The registered name of the driver to start instead under automatic selection, or null.</summary>
    public string? FallbackDriver { get; }
}
