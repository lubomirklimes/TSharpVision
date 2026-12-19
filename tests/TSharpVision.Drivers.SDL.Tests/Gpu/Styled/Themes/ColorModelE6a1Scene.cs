using TSharpVision.Drivers;
using TSharpVision.Semantics;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-6a-1 visual fixture: an 80x25 program (<see cref="ModernDialogApp"/>) with one window whose interior is a custom
/// <see cref="TView.Draw"/> view (no semantic adapter: Keep cells) showing the two colour sources side by side:
/// <list type="bullet">
/// <item>palette-only text and background (yellow / white on blue), adapting to every styled theme;</item>
/// <item>a fixed RGB foreground + background region, identical in every theme;</item>
/// <item>explicit FG over a palette BG, and a palette FG over an explicit BG (full blocks and blanks, so a pixel at a
/// cell's centre is exactly the channel under test);</item>
/// <item>a Tetris-like grid of the twelve chromatic indices (pieces two cells wide);</item>
/// <item>a Help-like panel in the THelpViewer colours (black on cyan, highlighted keywords), with no help adapter.</item>
/// </list>
/// <see cref="ShowOverlap"/> adds a second window whose shadow falls on the fixed region.
/// </summary>
internal sealed class ColorModelE6a1Scene : IDisposable
{
    public static readonly TColorRGB FixedBg = new(0x8B1E3F), FixedFg = new(0xF0F0E8);
    public static readonly TColorRGB ExplicitFg = new(0xFF8000), ExplicitBg = new(0x204020);
    /// <summary>The twelve chromatic cell indices of the grid, in order.</summary>
    public static readonly int[] GridIndices = [1, 2, 3, 4, 5, 6, 9, 10, 11, 12, 13, 14];

    // View-local rows and columns of the probes.
    public const int PaletteRow = 0, BlankRow = 2, FixedRow = 3, MixedRow = 4, GridRow = 6, HelpRow = 10;
    public const int FixedCol = 2, MixedRgbFgCol = 1, MixedPaletteBgCol = 5, MixedPaletteFgCol = 23, MixedRgbBgCol = 27;

    private readonly IDriver? _previousDriver;
    public readonly NullDriver Driver;
    public readonly ModernDialogApp App;
    public readonly TWindow Window;
    public readonly ColorModelView View;
    public TWindow? Overlap;

    public ColorModelE6a1Scene(ushort cols = 80, ushort rows = 25)
    {
        _previousDriver = TDisplay.driver;
        Driver = new NullDriver(cols, rows);
        Driver.Initialize();
        TDisplay.driver = Driver;
        TScreen.ScreenBuffer = Driver.AllocateScreenBuffer();
        StyledTestScene.ResetQueue();
        App = new ModernDialogApp();
        Window = new TWindow(new TRect(2, 1, 64, 20), "Colour model", 1);
        TRect inner = Window.GetExtent();
        inner.Grow(-1, -1);
        View = new ColorModelView(inner);
        Window.Insert(View);
        App.DeskTop!.Insert(Window);
        App.Redraw();
    }

    /// <summary>A second window over the right of the fixed region; its classic shadow falls on fixed RGB cells.</summary>
    public ColorModelE6a1Scene ShowOverlap()
    {
        Overlap = new TWindow(new TRect(30, 2, 50, 5), "Over", 2);
        App.DeskTop!.Insert(Overlap);
        App.Redraw();
        return this;
    }

    /// <summary>Screen cell of the view-local cell (<paramref name="x"/>, <paramref name="y"/>).</summary>
    public TPoint ScreenCell(int x, int y) => View.MakeGlobal(new TPoint(x, y));

    public SemanticSnapshot Capture() => SemanticCapture.BuilderFor(App).Capture(App, ScreenGeneration.Current);

    public ScreenBuffer Screen => TScreen.ScreenBuffer!;

    public void Dispose()
    {
        TDisplay.driver = Driver;
        App.ShutDown();
        StyledTestScene.ResetQueue();
        TDisplay.driver = _previousDriver;
    }

    /// <summary>The custom view (Keep content): palette cells and explicit RGB cells drawn with the TDrawBuffer API.</summary>
    internal sealed class ColorModelView(TRect bounds) : TView(bounds)
    {
        /// <summary>The fixed region's background (an RGB-only change repaints the same glyphs and attributes).</summary>
        public TColorRGB FixedBackground { get; set; } = FixedBg;

        public override void Draw()
        {
            Span<TScreenChar> cells = stackalloc TScreenChar[Math.Max(1, size.x)];
            var b = new TDrawBuffer(cells);
            for (int y = 0; y < size.y; y++)
            {
                b.moveChar(0, ' ', 0x17, size.x);                       // palette: light grey on blue
                switch (y)
                {
                    case PaletteRow:
                        b.moveStr(1, "Palette text follows the theme", 0x1E);
                        break;
                    case PaletteRow + 1:
                        b.moveStr(1, "White on blue, yellow on blue: indices 15/14 on 1", 0x1F);
                        break;
                    case FixedRow:
                        b.moveChar(0, ' ', 0x1F, 24, FixedFg, FixedBackground);        // fixed RGB region
                        b.moveStr(FixedCol + 3, "Fixed RGB #8B1E3F", 0, FixedFg, FixedBackground);
                        b.moveChar(FixedCol, '█', 0x1F, 2, FixedFg, FixedBackground);
                        break;
                    case MixedRow:
                        b.moveChar(MixedRgbFgCol, '█', 0x1E, 4, ExplicitFg, null);      // explicit FG / palette BG
                        b.moveChar(MixedPaletteBgCol, ' ', 0x1E, 4, ExplicitFg, null);
                        b.moveStr(MixedPaletteBgCol + 5, "rgb fg", 0x1E, ExplicitFg, null);
                        b.moveChar(MixedPaletteFgCol, '█', 0x1E, 4, null, ExplicitBg);  // palette FG / explicit BG
                        b.moveChar(MixedRgbBgCol, ' ', 0x1E, 4, null, ExplicitBg);
                        b.moveStr(MixedRgbBgCol + 5, "rgb bg", 0x1E, null, ExplicitBg);
                        break;
                    case >= GridRow and < GridRow + 3:
                        b.moveChar(0, ' ', 0x07, 2 + GridIndices.Length * 2);   // a black well (index 0)
                        for (int i = 0; i < GridIndices.Length; i++)
                            if ((i + y) % 3 != 0)
                                b.moveChar(1 + i * 2, ' ', (ushort)(GridIndices[i] << 4 | 0x0F), 2);
                        break;
                    case >= HelpRow and < HelpRow + 6:
                        b.moveChar(0, ' ', 0x30, size.x);                   // help text: black on cyan
                        if (y == HelpRow) b.moveStr(1, "Help-like panel: palette colours only", 0x30);
                        if (y == HelpRow + 2)
                        {
                            b.moveStr(1, "See also", 0x30);
                            b.moveStr(10, " Keyword ", 0x3E);                  // keyword: yellow on cyan
                            b.moveStr(20, " Selected ", 0x1E);                 // selected keyword: yellow on blue
                        }
                        break;
                }
                WriteLine(0, y, size.x, 1, b);
            }
        }
    }
}
