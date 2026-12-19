using System.Runtime.InteropServices;

namespace TSharpVision.Drivers.SDL.Gpu.Styled;

/// <summary>Shape kinds of <see cref="StyledShapeInstance"/> (StyledShapeFrag.hlsl).</summary>
internal enum StyledShapeKind
{
    /// <summary>Rounded rectangle, optional inner border ring. Radius 0 is a plain (pixel-exact) rectangle.</summary>
    RoundedRect = 0,
    /// <summary>Soft shadow of a rounded rectangle, blurred over <see cref="StyledShapeInstance.Soft"/> pixels.</summary>
    Shadow = 1,
    /// <summary>A cross (×) over the box diagonals, stroke width <see cref="StyledShapeInstance.Border"/>.</summary>
    Cross = 2,
    /// <summary>A check mark polyline inside the box, stroke width <see cref="StyledShapeInstance.Border"/>.</summary>
    Check = 3,
    /// <summary>
    /// A chevron inside the box, stroke width <see cref="StyledShapeInstance.Border"/>, direction in
    /// <see cref="StyledShapeInstance.Radius"/> (<see cref="StyledChevron"/>).
    /// </summary>
    Chevron = 4,
    /// <summary>
    /// The box filled with Fill and dots of <see cref="StyledShapeInstance.Border"/> device pixels in Stroke,
    /// pattern in <see cref="StyledShapeInstance.Radius"/> (<see cref="StyledPattern"/>), anchored to device pixels.
    /// </summary>
    Pattern = 5,
}

/// <summary>Patterns of <see cref="StyledShapeKind.Pattern"/> (StyledShapeFrag.hlsl kind 5).</summary>
internal enum StyledPattern
{
    /// <summary>Alternating dots (a 50 % dither; on a one-unit strip: a dotted line).</summary>
    Checker = 0,
    /// <summary>Alternating one-unit horizontal lines.</summary>
    Lines = 1,
}

/// <summary>Chevron directions (StyledShapeFrag.hlsl kind 4).</summary>
internal enum StyledChevron
{
    Up = 0,
    Down = 1,
    Left = 2,
    Right = 3,
}

/// <summary>
/// One styled primitive, 64 bytes, instance-rate (StyledShapeVert.hlsl). Coordinates are grid device pixels (the
/// viewport origin is applied by the viewport). <see cref="ClipX0"/>.. is one clip rectangle in device pixels, always
/// integers: the vertex shader rasterises only inside it, so it acts as a per-region scissor. Colours are straight-alpha
/// RGBA bytes.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal struct StyledShapeInstance
{
    public const int Size = 64;

    public float X0, Y0, X1, Y1;
    public float ClipX0, ClipY0, ClipX1, ClipY1;
    public float Radius, Border, Soft, Kind;
    public byte FillR, FillG, FillB, FillA;
    public byte StrokeR, StrokeG, StrokeB, StrokeA;
    public uint Reserved0, Reserved1;

    public readonly StyledShapeKind ShapeKind => (StyledShapeKind)(int)Kind;
    public readonly uint FillRgba => (uint)(FillR << 24 | FillG << 16 | FillB << 8 | FillA);
    public readonly uint StrokeRgba => (uint)(StrokeR << 24 | StrokeG << 16 | StrokeB << 8 | StrokeA);

    /// <summary>True when the clipped quad covers no pixel.</summary>
    public readonly bool IsClippedAway
    {
        get
        {
            float grow = Soft + 1f;
            return Math.Min(X1 + grow, ClipX1) <= Math.Max(X0 - grow, ClipX0)
                || Math.Min(Y1 + grow, ClipY1) <= Math.Max(Y0 - grow, ClipY0);
        }
    }
}
