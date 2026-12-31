namespace TSharpVision.Drivers;

/// <summary>Files that were dropped on the application's window, all of one drop.</summary>
public sealed class FilesDroppedEventArgs : EventArgs
{
    /// <summary>Creates the arguments with a copy of <paramref name="paths"/>.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="paths"/> or one of its elements is null.</exception>
    public FilesDroppedEventArgs(IEnumerable<string> paths, TPoint? position)
    {
        ArgumentNullException.ThrowIfNull(paths);
        string[] copy = paths.ToArray();
        foreach (string path in copy) ArgumentNullException.ThrowIfNull(path, nameof(paths));
        Paths = Array.AsReadOnly(copy);
        Position = position;
    }

    /// <summary>
    /// The paths in the order the system gave them, never empty. They come from another application: folders and files that
    /// no longer exist can be among them, so check each one.
    /// </summary>
    public IReadOnlyList<string> Paths { get; }

    /// <summary>
    /// The screen cell the files were dropped on, as in <see cref="MouseEventType.where"/>; null when it is unknown or outside the
    /// cells. Find the view with <see cref="TView.MouseInView"/>; it need not be the focused one.
    /// </summary>
    public TPoint? Position { get; }
}

/// <summary>Optional capability of a screen driver: receives files that other applications drop on its window.</summary>
/// <remarks>
/// <para>Discover it with <c>TDisplay.driver is IFileDropDriver</c>, after the application has been constructed. Both SDL drivers
/// have it, except inside a host's window, where drops stay with the host. The console, terminal and null drivers do not have it, and
/// a driver decorator hides it unless it forwards it.</para>
/// <para>The framework only reports: the application decides what to do with the files, and nothing is copied or opened by itself.</para>
/// </remarks>
public interface IFileDropDriver
{
    /// <summary>
    /// Raised once for every completed drop with at least one file. A drop that only brings text, or that the user takes away again,
    /// raises nothing.
    /// </summary>
    /// <remarks>
    /// <para>It is raised on the UI thread from the event loop, in turn with <see cref="TView.Post(Action)"/>, also while a modal
    /// dialog runs: a handler that must not act then looks at <see cref="TView.TopView"/>, the view whose loop runs. An exception of a handler goes to
    /// <see cref="TProgram.HandleAsyncFailure"/>.</para>
    /// <para>Handlers belong to the driver instance, and are kept when it is shut down.</para>
    /// </remarks>
    event EventHandler<FilesDroppedEventArgs>? FilesDropped;
}
