using TSharpVision.Drivers.SDL.Gpu.Styled;

namespace TSharpVision.Drivers.SDL.Gpu;

/// <summary>
/// The SDL3 system cursors the styled presentation uses (<see cref="StyledPointerCursor"/>), on the driver's UI
/// thread (the thread that owns the window and pumps its events). Each shape is created once, on first use, with
/// <c>SDL_CreateSystemCursor</c>; <c>SDL_SetCursor</c> runs only when the shape changes; <see cref="Dispose"/> restores
/// the default cursor and destroys what was created. Without a native window (device-free tests) it only records.
/// </summary>
internal sealed class SdlSystemCursors : IDisposable
{
    private readonly bool _native;
    private readonly IntPtr[] _created = new IntPtr[3];
    private bool _disposed;

    public SdlSystemCursors(bool native) => _native = native;

    /// <summary>The shape last applied.</summary>
    public StyledPointerCursor Current { get; private set; } = StyledPointerCursor.Default;

    /// <summary>Shape changes applied (each one call to <c>SDL_SetCursor</c> when native).</summary>
    public int Changes { get; private set; }

    /// <summary>System cursors created (at most one per shape over the driver's life).</summary>
    public int Creations { get; private set; }

    internal static SDL3.SDL.SystemCursor SystemShape(StyledPointerCursor shape) => shape switch
    {
        StyledPointerCursor.Move => SDL3.SDL.SystemCursor.Move,
        StyledPointerCursor.ResizeNwse => SDL3.SDL.SystemCursor.NWSEResize,
        _ => SDL3.SDL.SystemCursor.Default,
    };

    public void Apply(StyledPointerCursor shape)
    {
        if (_disposed || shape == Current) return;
        Current = shape;
        Changes++;
        if (!_native) return;
        IntPtr cursor;
        if (shape == StyledPointerCursor.Default) cursor = SDL3.SDL.GetDefaultCursor();
        else
        {
            ref IntPtr slot = ref _created[(int)shape];
            if (slot == IntPtr.Zero)
            {
                slot = SDL3.SDL.CreateSystemCursor(SystemShape(shape));
                if (slot != IntPtr.Zero) Creations++;
            }
            cursor = slot;
        }
        if (cursor != IntPtr.Zero) SDL3.SDL.SetCursor(cursor);
    }

    public void Dispose()
    {
        if (_disposed) return;
        Apply(StyledPointerCursor.Default);
        _disposed = true;
        if (!_native) return;
        for (int i = 0; i < _created.Length; i++)
        {
            if (_created[i] == IntPtr.Zero) continue;
            SDL3.SDL.DestroyCursor(_created[i]);
            _created[i] = IntPtr.Zero;
        }
    }
}
