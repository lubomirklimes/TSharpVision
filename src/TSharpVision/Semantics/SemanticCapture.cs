using System.Runtime.CompilerServices;
using TSharpVision.Drivers;

namespace TSharpVision.Semantics;

/// <summary>
/// Headless entry point: capture the current view tree of a root group (normally the running <see cref="TProgram"/>,
/// with any modal dialog, menu or popup that is open, since those are ordinary views in the tree). UI thread; works with
/// any driver, <see cref="NullDriver"/> included, because it never draws.
/// </summary>
/// <remarks>
/// Each root gets its own builder (and so its own id numbering) in a weak table keyed by the root: a finished program
/// takes its builder and ids with it, and two programs in one process never share ids.
/// </remarks>
internal static class SemanticCapture
{
    private static readonly ConditionalWeakTable<TGroup, SemanticSnapshotBuilder> s_builders = new();

    /// <summary>The builder that keeps ids for <paramref name="root"/>.</summary>
    public static SemanticSnapshotBuilder BuilderFor(TGroup root) => s_builders.GetValue(root, static _ => new SemanticSnapshotBuilder());

    /// <summary>Captures <paramref name="root"/> now.</summary>
    public static SemanticSnapshot Capture(TGroup root) => BuilderFor(root).Capture(root);
}

/// <summary>
/// Consumer contract: what a styled renderer (driver side) implements to receive the scene of the
/// frame it is about to present. Both members are called on the UI thread, from the pre-present point, right before
/// the driver's <see cref="IDriver.PumpMessages"/>.
/// </summary>
internal interface ISemanticSceneConsumer
{
    /// <summary>
    /// Cheap check, every pre-present pass: false while the consumer has no use for a scene (classic mode, no
    /// window). While false, nothing is captured and the frame is not marked as described.
    /// </summary>
    bool WantsScene { get; }

    /// <summary>
    /// The snapshot of the frame about to be presented: called once per new <see cref="SemanticSnapshot.FrameGeneration"/>
    /// (or after <see cref="SemanticFramePublisher.Invalidate"/>), never for a repeated pass over an unchanged frame.
    /// The snapshot is immutable; keep it for as long as needed, on any thread.
    /// </summary>
    void OnScene(SemanticSnapshot snapshot);
}

/// <summary>
/// Opt-in per-frame publication. While alive, it observes its program at the pre-present point (after every
/// <see cref="PixelGraphicsSynchronization"/> synchronizer, on the UI thread, in every loop that presents: the
/// application loop, modal <c>ExecView</c> loops, menus and mouse tracking) and captures a snapshot only when the
/// frame differs from the one it last described: when <see cref="ScreenGeneration"/> moved (cells, a clear, the caret)
/// or <see cref="Invalidate"/> was called. A repeated pass over an unchanged frame does nothing and allocates nothing.
/// The snapshot is published for any thread with a volatile write and handed to the optional consumer. Nothing is
/// registered unless a publisher is created, so classic mode is unchanged; dispose it to unregister.
/// </summary>
/// <remarks>
/// <para><b>Coherence.</b> A snapshot carries the generation it describes. Nothing in core writes between this
/// observer and the present that follows it, so the snapshot handed out describes exactly the frame the driver
/// presents next. A consumer that pins frames later (<c>SubmitFrame</c>) checks
/// <see cref="IsCurrent"/> or compares generations, and treats a mismatch as "no scene for this frame".</para>
/// <para><b>Scene-only changes.</b> Anything a future styled renderer shows that core never writes as cells (hover,
/// theme) must call <see cref="Invalidate"/>; the next pre-present pass then recaptures. Invalidate never presents or
/// redraws by itself, so it cannot cause a busy loop.</para>
/// </remarks>
internal sealed class SemanticFramePublisher : IDisposable
{
    private readonly WeakReference<TProgram> _program;
    private readonly SemanticSnapshotBuilder _builder;
    private readonly Action<TProgram> _observer;
    private readonly ISemanticSceneConsumer? _consumer;
    private SemanticSnapshot? _latest;
    private long _published;
    private long _skipped;
    private long _describedGeneration = -1;
    private bool _invalidated = true;
    private bool _disposed;

    public SemanticFramePublisher(TProgram program, ISemanticSceneConsumer? consumer = null)
    {
        ArgumentNullException.ThrowIfNull(program);
        _program = new WeakReference<TProgram>(program);
        _builder = SemanticCapture.BuilderFor(program);
        _consumer = consumer;
        _observer = OnBeforePresent;
        PixelGraphicsSynchronization.RegisterSceneObserver(_observer);
    }

    /// <summary>The last published snapshot, or null. Readable from any thread.</summary>
    public SemanticSnapshot? Latest => Volatile.Read(ref _latest);

    /// <summary>Number of snapshots published (one per described frame).</summary>
    public long Published => Interlocked.Read(ref _published);

    /// <summary>Pre-present passes of this program that found the frame already described (no capture).</summary>
    public long Skipped => Interlocked.Read(ref _skipped);

    public bool IsDisposed => _disposed;

    /// <summary>True when <paramref name="snapshot"/> describes the frame core has sent to the driver right now.</summary>
    public static bool IsCurrent(SemanticSnapshot snapshot) => snapshot.FrameGeneration == ScreenGeneration.Current;

    /// <summary>
    /// The scene changed in a way core does not write as cells: recapture at the next pre-present pass. UI thread.
    /// Does not request a redraw or a present.
    /// </summary>
    public void Invalidate() => _invalidated = true;

    private void OnBeforePresent(TProgram presenting)
    {
        // Only the program this publisher belongs to; others coexisting in the process are not touched.
        if (_disposed || !_program.TryGetTarget(out TProgram? program) || !ReferenceEquals(program, presenting)) return;
        if (_consumer != null && !_consumer.WantsScene)
        {
            _invalidated = true; // the consumer may have dropped its scene: describe the frame again once wanted
            return;
        }
        long generation = ScreenGeneration.Current;
        if (!_invalidated && generation == _describedGeneration)
        {
            _skipped++;
            return;
        }
        SemanticSnapshot snapshot = _builder.Capture(program, generation);
        _describedGeneration = generation;
        _invalidated = false;
        Volatile.Write(ref _latest, snapshot);
        Interlocked.Increment(ref _published);
        _consumer?.OnScene(snapshot);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        PixelGraphicsSynchronization.UnregisterSceneObserver(_observer);
        Volatile.Write(ref _latest, null);
    }
}
