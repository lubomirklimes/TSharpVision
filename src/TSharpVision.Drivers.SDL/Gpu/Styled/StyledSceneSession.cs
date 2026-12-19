using TSharpVision.Semantics;

namespace TSharpVision.Drivers.SDL.Gpu.Styled;

/// <summary>
/// The owner-scoped link from the UI-thread <see cref="SemanticFramePublisher"/> to one SDL GPU driver, alive
/// only while the experimental styled mode is on. It is an internal scene observer (it runs at the pre-present point,
/// on the UI thread, in every loop that presents, nested modal loops included) and keeps <b>exactly one</b> publisher,
/// attached to the program that presents through its driver.
/// </summary>
/// <remarks>
/// <para><b>Attach.</b> The first pre-present pass of a program whose display driver is this session's driver creates
/// the publisher for that program and asks for a present (the publisher's first capture runs at the next pass, and the
/// requested present makes sure that pass is not blocked waiting for input).</para>
/// <para><b>Swap.</b> When another program presents through the same driver, the old publisher is disposed and one is
/// attached to the new program; programs presenting through another driver are ignored. A program that was shut down
/// keeps no registration alive beyond the next swap or the session's disposal (the publisher holds it weakly).</para>
/// <para><b>Scenes.</b> <see cref="OnScene"/> hands the immutable snapshot to the renderer and requests a present, so a
/// scene-only change (<see cref="Invalidate"/>: theme switch, later hover) reaches the screen even when no cell
/// changed. <see cref="WantsScene"/> is false once styled rendering became unavailable: no capture then.</para>
/// <para><b>Detach.</b> <see cref="Dispose"/> (style disabled, driver shutdown) unregisters the observer, disposes the
/// publisher and clears the renderer's scene, so the next frame is classic.</para>
/// </remarks>
internal sealed class StyledSceneSession : ISemanticSceneConsumer, IDisposable
{
    private readonly object _driver;
    private readonly Func<bool> _available;
    private readonly Action<SemanticSnapshot?> _publish;
    private readonly Action _requestPresent;
    private readonly Action<TProgram> _observer;
    private SemanticFramePublisher? _publisher;
    private WeakReference<TProgram>? _program;
    private bool _disposed;

    /// <param name="driver">The driver whose programs this session describes (identity with <see cref="TDisplay.driver"/>).</param>
    /// <param name="available">False once styled rendering cannot be drawn (no shader pipeline, styled resources failed).</param>
    /// <param name="publish">Stores the latest scene for the renderer (UI thread; null clears it).</param>
    /// <param name="requestPresent">Marks the driver dirty so the next <c>PumpMessages</c> presents.</param>
    public StyledSceneSession(object driver, Func<bool> available, Action<SemanticSnapshot?> publish, Action requestPresent)
    {
        _driver = driver ?? throw new ArgumentNullException(nameof(driver));
        _available = available;
        _publish = publish;
        _requestPresent = requestPresent;
        _observer = OnBeforePresent;
        PixelGraphicsSynchronization.RegisterSceneObserver(_observer);
    }

    /// <summary>Publishers created so far (one per attached program).</summary>
    public long Attachments { get; private set; }

    /// <summary>The live publisher, or null before the first present / after disposal. Tests.</summary>
    internal SemanticFramePublisher? PublisherForTesting => _publisher;

    public bool IsDisposed => _disposed;

    public bool WantsScene => !_disposed && _available();

    public void OnScene(SemanticSnapshot snapshot)
    {
        if (_disposed) return;
        _publish(snapshot);
        _requestPresent();
    }

    /// <summary>A scene-only change: recapture at the next pre-present pass and present it. UI thread.</summary>
    public void Invalidate()
    {
        if (_disposed) return;
        _publisher?.Invalidate();
        _requestPresent();
    }

    private void OnBeforePresent(TProgram presenting)
    {
        if (_disposed || !ReferenceEquals(TDisplay.driver, _driver)) return;
        if (_publisher is { IsDisposed: false } && _program != null && _program.TryGetTarget(out TProgram? current)
            && ReferenceEquals(current, presenting))
            return;
        DetachPublisher();
        _publisher = new SemanticFramePublisher(presenting, this);
        _program = new WeakReference<TProgram>(presenting);
        Attachments++;
        _requestPresent();
    }

    private void DetachPublisher()
    {
        _publisher?.Dispose();
        _publisher = null;
        _program = null;
        _publish(null);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        PixelGraphicsSynchronization.UnregisterSceneObserver(_observer);
        DetachPublisher();
    }
}
