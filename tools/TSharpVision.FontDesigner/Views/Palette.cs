namespace TSharpVision.FontDesigner.Views;

/// <summary>
/// The colors of the bitmap panes: explicit RGB, so that ink and paper look the same in every theme and no cell
/// palette remaps them. A driver without RGB shows the attributes.
/// </summary>
internal static class Palette
{
    public static readonly TColorRGB Paper = new(0x14, 0x1B, 0x2D);
    public static readonly TColorRGB PixelOff = new(0x22, 0x2C, 0x42);
    public static readonly TColorRGB PixelOffAlternate = new(0x2C, 0x38, 0x52);
    public static readonly TColorRGB PixelOn = new(0xF4, 0xF1, 0xE4);
    public static readonly TColorRGB PixelOnAlternate = new(0xD9, 0xD5, 0xC5);
    public static readonly TColorRGB Label = new(0xE8, 0xEC, 0xF4);
    public static readonly TColorRGB LabelUnmapped = new(0xE0, 0xB0, 0x60);
    public static readonly TColorRGB Selected = new(0x24, 0x5C, 0xB0);
    public static readonly TColorRGB SelectedUnfocused = new(0x3C, 0x48, 0x60);
    public static readonly TColorRGB Cursor = new(0xE8, 0x50, 0x30);
    public static readonly TColorRGB BaselineMark = new(0x70, 0xC0, 0x90);

    public const uint Ink = 0xF4F1E4FF;
    public const uint Missing = 0xE85030FF;
    public const uint PaneCell = 0x222C42FF;
    public const uint PaneCellAlternate = 0x2C3852FF;
    public const uint PaneOutside = 0x0D1220FF;
    public const uint PaneBaseline = 0x70C090FF;
    public const uint SourceInk = 0x80E090FF;
    public const uint TargetInk = 0xF07070FF;
    public const uint CroppedInk = 0xF0B040FF;

    public const ushort PaperAttr = 0x1F;
    public const ushort SelectedAttr = 0x3F;
    public const ushort InkAttr = 0x70;
}
