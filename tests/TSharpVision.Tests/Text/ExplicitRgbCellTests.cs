using System.Runtime.CompilerServices;
using TSharpVision;
using TSharpVision.Constants;
using TSharpVision.Tests.Infrastructure;
using TSharpVision.Text;
using Xunit;

namespace TSharpVision.Tests.Text;

/// <summary>
/// TV20e-6a-1 cell colour model: <see cref="TColorRGB"/>, the two optional RGB channels of <see cref="TScreenChar"/>,
/// the per-API keep/clear rule of the draw-buffer writers and the shared resolver.
/// </summary>
public sealed class ExplicitRgbCellTests
{
    private static readonly TColorRGB Black = new(0, 0, 0), White = new(0xFF, 0xFF, 0xFF), Odd = new(0x1234AB);
    private static readonly TColorRGB Orange = new(0xFF, 0x80, 0x00), Teal = new(0x00, 0x80, 0x80);

    // ---- value type and representation ---------------------------------------------------------------------------

    [Fact]
    public void Rgb_value_is_a_packed_24_bit_colour_with_value_equality()
    {
        Assert.Equal(0x1234ABu, Odd.Rgb);
        Assert.Equal((0x12, 0x34, 0xAB), (Odd.R, Odd.G, Odd.B));
        Assert.Equal(new TColorRGB(0x12, 0x34, 0xAB), Odd);
        Assert.True(Odd == new TColorRGB(0x1234AB));
        Assert.True(Black != White);
        Assert.Equal("#1234AB", Odd.ToString());
        Assert.Equal("#000000", Black.ToString());
        Assert.Equal(Odd.GetHashCode(), new TColorRGB(0x1234AB).GetHashCode());
        Assert.Throws<ArgumentOutOfRangeException>(() => new TColorRGB(0x1000000));
        Assert.Equal(4, Unsafe.SizeOf<TColorRGB>());
    }

    [Fact]
    public void Rgb_converts_to_the_packed_form_of_the_pixel_graphics_and_back()
    {
        uint rgba = Odd.Rgb << 8 | 0xFF;
        Assert.Equal(0x1234ABFFu, rgba);
        Assert.Equal(Odd, new TColorRGB(rgba >> 8));
        Assert.Throws<ArgumentOutOfRangeException>(() => new TColorRGB(rgba));      // the wrong form is refused
        Assert.Equal(new TColorRGB(0x00, 0x12, 0x34), new TColorRGB(0x001234u));    // unless its red is 0
    }

#pragma warning disable CS0649 // layout probe only
    private struct NullableChannelsLayout   // the rejected representation, measured for the report
    {
        public TColorAttr Attr; public byte Flags; public char Character; public int Payload;
        public TColorRGB? Foreground; public TColorRGB? Background;
    }
#pragma warning restore CS0649

    [Fact]
    public void Packed_channels_cost_eight_bytes_where_two_nullables_would_cost_sixteen()
    {
        Assert.Equal(16, Unsafe.SizeOf<TScreenChar>());
        Assert.Equal(8, Unsafe.SizeOf<TColorRGB?>());
        Assert.Equal(24, Unsafe.SizeOf<NullableChannelsLayout>());
        Assert.False(RuntimeHelpers.IsReferenceOrContainsReferences<TScreenChar>());
        Span<TScreenChar> stack = stackalloc TScreenChar[4];
        Assert.False(stack[3].HasRgbColors);
    }

    [Fact]
    public void Default_and_legacy_constructed_cells_are_palette_only()
    {
        Assert.Null(default(TScreenChar).ForegroundRgb);
        Assert.Null(default(TScreenChar).BackgroundRgb);
        Assert.False(default(TScreenChar).HasRgbColors);
        var cell = new TScreenChar('x', (TColorAttr)0x1E);
        Assert.False(cell.HasRgbColors);
        Assert.False(TScreenChar.CreateCluster("漢", 2, (TColorAttr)0x1E).HasRgbColors);
        Assert.False(TScreenChar.CreateTrail((TColorAttr)0x1E).HasRgbColors);
        Assert.False(new ScreenBuffer(4, 2).Data[7].HasRgbColors);
    }

