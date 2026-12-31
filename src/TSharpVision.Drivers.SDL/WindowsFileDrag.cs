using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Runtime.Versioning;
using TSharpVision.Drivers;

namespace TSharpVision.Drivers.SDL;

/// <summary>
/// OLE drag and drop of files: the Shell makes the data object, as for a drag out of Explorer, and <see cref="DropSource"/> has the
/// standard rules. COM goes through function pointers and source-generated wrappers, so it also works with Native AOT.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed unsafe partial class WindowsFileDrag : ISdlFileDragNative
{
    private const int S_OK = 0, S_FALSE = 1;
    internal const int DRAGDROP_S_DROP = 0x00040100, DRAGDROP_S_CANCEL = 0x00040101, DRAGDROP_S_USEDEFAULTCURSORS = 0x00040102;
    private const uint DROPEFFECT_COPY = 1, DROPEFFECT_LINK = 4;
    private const uint WM_CAPTURECHANGED = 0x0215;

    private static readonly StrategyBasedComWrappers s_wrappers = new();

    /// <summary>Tests: decides instead of the drop-source rules (Escape pressed, key state), so that nothing is dropped on the desktop.</summary>
    internal Func<bool, uint, int>? ContinueForTesting { get; set; }

    public bool IsSupported => true;

    public bool IsThreadSuitable => Thread.CurrentThread.GetApartmentState() == ApartmentState.STA;

    public SdlDragPointer Pointer(IntPtr window)
    {
        GetCursorPos(out POINT point);
        ScreenToClient(Handle(window), ref point); // SDL's window coordinates are client pixels on Windows
        return new SdlDragPointer(point.X, point.Y, Buttons());
    }

    private static byte Buttons()
    {
        SDL3.SDL.MouseButtonFlags held = SDL3.SDL.GetGlobalMouseState(out _, out _); // asks the system; knows swapped buttons
        byte buttons = 0;
        for (byte button = SdlMouseTranslator.SDL_BUTTON_LEFT; button <= SdlMouseTranslator.SDL_BUTTON_X2; button++)
            if (((uint)held & (1u << (button - 1))) != 0) buttons |= SdlMouseTranslator.TranslateButton(button);
        return buttons;
    }

    public void Synchronize(IntPtr window)
    {
        // SDL's own answer to this message is to compare its buttons with the real ones, "the mouse may have been released
        // during a modal loop". Without it SDL would take the next press for a repeated one and drop it.
        if (Handle(window) is var handle && handle != IntPtr.Zero) SendMessageW(handle, WM_CAPTURECHANGED, 0, 0);
        SDL3.SDL.ResetKeyboard(); // Ctrl or Escape may have been released meanwhile
    }

    private static IntPtr Handle(IntPtr window) => window == IntPtr.Zero ? IntPtr.Zero
        : SDL3.SDL.GetPointerProperty(SDL3.SDL.GetWindowProperties(window), SDL3.SDL.Props.WindowWin32HWNDPointer, IntPtr.Zero);

    public FileDragResult Run(string[] files, FileDragEffects allowed)
    {
        // SDL has normally initialized OLE on this thread; then this is S_FALSE, which has to be balanced as well.
        int started = OleInitialize(0);
        if (started is not (S_OK or S_FALSE))
        {
            InputTrace.Log("File drag", $"OleInitialize 0x{started:X8}");
            return new FileDragResult(FileDragStatus.Failed);
        }
        IntPtr data = 0, source = 0;
        string? capture = SDL3.SDL.GetHint(SDL3.SDL.Hints.MouseAutoCapture);
        try
        {
            data = CreateDataObject(files);
            // SDL holds the mouse while a button is down, and gives it back at a release or a change of the focus (Alt+Tab): from
            // now on that would take it from the loop below, which would then wait for a mouse it no longer hears.
            SDL3.SDL.SetHintWithPriority(SDL3.SDL.Hints.MouseAutoCapture, "0", SDL3.SDL.HintPriority.Override);
            // Making the data takes a moment. Whoever has let go by now has dropped nothing anywhere.
            if (ContinueForTesting == null && (Buttons() & (byte)Constants.Events.mbLeftButton) == 0)
                return new FileDragResult(FileDragStatus.NotAccepted);
            var rules = new DropSource { ContinueForTesting = ContinueForTesting };
            source = ComInterface(rules, typeof(IDropSource).GUID);
            uint effects = ((allowed & FileDragEffects.Copy) != 0 ? DROPEFFECT_COPY : 0)
                | ((allowed & FileDragEffects.Link) != 0 ? DROPEFFECT_LINK : 0);
            int hr = DoDragDrop(data, source, effects, out uint performed);
            GC.KeepAlive(rules);
            if (hr is not (S_OK or DRAGDROP_S_DROP or DRAGDROP_S_CANCEL)) InputTrace.Log("File drag", $"DoDragDrop 0x{hr:X8}");
            return Outcome(hr, rules.Cancelled, performed & effects);
        }
        finally
        {
            if (source != 0) Marshal.Release(source);
            if (data != 0) Marshal.Release(data);
            SDL3.SDL.ResetHint(SDL3.SDL.Hints.MouseAutoCapture); // also ends the priority
            if (capture != null && SDL3.SDL.GetHint(SDL3.SDL.Hints.MouseAutoCapture) != capture)
                SDL3.SDL.SetHint(SDL3.SDL.Hints.MouseAutoCapture, capture);
            OleUninitialize();
        }
    }

    /// <summary>
    /// <paramref name="effect"/> has only allowed bits: a receiver that reports another effect, or none, has not taken the files the
    /// way it was offered.
    /// </summary>
    internal static FileDragResult Outcome(int hr, bool cancelled, uint effect)
    {
        if (cancelled) return new FileDragResult(FileDragStatus.Cancelled);
        if (hr == DRAGDROP_S_CANCEL) return new FileDragResult(FileDragStatus.NotAccepted); // released, but the target had refused
        if (hr != DRAGDROP_S_DROP) return new FileDragResult(FileDragStatus.Failed);
        if ((effect & DROPEFFECT_COPY) != 0) return new FileDragResult(FileDragStatus.Dropped, FileDragEffects.Copy);
        if ((effect & DROPEFFECT_LINK) != 0) return new FileDragResult(FileDragStatus.Dropped, FileDragEffects.Link);
        return new FileDragResult(FileDragStatus.NotAccepted);
    }

    /// <summary>The Shell's data object for <paramref name="files"/>; the caller releases it.</summary>
    internal static IntPtr CreateDataObject(string[] files)
    {
        var items = new IntPtr[files.Length];
        IntPtr array = 0;
        try
        {
            for (int i = 0; i < files.Length; i++)
                Marshal.ThrowExceptionForHR(SHParseDisplayName(files[i], 0, out items[i], 0, out _));
            fixed (IntPtr* first = items)
                Marshal.ThrowExceptionForHR(SHCreateShellItemArrayFromIDLists((uint)items.Length, first, out array));
            Guid handler = new("B8C0BD9F-ED24-455c-83E6-D5390C4FE8C4"); // BHID_DataObject
            Guid dataObject = new("0000010e-0000-0000-C000-000000000046"); // IDataObject
            IntPtr result = 0;
            // IShellItemArray::BindToHandler, the first method after IUnknown.
            var bind = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, Guid*, Guid*, IntPtr*, int>)(*(void***)array)[3];
            Marshal.ThrowExceptionForHR(bind(array, 0, &handler, &dataObject, &result));
            return result;
        }
        finally
        {
            if (array != 0) Marshal.Release(array);
            foreach (IntPtr item in items)
                if (item != 0) ILFree(item);
        }
    }

    private static IntPtr ComInterface(object implementation, Guid id)
    {
        IntPtr unknown = s_wrappers.GetOrCreateComInterfaceForObject(implementation, CreateComInterfaceFlags.None);
        try
        {
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(unknown, in id, out IntPtr result));
            return result;
        }
        finally { Marshal.Release(unknown); }
    }

    [GeneratedComInterface, Guid("00000121-0000-0000-C000-000000000046")]
    internal partial interface IDropSource
    {
        [PreserveSig] int QueryContinueDrag([MarshalAs(UnmanagedType.Bool)] bool escapePressed, uint keyState);
        [PreserveSig] int GiveFeedback(uint effect);
    }

    /// <summary>Escape or another button cancels; releasing the left button drops.</summary>
    [GeneratedComClass]
    internal sealed partial class DropSource : IDropSource
    {
        private const uint MK_LBUTTON = 0x0001, MK_RBUTTON = 0x0002, MK_MBUTTON = 0x0010;

        internal Func<bool, uint, int>? ContinueForTesting { get; init; }

        internal bool Cancelled { get; private set; }

        public int QueryContinueDrag(bool escapePressed, uint keyState)
        {
            int answer = ContinueForTesting?.Invoke(escapePressed, keyState)
                ?? (escapePressed || (keyState & (MK_RBUTTON | MK_MBUTTON)) != 0 ? DRAGDROP_S_CANCEL
                    : (keyState & MK_LBUTTON) == 0 ? DRAGDROP_S_DROP : S_OK);
            Cancelled |= answer == DRAGDROP_S_CANCEL;
            return answer;
        }

        public int GiveFeedback(uint effect) => DRAGDROP_S_USEDEFAULTCURSORS;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [LibraryImport("ole32.dll")] private static partial int OleInitialize(IntPtr reserved);
    [LibraryImport("ole32.dll")] private static partial void OleUninitialize();
    [LibraryImport("ole32.dll")] private static partial int DoDragDrop(IntPtr data, IntPtr source, uint allowed, out uint performed);
    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHParseDisplayName(string name, IntPtr context, out IntPtr item, uint attributesIn, out uint attributesOut);
    [LibraryImport("shell32.dll")] private static partial int SHCreateShellItemArrayFromIDLists(uint count, IntPtr* items, out IntPtr array);
    [LibraryImport("shell32.dll")] private static partial void ILFree(IntPtr item);
    [LibraryImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetCursorPos(out POINT point);
    [LibraryImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static partial bool ScreenToClient(IntPtr window, ref POINT point);
    [LibraryImport("user32.dll")] private static partial IntPtr SendMessageW(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
}
