using System.Buffers.Binary;
using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.Graphics;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Views;

/// <summary>
/// A pane of cells with one transparent image over it: the cells carry labels and colors, the image carries glyph
/// pixels, unsmoothed. A driver without pixel graphics shows the cells alone.
/// <para>
/// It is a layer of Core's <see cref="IPixelGraphicsDriver"/>, clipped as <c>GView</c> clips its layers, but it is
/// not a <c>GView</c>: that view animates and wakes the application 60 times a second, and these panes are still.
/// The image is built again only when the content or the size changes, so an idle pane costs nothing.
/// </para>
/// </summary>
internal abstract class BitmapView : TView
{
    // The panes on screen. UI thread only. The synchronizer is registered exactly while there is one.
    private static readonly List<BitmapView> s_shown = [];
    private static readonly Action<TProgram> s_synchronizer = Synchronize;

    private readonly List<TRect> _cells = [], _scratch = [];
    private readonly List<PixelRect> _clip = [];
    private readonly GraphicsPrimitive[] _primitive = new GraphicsPrimitive[1];
    private readonly PixelImage[] _images = new PixelImage[1];
    private IPixelGraphicsDriver? _driver;
    private PixelImage? _image;
    private bool _stale = true;
    private bool _member, _gone;

    protected BitmapView(TRect bounds) : base(bounds) => options |= Constants.Views.ofSelectable;

    /// <summary>The image as drawn last, or null. Tests.</summary>
    internal PixelImage? Image => _image;

    public void Invalidate()
    {
        _stale = true;
        DrawView();
    }

    public override void Draw()
    {
        DrawCells();
        Submit();
    }

    protected abstract void DrawCells();

    protected abstract void Paint(PixelSheet sheet, int cellWidth, int cellHeight);

    public override void SetState(ushort aState, bool enable)
    {
        base.SetState(aState, enable);
        if ((aState & (Constants.Views.sfVisible | Constants.Views.sfExposed)) == 0) return;
        if (!enable) RemoveLayer();
        UpdateMembership();
    }

    public override void ShutDown()
    {
        Leave();
        base.ShutDown();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) Leave();
        base.Dispose(disposing);
    }

    // Run before every presented frame: a window that moved over a pane changes its clip without redrawing it. The
    // driver ignores a layer that did not change.
    private static void Synchronize(TProgram program)
    {
        for (int i = 0; i < s_shown.Count; i++)
        {
            BitmapView view = s_shown[i];
            TView top = view;
            while (top.owner != null) top = top.owner;
            if (ReferenceEquals(top, program)) view.Submit();
        }
    }

    private void Submit()
    {
        if (_gone || TDisplay.driver is not IPixelGraphicsDriver driver)
        {
            RemoveLayer();
            return;
        }
        VisibleRegion.Compute(this, _cells, _scratch);
        int cellWidth = driver.CellPixelWidth, cellHeight = driver.CellPixelHeight;
        int width = size.x * cellWidth, height = size.y * cellHeight;
        if (_cells.Count == 0 || ImageFor(width, height) is not { } image)
        {
            RemoveLayer();
            return;
        }

        int left = origin.x, top = origin.y;
        for (TGroup? group = owner; group != null; group = group.owner)
        {
            left += group.origin.x;
            top += group.origin.y;
        }
        _clip.Clear();
        foreach (TRect r in _cells)
            _clip.Add(new PixelRect(r.a.x * cellWidth, r.a.y * cellHeight, (r.b.x - r.a.x) * cellWidth, (r.b.y - r.a.y) * cellHeight));
        _primitive[0] = GraphicsPrimitive.Image(0, left * cellWidth, top * cellHeight, width, height, GraphicsImageFilter.Nearest, 255);
        _images[0] = image;

        if (!ReferenceEquals(_driver, driver)) RemoveLayer();
        driver.SetGraphicsLayer(this, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_clip), _primitive, _images);
        _driver = driver;
    }

    private PixelImage? ImageFor(int width, int height)
    {
        if (width <= 0 || height <= 0 || size.x <= 0 || size.y <= 0
            || width > PixelImage.MaxDimension || height > PixelImage.MaxDimension)
            return null;
        if (!_stale && _image is { } held && held.Width == width && held.Height == height) return held;
        var sheet = new PixelSheet(width, height);
        Paint(sheet, width / size.x, height / size.y);
        _stale = false;
        return _image = new PixelImage(width, height, sheet.Rgba);
    }

    private void RemoveLayer()
    {
        _driver?.RemoveGraphicsLayer(this);
        _driver = null;
    }

    private void UpdateMembership()
    {
        const ushort shown = Constants.Views.sfExposed | Constants.Views.sfVisible;
        bool member = !_gone && (state & shown) == shown;
        if (member == _member) return;
        _member = member;
        if (member)
        {
            s_shown.Add(this);
            if (s_shown.Count == 1) PixelGraphicsSynchronization.Register(s_synchronizer);
        }
        else
        {
            s_shown.Remove(this);
            if (s_shown.Count == 0) PixelGraphicsSynchronization.Unregister(s_synchronizer);
        }
    }

    private void Leave()
    {
        _gone = true;
        UpdateMembership();
        RemoveLayer();
    }
}

/// <summary>A transparent RGBA sheet that takes glyph pixels as blocks.</summary>
internal sealed class PixelSheet(int width, int height)
{
    public byte[] Rgba { get; } = new byte[width * height * 4];

    public void Fill(int x, int y, int w, int h, uint rgba)
    {
        int x0 = Math.Max(0, x), y0 = Math.Max(0, y), x1 = Math.Min(width, x + w), y1 = Math.Min(height, y + h);
        for (int row = y0; row < y1; row++)
            for (int column = x0; column < x1; column++)
                BinaryPrimitives.WriteUInt32BigEndian(Rgba.AsSpan((row * width + column) * 4), rgba);
    }

    /// <summary>The largest whole scale at which a glyph fits the box, else the fraction that makes it fit.</summary>
    public static (int Width, int Height) Fitted(int glyphWidth, int glyphHeight, int boxWidth, int boxHeight)
    {
        int scale = Math.Min(boxWidth / glyphWidth, boxHeight / glyphHeight);
        if (scale >= 1) return (glyphWidth * scale, glyphHeight * scale);
        float fit = Math.Min((float)boxWidth / glyphWidth, (float)boxHeight / glyphHeight);
        return (Math.Max(1, (int)(glyphWidth * fit)), Math.Max(1, (int)(glyphHeight * fit)));
    }

    public void Glyph(TvfGlyph glyph, int x, int y, int outWidth, int outHeight, uint rgba)
    {
        for (int row = 0; row < outHeight; row++)
            for (int column = 0; column < outWidth; column++)
                if (glyph[column * glyph.Width / outWidth, row * glyph.Height / outHeight])
                    Fill(x + column, y + row, 1, 1, rgba);
    }

    /// <summary>What has no glyph: a crossed box, which no blank glyph can be taken for.</summary>
    public void Missing(int x, int y, int w, int h, uint rgba)
    {
        Fill(x, y, w, 1, rgba);
        Fill(x, y + h - 1, w, 1, rgba);
        Fill(x, y, 1, h, rgba);
        Fill(x + w - 1, y, 1, h, rgba);
        for (int row = 1; row < h - 1; row++)
        {
            int across = row * (w - 1) / Math.Max(1, h - 1);
            Fill(x + across, y + row, 1, 1, rgba);
            Fill(x + w - 1 - across, y + row, 1, 1, rgba);
        }
    }
}
