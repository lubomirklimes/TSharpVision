namespace TSharpVision.DialogDesigner.Model;

public sealed class DesignRect
{
    public int Left   { get; set; }
    public int Top    { get; set; }
    public int Right  { get; set; }
    public int Bottom { get; set; }

    public DesignRect() { }

    public DesignRect(int left, int top, int right, int bottom)
    {
        Left   = left;
        Top    = top;
        Right  = right;
        Bottom = bottom;
    }

    public int Width  => Right - Left;
    public int Height => Bottom - Top;

    public DesignRect Clone() => new DesignRect(Left, Top, Right, Bottom);

    public override string ToString() => $"({Left}, {Top}, {Right}, {Bottom})";

    public override bool Equals(object obj)
        => obj is DesignRect r && Left == r.Left && Top == r.Top && Right == r.Right && Bottom == r.Bottom;

    public override int GetHashCode()
        => HashCode.Combine(Left, Top, Right, Bottom);
}
