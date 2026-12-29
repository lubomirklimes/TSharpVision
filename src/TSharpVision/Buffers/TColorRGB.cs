using System.Globalization;

namespace TSharpVision;

/// <summary>
/// An exact 24-bit RGB colour for one channel of a <see cref="TScreenChar"/> (<see cref="TScreenChar.ForegroundRgb"/>,
/// <see cref="TScreenChar.BackgroundRgb"/>). Every value from <c>#000000</c> to <c>#FFFFFF</c> is a colour; the absence
/// of an explicit colour is expressed with <c>null</c> (<see cref="Nullable{T}"/>), never with a reserved value.
/// </summary>
/// <remarks>
/// Explicit colours are drawn exactly by RGB-capable drivers and are not remapped by a styled theme. Drivers that only
/// draw the 16 attribute colours draw the cell's <see cref="TScreenChar.Attr"/> instead.
/// <para>
/// The packed form of this type is <c>0xRRGGBB</c>. The pixel graphics API (<c>GraphicsCanvas</c>,
/// <see cref="TSharpVision.Drivers.GraphicsPrimitive"/>) packs <c>0xRRGGBBAA</c> into the same <see cref="uint"/>, with the alpha value in the low byte. The two are not
/// interchangeable: an opaque colour for the canvas is <c>color.Rgb &lt;&lt; 8 | 0xFF</c>, and the way back is
/// <c>new TColorRGB(rgba &gt;&gt; 8)</c>.
/// </para>
/// </remarks>
public readonly struct TColorRGB : IEquatable<TColorRGB>
{
    private readonly uint _rgb;

    /// <summary>Creates a colour from its red, green and blue components.</summary>
    public TColorRGB(byte red, byte green, byte blue) => _rgb = (uint)(red << 16 | green << 8 | blue);

    /// <summary>Creates a colour from a packed <c>0xRRGGBB</c> value, not from the <c>0xRRGGBBAA</c> of the pixel graphics API.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value has bits above the low 24.</exception>
    public TColorRGB(uint rgb)
    {
        if (rgb > 0xFFFFFF) throw new ArgumentOutOfRangeException(nameof(rgb), rgb, "An RGB colour is 0xRRGGBB (24 bits).");
        _rgb = rgb;
    }

    /// <summary>The red component.</summary>
    public byte R => (byte)(_rgb >> 16);
    /// <summary>The green component.</summary>
    public byte G => (byte)(_rgb >> 8);
    /// <summary>The blue component.</summary>
    public byte B => (byte)_rgb;
    /// <summary>The colour packed as <c>0xRRGGBB</c>.</summary>
    public uint Rgb => _rgb;

    /// <summary>Tests equality of the three components.</summary>
    public bool Equals(TColorRGB other) => _rgb == other._rgb;
    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is TColorRGB o && Equals(o);
    /// <inheritdoc />
    public override int GetHashCode() => (int)_rgb;
    /// <summary>Tests whether the three components match.</summary>
    public static bool operator ==(TColorRGB a, TColorRGB b) => a._rgb == b._rgb;
    /// <summary>Tests whether any component differs.</summary>
    public static bool operator !=(TColorRGB a, TColorRGB b) => a._rgb != b._rgb;

    /// <summary>The colour as <c>#RRGGBB</c>.</summary>
    public override string ToString() => "#" + _rgb.ToString("X6", CultureInfo.InvariantCulture);
}
