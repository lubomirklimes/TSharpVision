using TSharpVision;

namespace TSharpVision.Tests.Infrastructure;

/// <summary>
/// Views of an assembly to which the framework grants no <c>InternalsVisibleTo</c>, as an application has them: whatever they
/// say about themselves goes through the public <see cref="TView.DescribeSurface"/>. Do not add this assembly to that list.
/// </summary>
public class SurfaceConsumerView(TRect bounds, byte attribute = 0x1E) : TView(bounds)
{
    /// <summary>What <see cref="DescribeSurface"/> does; null: nothing.</summary>
    public Action<SurfaceDescription>? Describe { get; set; }

    public int Calls { get; private set; }

    public override void Draw()
    {
        Span<TScreenChar> row = stackalloc TScreenChar[Math.Max(1, size.x)];
        var b = new TDrawBuffer(row);
        b.moveChar(0, 'x', attribute, size.x);
        WriteLine(0, 0, size.x, size.y, b);
    }

    protected override void DescribeSurface(SurfaceDescription surface)
    {
        Calls++;
        Describe?.Invoke(surface);
    }
}

/// <summary>Derived from a described view, with a drawing its base does not know.</summary>
public sealed class SurfaceConsumerRedrawn(TRect bounds) : SurfaceConsumerView(bounds)
{
    public override void Draw() => base.Draw();
}

/// <summary>The same, and it says that the description of its base still holds.</summary>
public sealed class SurfaceConsumerRedescribed(TRect bounds) : SurfaceConsumerView(bounds)
{
    public override void Draw() => base.Draw();
    protected override void DescribeSurface(SurfaceDescription surface) => base.DescribeSurface(surface);
}

/// <summary>A framework control with its own <c>Draw</c>, described as the control it is.</summary>
public sealed class SurfaceConsumerList(TRect bounds) : TListBox(bounds, 1, null)
{
    public bool BuiltIn { get; private set; }
    public override void Draw() => base.Draw();
    protected override void DescribeSurface(SurfaceDescription surface) => BuiltIn = surface.UseBuiltInRole();
}

/// <summary>As <see cref="SurfaceConsumerList"/>, for a control whose characters a styled theme does not show.</summary>
public sealed class SurfaceConsumerButton(TRect bounds) : TButton(bounds, "~O~K", 10, 0)
{
    public bool? BuiltIn { get; private set; }
    public override void Draw() => base.Draw();
    protected override void DescribeSurface(SurfaceDescription surface) => BuiltIn = surface.UseBuiltInRole();
}

/// <summary>A stock control that keeps its own drawing; only its description fails.</summary>
public sealed class SurfaceConsumerFailingMemo(TRect bounds) : TMemo(bounds, null, null, null, 256)
{
    protected override void DescribeSurface(SurfaceDescription surface)
    {
        surface.SetRole(SurfaceRole.Panel);
        throw new InvalidOperationException("consumer failure");
    }
}
