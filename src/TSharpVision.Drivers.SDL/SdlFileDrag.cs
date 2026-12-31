using TSharpVision.Constants;
using TSharpVision.Drivers;

namespace TSharpVision.Drivers.SDL;

/// <summary>The pointer as the system has it: a position in window coordinates and the held buttons (<c>mbLeftButton</c>, ...).</summary>
internal readonly record struct SdlDragPointer(float X, float Y, byte Buttons);

/// <summary>What <see cref="SdlFileDrag"/> asks of the system. Tests bring their own.</summary>
internal interface ISdlFileDragNative
{
    bool IsSupported { get; }

    /// <summary>Whether the calling thread may run a drag (Windows: a single-threaded apartment).</summary>
    bool IsThreadSuitable { get; }

    /// <summary>The real state, not the one SDL has from its events.</summary>
    SdlDragPointer Pointer(IntPtr window);

    /// <summary>Runs the drag until it ends. <paramref name="files"/> has been checked.</summary>
    FileDragResult Run(string[] files, FileDragEffects allowed);

    /// <summary>Tells SDL what it has missed: the system's drag loop took the input of the window.</summary>
    void Synchronize(IntPtr window);
}

/// <summary>
/// The drags of one SDL driver, and what follows for its mouse buttons. During a drag the system reads the mouse, so SDL never sees
/// the button released. After it the press is therefore ended here, once: the release SDL may still report for it later is dropped, and
/// so is a button that went down during the drag (a right click cancels it), until it is up again.
/// </summary>
internal sealed class SdlFileDrag
{
    private const byte Left = (byte)Events.mbLeftButton;

    private byte _ended;   // released for the application, perhaps not yet for SDL
    private byte _ignored; // held after a drag, but not for the application
    private volatile bool _running;

    internal ISdlFileDragNative Native { get; set; } = SdlFileDragNative.Create();

    internal bool IsRunning => _running;

    internal FileDragAvailability Availability(bool attached, int ownerThread, IntPtr window, byte held)
    {
        if (!Native.IsSupported) return FileDragAvailability.NotSupported;
        if (!attached) return FileDragAvailability.NotInitialized;
        if (ownerThread != 0 && ownerThread != Environment.CurrentManagedThreadId) return FileDragAvailability.WrongThread;
        if (!Native.IsThreadSuitable) return FileDragAvailability.RequiresSta;
        if (_running) return FileDragAvailability.Busy;
        // The release may already wait among SDL's events: then a drag would drop the files at once, wherever the pointer is.
        if ((held & Left) == 0 || (Native.Pointer(window).Buttons & Left) == 0) return FileDragAvailability.NoPressedButton;
        return FileDragAvailability.Available;
    }

    /// <summary>Refuses arguments no drag can have, whatever the state.</summary>
    internal static void CheckArguments(IReadOnlyList<string> paths, FileDragEffects allowed)
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (allowed == FileDragEffects.None || (allowed & ~(FileDragEffects.Copy | FileDragEffects.Link)) != 0)
            throw new ArgumentOutOfRangeException(nameof(allowed), allowed, "Copy, Link or both.");
    }

    /// <summary>
    /// Drags. <paramref name="end"/> gets the pointer, the buttons whose press is over and those still held for the application.
    /// </summary>
    internal FileDragResult Start(IntPtr window, IReadOnlyList<string> paths, FileDragEffects allowed, byte held,
        Action<SdlDragPointer, byte, byte> end)
    {
        if (!SdlDragPaths.TryPrepare(paths, out string[] files)) return new FileDragResult(FileDragStatus.InvalidFiles);
        _running = true;
        try
        {
            return Native.Run(files, allowed);
        }
        catch (Exception ex)
        {
            // Never the message: it may name a file.
            InputTrace.Log("File drag", $"failed: {ex.GetType().Name} 0x{ex.HResult:X8}");
            return new FileDragResult(FileDragStatus.Failed);
        }
        finally
        {
            _running = false;
            SdlDragPointer pointer = Native.Pointer(window);
            byte still = (byte)(held & pointer.Buttons & ~Left);
            byte over = (byte)(held & ~still);
            _ended |= over;
            _ignored = (byte)(pointer.Buttons & ~still);
            Native.Synchronize(window);
            end(pointer, over, still);
        }
    }

    /// <summary>Whether a button event of SDL belongs to a drag that has ended, and not to the application.</summary>
    internal bool Takes(byte button, bool down)
    {
        if (down)
        {
            if ((_ignored & button) != 0) return true;
            _ended &= (byte)~button; // the late release never came
            return false;
        }
        bool taken = ((_ignored | _ended) & button) != 0;
        _ignored &= (byte)~button;
        _ended &= (byte)~button;
        return taken;
    }

    /// <summary>After SDL's events have been read: a button that is up now may be pressed for the application again.</summary>
    internal void EventsRead(IntPtr window)
    {
        if (_ignored != 0) _ignored &= Native.Pointer(window).Buttons;
    }

    internal void Reset() => _ended = _ignored = 0;

    internal void ThrowIfRunning()
    {
        if (_running) throw new InvalidOperationException("The driver cannot be shut down while files are dragged out of its window.");
    }
}

