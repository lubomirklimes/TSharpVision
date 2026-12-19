namespace TSharpVision.Graphics;

/// <summary>
/// Base of the objects drawn inside a <see cref="GView"/>; the <c>gObject</c> of the original TVGraph.
/// <see cref="GraphDraw"/> receives the view's pixel rectangle; subclasses map their logical
/// 10000 × 7500 geometry onto it with <see cref="GraphConstants.GlobalToPhysical"/>.
/// Both methods run on the UI thread.
/// </summary>
public abstract class GObject
{
    /// <summary>Colour as 0xRRGGBBAA.</summary>
    public uint Color { get; set; }

    /// <summary>Creates an object with the given colour.</summary>
    protected GObject(uint color) { Color = color; }

    /// <summary>
    /// Draws the object into the given pixel rectangle of the view. Called on every draw and, in a view without animated
    /// objects, also on every pass of the event loop to find changes: it must only draw the object's state, not change it.
    /// </summary>
    public abstract void GraphDraw(
        GraphicsCanvas canvas,
        int pixelX, int pixelY, int pixelW, int pixelH);

    /// <summary>
    /// Animation tick ("prod"). Does nothing by default; moving objects override it.
    /// <see cref="GView"/> calls it at <see cref="GView.TickHz"/> on the UI thread. The override itself is what makes a
    /// view tick: a view in which no object overrides this method runs no timer, so an object whose drawing depends on
    /// time must override it, even with an empty body.
    /// </summary>
    public virtual void GraphProd() { }

    /// <summary>Changes <see cref="Color"/>.</summary>
    public void ChangeColor(uint color) { Color = color; }
}
