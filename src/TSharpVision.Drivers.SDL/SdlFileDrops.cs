using System.Runtime.InteropServices;
using TSharpVision.Drivers;

namespace TSharpVision.Drivers.SDL;

/// <summary>
/// Puts SDL's drop events together: one batch for each drop on the driver's window that was completed and brought files. SDL's
/// strings live only as long as its event, so they are copied at once and never freed here.
/// </summary>
internal sealed class SdlFileDrops
{
    // Far above what a person drops; an application that floods the window gets nothing through.
    internal const int MaxFiles = 100_000;
    internal const int MaxCharacters = 32 * 1024 * 1024;

    private List<string>? _files; // null: no drop is under way
    private (float X, float Y)? _position;
    private int _characters;
    private bool _tooLarge;

    /// <summary>
    /// Takes a drop event; true if it is one. <paramref name="dropped"/> is set by the event that completes a drop with files; its
    /// position is in window coordinates, null if SDL did not say one.
    /// </summary>
    internal bool Process(in SDL3.SDL.Event e, uint window, out (string[] Files, (float X, float Y)? Position)? dropped)
    {
        dropped = null;
        var type = (SDL3.SDL.EventType)e.Type;
        if (type is not (SDL3.SDL.EventType.DropBegin or SDL3.SDL.EventType.DropFile or SDL3.SDL.EventType.DropText
                         or SDL3.SDL.EventType.DropPosition or SDL3.SDL.EventType.DropComplete)) return false;
        if (e.Drop.WindowID != window) return true; // another window of the process, or no window at all
        switch (type)
        {
            case SDL3.SDL.EventType.DropBegin:
                Discard(); // a drop that never completed
                _files = [];
                break;
            case SDL3.SDL.EventType.DropPosition:
                _files ??= [];
                _position = (e.Drop.X, e.Drop.Y);
                break;
            case SDL3.SDL.EventType.DropFile:
                Add(Marshal.PtrToStringUTF8(e.Drop.Data));
                break;
            case SDL3.SDL.EventType.DropComplete:
                if (_files is { Count: > 0 } && !_tooLarge) dropped = ([.. _files], _position);
                else if (_tooLarge) Console.Error.WriteLine("[SDL] A drop of files was ignored: it is too large.");
                Discard();
                break;
        }
        return true;
    }

    private void Add(string? file)
    {
        _files ??= [];
        if (string.IsNullOrEmpty(file) || _tooLarge) return;
        if (_files.Count == MaxFiles || file.Length > MaxCharacters - _characters)
        {
            _tooLarge = true;
            _files.Clear();
            return;
        }
        _characters += file.Length;
        _files.Add(file);
    }

    internal void Discard()
    {
        _files = null;
        _position = null;
        _characters = 0;
        _tooLarge = false;
    }

    /// <summary>
    /// Queues the report of a drop as work of the running program. The queue is the safe place: this may run inside SDL's event
    /// handling, and a program that is in a modal loop or in the middle of an event gets it at its next turn.
    /// </summary>
    internal static void Post(object driver, Func<EventHandler<FilesDroppedEventArgs>?> handler, string[] files, TPoint? cell)
    {
        if (handler() == null || TProgram.Newest is not { } program) return;
        // The handler is asked for again: it may have been removed, and a driver that was shut down has none.
        program.Post(() => handler()?.Invoke(driver, new FilesDroppedEventArgs(files, cell)));
    }
}
