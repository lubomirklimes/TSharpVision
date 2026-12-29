using System.Runtime.InteropServices;

namespace TSharpVision.Drivers.SDL;

/// <summary>The start of SDL's video subsystem, shared by both SDL drivers.</summary>
internal static partial class SdlVideoStartup
{
    internal const string NotMainThread =
        "The driver was started on a thread that is not the main thread of the process. macOS allows windows only on the "
        + "main thread: start and run the application on the thread that runs Main.";

    /// <summary>Starts SDL video on the calling thread; a failure is an <see cref="InvalidOperationException"/>.</summary>
    internal static void Start() => Start(static () => SDL3.SDL.Init(SDL3.SDL.InitFlags.Video), IsProcessMainThread);

    /// <summary>For tests: with another SDL_Init and another answer about the thread.</summary>
    internal static void Start(Func<bool> init, Func<bool?> isMainThread)
    {
        // One native close must reach the application as one cmQuit: by default SDL follows
        // SDL_EVENT_WINDOW_CLOSE_REQUESTED on the last window with a synthesized SDL_EVENT_QUIT, and the
        // second request would bypass an application's veto or quit confirmation. Genuine OS/signal
        // quits still arrive as SDL_EVENT_QUIT.
        SDL3.SDL.SetHint(SDL3.SDL.Hints.QuitOnLastWindowClose, "0");
        SdlOptionKeys.SetDefaultHint();
        // SDL 3.4 lets a held letter open the accents menu of macOS; then the key repeats without its text. A held key
        // repeats in a text interface, unless the application or the environment has chosen.
        if (OperatingSystem.IsMacOS() && string.IsNullOrEmpty(SDL3.SDL.GetHint(SDL3.SDL.Hints.MacPressAndHold)))
            SDL3.SDL.SetHintWithPriority(SDL3.SDL.Hints.MacPressAndHold, "0", SDL3.SDL.HintPriority.Default);
        if (!init())
            throw new InvalidOperationException(FailureMessage(SDL3.SDL.GetError(), isMainThread()));
    }

    /// <summary>
    /// Ends SDL after a start that failed later than SDL_Init. SDL_Quit forgets every hint, and automatic selection may start
    /// the other SDL driver next. So the values of the macOS keyboard hints that were in force are put back, the application's or the
    /// drivers' defaults.
    /// </summary>
    internal static void QuitAfterFailedStart() => QuitAfterFailedStart(SDL3.SDL.Quit);

    /// <summary>For tests: with another SDL_Quit.</summary>
    internal static void QuitAfterFailedStart(Action quit)
    {
        string[] hints = OperatingSystem.IsMacOS() ? [SDL3.SDL.Hints.MacOptionAsAlt, SDL3.SDL.Hints.MacPressAndHold] : [];
        string?[] values = Array.ConvertAll(hints, SDL3.SDL.GetHint);
        quit();
        for (int i = 0; i < hints.Length; i++)
            if (!string.IsNullOrEmpty(values[i]))
                SDL3.SDL.SetHintWithPriority(hints[i], values[i]!, SDL3.SDL.HintPriority.Default);
    }

    /// <summary>
    /// The message for a failed SDL_Init. On another thread than the main one macOS makes SDL say only "No available video
    /// device", so the cause is added. <paramref name="mainThread"/> is null where the question does not apply.
    /// </summary>
    internal static string FailureMessage(string sdlError, bool? mainThread) =>
        mainThread == false ? $"SDL_Init failed: {sdlError}. {NotMainThread}" : $"SDL_Init failed: {sdlError}";

    /// <summary>
    /// On macOS, whether the calling thread is the main thread of the process; elsewhere null, and nothing is called.
    /// SDL_IsMainThread cannot answer this: before SDL has started it says yes on every thread, and afterwards it means the
    /// thread that started SDL.
    /// </summary>
    internal static bool? IsProcessMainThread()
    {
        if (!OperatingSystem.IsMacOS()) return null;
        try { return pthread_main_np() != 0; }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return null; // only the explanation is lost, never SDL's own error
        }
    }

    [LibraryImport("libSystem.dylib")]
    private static partial int pthread_main_np();
}