    [Theory]
    [InlineData(0x000000u)]
    [InlineData(0xFFFFFFu)]
    [InlineData(0x1234ABu)]
    public void Every_rgb_value_including_black_is_an_explicit_colour(uint rgb)
    {
        var c = new TColorRGB(rgb);
        var cell = new TScreenChar('A', (TColorAttr)0x07, c, null);
        Assert.Equal(c, cell.ForegroundRgb);
        Assert.Null(cell.BackgroundRgb);
        cell = new TScreenChar('A', (TColorAttr)0x07, null, c);
        Assert.Null(cell.ForegroundRgb);
        Assert.Equal(c, cell.BackgroundRgb);
        Assert.True(cell.HasRgbColors);
    }

    [Fact]
    public void Channels_are_independent_and_reset_to_the_palette()
    {
        var cell = new TScreenChar('A', (TColorAttr)0x1E);
        cell.ForegroundRgb = Orange;
        Assert.Equal(Orange, cell.ForegroundRgb);
        Assert.Null(cell.BackgroundRgb);
        cell.BackgroundRgb = Black;
        Assert.Equal((Orange, Black), (cell.ForegroundRgb!.Value, cell.BackgroundRgb!.Value));
        cell.ForegroundRgb = null;
        Assert.Null(cell.ForegroundRgb);
        Assert.Equal(Black, cell.BackgroundRgb);
        cell.SetRgbColors(White, Odd);
        Assert.Equal((White, Odd), (cell.ForegroundRgb!.Value, cell.BackgroundRgb!.Value));
        cell.ResetRgbColors();
        Assert.False(cell.HasRgbColors);
        Assert.Equal((TColorAttr)0x1E, cell.Attr);
        Assert.Equal('A', cell.Character);
    }

    [Fact]
    public void Cells_differing_only_in_rgb_are_not_equal()
    {
        var a = new TScreenChar('A', (TColorAttr)0x1E);
        var b = a;
        Assert.True(a.Equals(b));
        b.BackgroundRgb = Black;
        Assert.False(a.Equals(b));
        a.BackgroundRgb = Black;
        Assert.True(a.Equals(b));
        b.BackgroundRgb = null;
        b.ForegroundRgb = Black;
        Assert.False(a.Equals(b));   // the same colour in the other channel is another cell
    }

    [Fact]
    public void Copies_spans_and_arrays_carry_both_channels()
    {
        var src = new TScreenChar[6];
        for (int i = 0; i < src.Length; i++) src[i] = new TScreenChar((char)('a' + i), (TColorAttr)0x17, new TColorRGB((uint)i), i % 2 == 0 ? Teal : null);
        var dst = new TScreenChar[6];
        src.AsSpan().CopyTo(dst);
        Assert.Equal(src, dst);
        var buffer = new ScreenBuffer(3, 2);
        src.AsSpan().CopyTo(buffer.Data);
        Assert.Equal(new TColorRGB(4), buffer.GetChar(1, 1).ForegroundRgb);
        Assert.Equal(Teal, buffer.GetChar(1, 1).BackgroundRgb);
        Array.Resize(ref dst, 8);
        Assert.Equal(src[5], dst[5]);
        Assert.False(dst[7].HasRgbColors);
    }

    // ---- the resolver --------------------------------------------------------------------------------------------

    private static readonly uint[] Table = Enumerable.Range(0, 16).Select(i => 0xFF000000u | (uint)(i * 0x111111)).ToArray();

    [Fact]
    public void Resolver_uses_the_table_per_palette_channel_and_the_exact_colour_per_explicit_channel()
    {
        var cell = new TScreenChar('A', (TColorAttr)0x9E);   // fg 14, bg 9 (bright background bit)
        Assert.Equal((Table[14], Table[9]), TScreenCellColors.Resolve(cell, Table));
        cell.ForegroundRgb = Odd;
        Assert.Equal((0xFF1234ABu, Table[9]), TScreenCellColors.Resolve(cell, Table));
        cell.SetRgbColors(null, Black);
        Assert.Equal((Table[14], 0xFF000000u), TScreenCellColors.Resolve(cell, Table));
        cell.SetRgbColors(White, Black);
        Assert.Equal((0xFFFFFFFFu, 0xFF000000u), TScreenCellColors.Resolve(cell, Table));
    }

