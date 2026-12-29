namespace TSharpVision.Drivers;

/// <summary>
/// Reads the caret shape value core sends to a driver (<see cref="IDriver.SetCursorType"/>). The value is a height in
/// percent of a cell (100 is a block), or, when its high byte is set, a pair of BIOS scan lines such as
/// <c>0x0C0D</c> or <c>0x0607</c>, which is a line at the bottom of the cell. Zero hides the caret.
/// </summary>
internal static class CursorShape
{
    /// <summary>The insert caret: a line of a quarter of the cell, as a console draws it.</summary>
    public const ushort Line = 25;
    /// <summary>The overwrite caret.</summary>
    public const ushort Block = 100;

    /// <summary>The shape as zero (hidden), a percentage below 100 (a line) or <see cref="Block"/>.</summary>
    public static ushort Normalize(ushort cursorType) =>
        cursorType < Block ? cursorType : cursorType > byte.MaxValue ? Line : Block;
}
