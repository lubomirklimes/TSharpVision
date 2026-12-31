namespace TSharpVision.Drivers;

/// <summary>What the receiver of dragged files may do with them. Moving is not offered: a drag never removes a source file.</summary>
[Flags]
public enum FileDragEffects
{
    /// <summary>Nothing.</summary>
    None = 0,
    /// <summary>The receiver may copy the files.</summary>
    Copy = 1,
    /// <summary>The receiver may create links to the files.</summary>
    Link = 2,
}

/// <summary>Whether <see cref="IFileDragDriver.StartFileDrag"/> can start a drag now, and if not, why.</summary>
public enum FileDragAvailability
{
    /// <summary>A drag can start now: the left button is held in the application's window.</summary>
    Available = 0,
    /// <summary>Not on this platform, or the window belongs to a host.</summary>
    NotSupported = 1,
    /// <summary>The driver has not been started or has been shut down.</summary>
    NotInitialized = 2,
    /// <summary>The caller is not on the thread of the window (the event loop).</summary>
    WrongThread = 3,
    /// <summary>Windows: the thread of the window is not a single-threaded apartment. Mark <c>Main</c> with <c>[STAThread]</c>.</summary>
    RequiresSta = 4,
    /// <summary>A drag is running.</summary>
    Busy = 5,
    /// <summary>The left button is not held, or its press has already been used for a drag.</summary>
    NoPressedButton = 6,
}

/// <summary>How a call of <see cref="IFileDragDriver.StartFileDrag"/> ended.</summary>
public enum FileDragStatus
{
    /// <summary>No drag was started; <see cref="FileDragResult.Availability"/> says why.</summary>
    Unavailable = 0,
    /// <summary>No drag was started: the list is empty or too long, or a path is not an existing regular file on a local drive.</summary>
    InvalidFiles = 1,
    /// <summary>The files were dropped and the receiver reported <see cref="FileDragResult.Effect"/>.</summary>
    Dropped = 2,
    /// <summary>The button was released where nothing took the files.</summary>
    NotAccepted = 3,
    /// <summary>The user cancelled the drag, with Escape or another mouse button.</summary>
    Cancelled = 4,
    /// <summary>The system refused the drag or reported an error.</summary>
    Failed = 5,
}

/// <summary>The outcome of <see cref="IFileDragDriver.StartFileDrag"/>.</summary>
public readonly struct FileDragResult
{
    /// <summary>Creates a result.</summary>
    public FileDragResult(FileDragStatus status, FileDragEffects effect = FileDragEffects.None,
        FileDragAvailability availability = FileDragAvailability.Available)
        => (Status, Effect, Availability) = (status, effect, availability);

    /// <summary>How the call ended.</summary>
    public FileDragStatus Status { get; }

    /// <summary>
    /// With <see cref="FileDragStatus.Dropped"/>: what the receiver says it does, one of the allowed effects. It may still be
    /// working on it, or fail later; the drag does not tell.
    /// </summary>
    public FileDragEffects Effect { get; }

    /// <summary>With <see cref="FileDragStatus.Unavailable"/>: why no drag could start.</summary>
    public FileDragAvailability Availability { get; }

    /// <summary>The status, with the effect or the reason.</summary>
    public override string ToString() => Status switch
    {
        FileDragStatus.Dropped => $"{Status} ({Effect})",
        FileDragStatus.Unavailable => $"{Status} ({Availability})",
        _ => Status.ToString(),
    };
}

/// <summary>Optional capability of a screen driver: drags local files out of its window to other applications.</summary>
/// <remarks>
/// <para>Discover it with <c>TDisplay.driver is IFileDragDriver</c>. Both SDL drivers have it; it works on Windows and
/// answers <see cref="FileDragAvailability.NotSupported"/> elsewhere. The other drivers do not have it, and a driver
/// decorator hides it unless it forwards it.</para>
/// <para>The application decides when a drag starts, usually when the pointer has moved to another cell with the left button
/// held on a file. The framework touches no file: it neither reads, copies nor deletes one.</para>
/// </remarks>
public interface IFileDragDriver
{
    /// <summary>Whether a drag can start now. Safe to read from any thread.</summary>
    FileDragAvailability FileDragAvailability { get; }

    /// <summary>
    /// Drags files with the pointer until the user drops them or cancels, and returns only then. <b>Call on the UI thread, while
    /// the left button is held</b>, for example when a <c>evMouseMove</c> arrives.
    /// </summary>
    /// <param name="paths">
    /// Full paths of existing regular files on local drives, at most 10,000. Their order is kept and a repeated path is offered once.
    /// Folders, network paths and drives, devices and alternate data streams are refused, and then nothing is dragged at all.
    /// </param>
    /// <param name="allowedEffects">What the receiver may do; the default is to copy only.</param>
    /// <remarks>
    /// <para>The event loop stands still meanwhile: the window is not redrawn and posted work waits. The files can be dropped on the
    /// application itself, too; <see cref="IFileDropDriver.FilesDropped"/> then follows after this method has returned.</para>
    /// <para>However the drag ends, the press is over for the application: one <c>evMouseUp</c> is queued at the cell under the
    /// pointer, or at the nearest one when the pointer has left the window. Another drag needs another press.</para>
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="paths"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="allowedEffects"/> is empty or has another bit.</exception>
    FileDragResult StartFileDrag(IReadOnlyList<string> paths, FileDragEffects allowedEffects = FileDragEffects.Copy);
}