    // ---- draw-buffer writers: the keep/clear rule ----------------------------------------------------------------

    private static TScreenChar[] RgbRow(int n = 12)
    {
        var row = new TScreenChar[n];
        for (int i = 0; i < n; i++) row[i] = new TScreenChar('.', (TColorAttr)0x70, Orange, Teal);
        return row;
    }

    private static void AssertRgb(ReadOnlySpan<TScreenChar> cells, TColorRGB? fg, TColorRGB? bg, string what)
    {
        for (int i = 0; i < cells.Length; i++)
        {
            Assert.True(fg == cells[i].ForegroundRgb, $"{what}: fg of cell {i}");
            Assert.True(bg == cells[i].BackgroundRgb, $"{what}: bg of cell {i}");
        }
    }

    [Fact]
    public void Palette_writes_clear_rgb_of_the_cells_they_write_and_nothing_else()
    {
        var row = RgbRow();
        new TDrawBuffer(row).moveChar(2, 'x', 0x1E, 3);
        AssertRgb(row.AsSpan(2, 3), null, null, "moveChar");
        AssertRgb(row.AsSpan(0, 2), Orange, Teal, "moveChar left");
        AssertRgb(row.AsSpan(5), Orange, Teal, "moveChar right");

        row = RgbRow();
        new TDrawBuffer(row).moveStr(1, "abc", 0x1E);
        AssertRgb(row.AsSpan(1, 3), null, null, "moveStr");
        AssertRgb(row.AsSpan(4), Orange, Teal, "moveStr right");

        row = RgbRow();
        new TDrawBuffer(row).moveStr(0, "ab", 0x1E, 5, 0);
        AssertRgb(row.AsSpan(0, 5), null, null, "moveStr padded");

        row = RgbRow();
        new TDrawBuffer(row).moveCStr(0, "~F~ile", 0x1F1E);
        AssertRgb(row.AsSpan(0, 4), null, null, "moveCStr");

        row = RgbRow();
        new TDrawBuffer(row).moveBuf(0, "abcd", 0x1E, 4);
        AssertRgb(row.AsSpan(0, 4), null, null, "moveBuf");

        row = RgbRow();
        new TDrawBuffer(row).moveChar(0, '\0', 0x4F, 3);   // attribute only
        AssertRgb(row.AsSpan(0, 3), null, null, "moveChar attribute-only");
        Assert.Equal('.', row[0].Character);

        row = RgbRow();
        new TDrawBuffer(row).putAttribute(3, 0x4F);
        AssertRgb(row.AsSpan(3, 1), null, null, "putAttribute");
        AssertRgb(row.AsSpan(4), Orange, Teal, "putAttribute right");
    }

    [Fact]
    public void Glyph_only_writes_keep_the_attribute_and_rgb()
    {
        var row = RgbRow();
        new TDrawBuffer(row).moveChar(0, 'x', 0, 4);
        AssertRgb(row.AsSpan(0, 4), Orange, Teal, "moveChar attr 0");
        Assert.Equal('x', row[3].Character);

        row = RgbRow();
        new TDrawBuffer(row).moveStr(0, "abc", 0);
        AssertRgb(row.AsSpan(0, 3), Orange, Teal, "moveStr attr 0");
        Assert.Equal((TColorAttr)0x70, row[1].Attr);

        row = RgbRow();
        new TDrawBuffer(row).moveBuf(0, "ab", 0, 2);
        AssertRgb(row.AsSpan(0, 2), Orange, Teal, "moveBuf attr 0");

        row = RgbRow();
        new TDrawBuffer(row).putChar(5, 'Q');
        AssertRgb(row.AsSpan(5, 1), Orange, Teal, "putChar");
        Assert.Equal('Q', row[5].Character);
    }

