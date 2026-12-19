using TSharpVision;
using TSharpVision.Constants;
using TSharpVision.Tests.Infrastructure;
using Xunit;

namespace TSharpVision.Tests.Core;

[Collection("NonParallel")]
public sealed class CursorVisibilityTests : IDisposable
{
    private readonly DriverScope _driverScope = new(80, 25);

    public void Dispose() => _driverScope.Dispose();

    [Fact]
    public void ResetCursor_HidesCursor_WhenLocalCursorIsAboveView()
    {
        var v = new TView(new TRect(10, 5, 30, 15));
        v.state |= (ushort)(Views.sfVisible | Views.sfFocused | Views.sfCursorVis);
        v.SetCursor(3, -1);

        Assert.Equal(0, _driverScope.Driver.GetCursorType());
    }

    [Fact]
    public void ResetCursor_ShowsCursor_WhenLocalCursorIsInsideView()
    {
        var v = new TView(new TRect(10, 5, 30, 15));
        v.state |= (ushort)(Views.sfVisible | Views.sfFocused | Views.sfCursorVis);
        v.SetCursor(3, 2);

        Assert.NotEqual(0, _driverScope.Driver.GetCursorType());
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(25, 25)]
    [InlineData(99, 99)]
    [InlineData(100, 100)]
    [InlineData(255, 100)]
    [InlineData(0x0607, 25)] // BIOS scan lines: a line at the bottom
    [InlineData(0x0C0D, 25)] // what TView.ResetCursor sends when the driver reported no shape
    public void A_caret_value_is_hidden_a_line_or_a_block(int value, int expected) =>
        Assert.Equal(expected, TSharpVision.Drivers.CursorShape.Normalize((ushort)value));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_mode_change_does_not_make_the_shown_caret_the_one_of_insert_mode(bool overwrite)
    {
        ushort before = TScreen.CursorLines;
        try
        {
            TScreen.CursorLines = 25;
            var v = new TView(new TRect(10, 5, 30, 15));
            v.state |= (ushort)(Views.sfVisible | Views.sfFocused | Views.sfCursorVis | (overwrite ? Views.sfCursorIns : 0));
            v.SetCursor(3, 2);
            Assert.Equal(overwrite ? 100 : 25, _driverScope.Driver.GetCursorType());
            TScreen.SetVideoMode((ushort)TScreen.ScreenMode);
            Assert.Equal(25, TScreen.CursorLines);
            v.NormalCursor();
            v.ResetCursor();
            Assert.Equal(25, _driverScope.Driver.GetCursorType());
            v.BlockCursor();
            v.ResetCursor(); // a view without an owner does not refresh on a state change
            Assert.Equal(100, _driverScope.Driver.GetCursorType());
        }
        finally { TScreen.CursorLines = before; }
    }
}
