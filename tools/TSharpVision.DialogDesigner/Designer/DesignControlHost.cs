using TSharpVision;
using TSharpVision.Constants;
using TSharpVision.DialogDesigner.Model;

namespace TSharpVision.DialogDesigner.Designer;

/// <summary>
/// Holds the live view of one design control on the surface. The host takes no input
/// (the surface does all hit testing) and switches its control to the selection colors
/// while selected: every color role of the control
/// (focusable or not: static text and labels too) is drawn on red, white for text and
/// yellow for emphasis and shortcuts. With the black-and-white or monochrome application
/// palette, which have no red, it falls back to the selection entries the surface palette
/// adds after the 32 dialog entries. The primary selection also shows the resize handle
/// in its lower-right cell.
/// </summary>
internal sealed class DesignControlHost : TGroup
{
    /// <summary>Surface palette entries added after the dialog's 32.</summary>
    public const int SelText = 33, SelEmphasis = 34, SelShortcut = 35;

    /// <summary>Selection attributes with the color application palette: white and yellow on red.</summary>
    public const byte RedText = 0x4F, RedEmphasis = 0x4E;

    private static readonly TPalette NormalPalette = MakeNormal();
    private static readonly TPalette SelectedPalette = MakeSelected();

    public string ControlId { get; }
    public bool IsSelected { get; private set; }
    public bool ShowHandle { get; private set; }

    public DesignControlHost(TRect bounds, DesignControlData control) : base(bounds)
    {
        ControlId = control.Id;
        options = 0;
        eventMask = 0;
        var view = DesignControlRenderer.CreateView(control, new TRect(0, 0, size.x, size.y));
        if (view != null)
        {
            view.options &= unchecked((ushort)~Views.ofSelectable);
            Insert(view);
        }
    }

    public void SetSelected(bool selected, bool handle)
    {
        if (IsSelected == selected && ShowHandle == handle) return;
        IsSelected = selected;
        ShowHandle = selected && handle;
        DrawView();
    }

    public override void Draw()
    {
        base.Draw();
        if (ShowHandle && size.x > 0 && size.y > 0)
            WriteChar(size.x - 1, size.y - 1, TSharpVisionGlyphs.FrameBottomRight, (byte)SelShortcut, 1);
    }

    public override void HandleEvent(ref TEvent ev)
    {
        // Display only: the design surface interprets all input.
    }

    public override TPalette GetPalette() => IsSelected ? SelectedPalette : NormalPalette;

    public override byte MapColor(int index)
    {
        if (!IsSelected || !ColorPalette()) return base.MapColor(index);
        int role = index > 0 && index <= SelectedPalette.Size ? SelectedPalette[index] : SelText;
        return role == SelText ? RedText : RedEmphasis;
    }

    private bool ColorPalette()
    {
        TView v = this;
        while (v.owner != null) v = v.owner;
        return v is not TProgram app || app.AppPalette == TProgram.AP.Color;
    }

    private static TPalette MakeNormal()
    {
        var chars = new char[35];
        for (int i = 0; i < chars.Length; i++) chars[i] = (char)(i + 1);
        return new TPalette(new string(chars), chars.Length);
    }

    private static TPalette MakeSelected()
    {
        // Dialog color roles (1-based): label/button/cluster/input/list "selected" roles
        // get the emphasis color, shortcut roles the shortcut color, the rest plain text.
        int[] emphasis = { 8, 11, 12, 17, 20, 27, 28 };
        int[] shortcut = { 9, 14, 18, 21, 22 };
        var chars = new char[35];
        for (int role = 1; role <= 32; role++)
            chars[role - 1] = (char)(emphasis.Contains(role) ? SelEmphasis : shortcut.Contains(role) ? SelShortcut : SelText);
        chars[32] = (char)SelText;
        chars[33] = (char)SelEmphasis;
        chars[34] = (char)SelShortcut;
        return new TPalette(new string(chars), chars.Length);
    }
}