    [Fact]
    public void Rgb_overloads_do_the_palette_write_then_set_the_channels()
    {
        var row = new TScreenChar[10];
        var b = new TDrawBuffer(row);
        b.moveChar(0, ' ', 0x17, 10);
        b.moveChar(2, '#', 0x1E, 3, null, Orange);           // explicit background over a palette foreground
        Assert.Equal("  ###     ", new string(row.Select(c => c.Character).ToArray()));
        AssertRgb(row.AsSpan(2, 3), null, Orange, "mixed palette fg / rgb bg");
        AssertRgb(row.AsSpan(5), null, null, "untouched");
        Assert.Equal((TColorAttr)0x1E, row[3].Attr);         // the palette fallback stays the attribute

        b.moveStr(6, "ab", 0x1E, Teal, null);                 // explicit foreground over a palette background
        AssertRgb(row.AsSpan(6, 2), Teal, null, "rgb fg / palette bg");

        b.moveChar(0, 'x', 0x17, 100, White, Black);          // count clipped to the buffer
        AssertRgb(row, White, Black, "clipped fill");

        b.putRgbColors(4, null, Odd, 3);                       // channels only
        AssertRgb(row.AsSpan(4, 3), null, Odd, "putRgbColors");
        Assert.Equal('x', row[5].Character);
        b.putRgbColors(0, null, null, 10);                     // reset to the palette
        AssertRgb(row, null, null, "reset");
        b.putRgbColors(9, White, White, 5);                    // clipped at the end
        Assert.Equal(White, row[9].BackgroundRgb);
        b.putRgbColors(-1, White, White);                      // out of range: nothing
        b.putRgbColors(10, White, White);
        Assert.Null(row[0].BackgroundRgb);
    }

    [Fact]
    public void A_reused_buffer_never_leaks_rgb_into_new_palette_cells()
    {
        var row = new TScreenChar[20];
        var b = new TDrawBuffer(row);
        b.moveChar(0, '█', 0x1E, 20, Orange, Teal);
        for (int frame = 0; frame < 3; frame++)
        {
            b.moveChar(0, ' ', 0x07, 20);
            b.moveStr(0, "palette", 0x1E);
            AssertRgb(row, null, null, $"frame {frame}");
            b.moveStr(10, "rgb", 0x1E, Orange, null);
        }
    }

    [Fact]
    public void Wide_clusters_get_one_colour_model_on_every_cell()
    {
        var row = new TScreenChar[12];
        var b = new TDrawBuffer(row);
        b.moveChar(0, ' ', 0x07, 12);
        b.moveStr(0, "漢\U0001F600é", 0x1E, Orange, Teal);   // BMP wide, non-BMP emoji, combining sequence
        Assert.Equal("LtLtL", WideCellTests.Kinds(row).Substring(0, 5));
        AssertRgb(row.AsSpan(0, 5), Orange, Teal, "cluster cells");
        AssertRgb(row.AsSpan(5), null, null, "after");
        WideCellTests.AssertWellFormed(row);

        // Overwriting half a cluster: the blanked other half keeps its colours (a blank keeps the cell's colours).
        b.moveChar(1, 'x', 0x4F, 1);
        Assert.Equal(' ', row[0].Character);
        AssertRgb(row.AsSpan(0, 1), Orange, Teal, "blanked lead");
        AssertRgb(row.AsSpan(1, 1), null, null, "overwrite");
        WideCellTests.AssertWellFormed(row);

        // A glyph-only cluster write keeps the cells' colours, lead and trails alike.
        b.moveChar(0, ' ', 0x07, 12, White, Black);
        b.moveStr(0, "字", 0);
        AssertRgb(row.AsSpan(0, 2), White, Black, "glyph-only cluster");
        Assert.Equal(TScreenCellKind.Lead, row[0].Kind);
    }

    [Fact]
    public void Legacy_profile_writers_follow_the_same_rule()
    {
        try
        {
            TextLayout.ProfileOverride = TextWidthProfile.Legacy;
            var row = RgbRow();
            var b = new TDrawBuffer(row);
            b.moveStr(0, "ab", 0);
            AssertRgb(row.AsSpan(0, 2), Orange, Teal, "legacy glyph-only");
            b.moveStr(0, "ab", 0x1E);
            AssertRgb(row.AsSpan(0, 2), null, null, "legacy palette");
            b.moveStr(4, "cd", 0x1E, White, null);
            AssertRgb(row.AsSpan(4, 2), White, null, "legacy rgb overload");
            b.putChar(8, 'z');
            AssertRgb(row.AsSpan(8, 1), Orange, Teal, "legacy putChar");
        }
        finally
        {
            TextLayout.ProfileOverride = TextWidthProfile.Default;
        }
    }
}