/// <summary>The files a drag may offer: existing regular files on local Windows drives.</summary>
internal static class SdlDragPaths
{
    internal const int MaxFiles = 10_000;

    /// <summary>All of <paramref name="paths"/> in the form the Shell reads, without repeated ones; false if one of them is refused.</summary>
    internal static bool TryPrepare(IReadOnlyList<string> paths, out string[] files)
    {
        files = [];
        int count = paths.Count;
        if (count is 0 or > MaxFiles) return false;
        var prepared = new List<string>(count);
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var drives = new Dictionary<char, bool>();
        for (int i = 0; i < count; i++)
        {
            if (Prepare(paths[i], drives) is not { } file) return false;
            if (known.Add(file)) prepared.Add(file);
        }
        files = [.. prepared];
        return true;
    }

    private static string? Prepare(string? path, Dictionary<char, bool> drives)
    {
        if (string.IsNullOrEmpty(path)) return null;
        bool extended = path.StartsWith(@"\\?\", StringComparison.Ordinal);
        string plain = extended ? path[4..] : path;
        // A drive letter, no UNC, no device, and no second colon: that would name an alternate stream.
        if (plain.Length < 4 || !char.IsAsciiLetter(plain[0]) || plain[1] != ':' || plain[2] is not ('\\' or '/')
            || plain.IndexOf(':', 2) >= 0 || plain.Contains('\0')) return null;
        try
        {
            string full = Path.GetFullPath(plain);
            // An extended path is taken literally by the system; one that would become another file without its prefix is refused.
            if (extended && !string.Equals(full, plain, StringComparison.Ordinal)) return null;
            if (full.Length < 4 || full[1] != ':') return null; // C:\CON and the like
            char drive = char.ToUpperInvariant(full[0]);
            if (!drives.TryGetValue(drive, out bool local))
                drives[drive] = local = new DriveInfo(full[..3]).DriveType
                    is DriveType.Fixed or DriveType.Removable or DriveType.CDRom or DriveType.Ram;
            if (!local) return null;
            FileAttributes attributes = File.GetAttributes(full);
            return (attributes & (FileAttributes.Directory | FileAttributes.Device)) == 0 ? full : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException
                                       or System.Security.SecurityException)
        {
            return null; // missing, not accessible or no path at all
        }
    }
}

internal static class SdlFileDragNative
{
    internal static ISdlFileDragNative Create() => OperatingSystem.IsWindows() ? new WindowsFileDrag() : new Unsupported();

    private sealed class Unsupported : ISdlFileDragNative
    {
        public bool IsSupported => false;
        public bool IsThreadSuitable => false;
        public SdlDragPointer Pointer(IntPtr window) => default;
        public FileDragResult Run(string[] files, FileDragEffects allowed) =>
            new(FileDragStatus.Unavailable, availability: FileDragAvailability.NotSupported);
        public void Synchronize(IntPtr window) { }
    }
}