/// <summary>TV20e-6a-1: explicit RGB through the view hierarchy (TVWrite copies, shadows, occlusion).</summary>
[Collection("NonParallel")]
public sealed class ExplicitRgbViewTests : IDisposable
{
    private const int Width = 30, Height = 8;
    private readonly DriverScope _ds = new(Width, Height);
    public void Dispose() => _ds.Dispose();

    private static readonly TColorRGB Fixed = new(0x12, 0x34, 0xAB);

    private sealed class RgbView(TRect bounds) : TView(bounds)
    {
        public TColorRGB? Background { get; set; } = Fixed;

        public override void Draw()
        {
            Span<TScreenChar> cells = stackalloc TScreenChar[Math.Max(1, size.x)];
            var b = new TDrawBuffer(cells);
            b.moveChar(0, '#', 0x1E, size.x, null, Background);
            for (int y = 0; y < size.y; y++) WriteLine(0, y, size.x, 1, b);
        }
    }

    private static TGroup Root()
    {
        var root = new TGroup(new TRect(0, 0, Width, Height));
        root.buffer = TScreen.ScreenBuffer;
        root.state |= (ushort)(Views.sfVisible | Views.sfExposed);
        return root;
    }

    private static TScreenChar At(int x, int y) => TScreen.ScreenBuffer!.Data[y * Width + x];

    [Fact]
    public void Views_copy_explicit_rgb_to_the_screen_and_an_rgb_only_redraw_reaches_it()
    {
        TGroup root = Root();
        var view = new RgbView(new TRect(2, 1, 12, 4));
        root.Insert(view);
        root.Redraw();
        Assert.Equal(Fixed, At(2, 1).BackgroundRgb);
        Assert.Null(At(2, 1).ForegroundRgb);
        Assert.Null(At(1, 1).BackgroundRgb);

        // Same glyph, same attribute, only the RGB changes: the screen cell changes.
        TScreenChar before = At(5, 2);
        view.Background = new TColorRGB(0xFF8000);
        view.DrawView();
        Assert.Equal('#', At(5, 2).Character);
        Assert.Equal(before.Attr, At(5, 2).Attr);
        Assert.Equal(new TColorRGB(0xFF8000), At(5, 2).BackgroundRgb);
        Assert.False(before.Equals(At(5, 2)));

        view.Background = null;   // back to the palette
        view.DrawView();
        Assert.False(At(5, 2).HasRgbColors);
    }

    [Fact]
    public void Shadows_replace_the_colours_and_occlusion_keeps_the_lower_cells()
    {
        TGroup root = Root();
        var under = new RgbView(new TRect(0, 0, Width, Height));
        root.Insert(under);
        var window = new TGroup(new TRect(4, 1, 12, 4));
        window.state |= (ushort)(Views.sfVisible | Views.sfShadow);
        window.buffer = null;
        var top = new RgbView(new TRect(0, 0, 8, 3)) { Background = new TColorRGB(0x00FF00) };
        window.Insert(top);
        root.Insert(window);
        root.Redraw();

        Assert.Equal(new TColorRGB(0x00FF00), At(5, 2).BackgroundRgb);   // the upper window
        Assert.Equal(Fixed, At(1, 2).BackgroundRgb);                      // the lower view beside it
        TScreenChar shadow = At(12, 2);                                    // the right shadow strip
        Assert.Equal((TColorAttr)0x08, shadow.Attr);
        Assert.False(shadow.HasRgbColors);
        Assert.Equal('#', shadow.Character);

        window.Hide();                                                     // the lower view repaints its RGB cells
        Assert.Equal(Fixed, At(5, 2).BackgroundRgb);
        Assert.Equal(Fixed, At(12, 2).BackgroundRgb);
    }
}
