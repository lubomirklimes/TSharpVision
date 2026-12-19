using TSharpVision;
using TSharpVision.Constants;

namespace TSharpVision.DialogDesigner.Tests;

/// <summary>
/// Drives nested modal dialogs from a test. Each step waits until its condition holds
/// (usually "this dialog is now the current view"), then acts: it queues real key and
/// mouse events, or inspects the dialog. The script runs as posted work, which every
/// event loop delivers, the nested ones a modal view runs included; one posted call and
/// at most one input event are handled per loop pass, so queued input is consumed
/// between steps. A step that never becomes ready, an exception, or a modal view left
/// open at the end cancels every open modal view and is reported in <see cref="Failure"/>.
/// </summary>
internal sealed class ModalScript
{
    private readonly TProgram _app;
    private readonly List<(string Name, Func<bool> Ready, Action Act)> _steps = new();
    private int _index;
    private int _waits;
    private int _settle;
    private bool _aborting;

    public ModalScript(TProgram app) => _app = app;

    /// <summary>The first problem (timeout, failed assertion, modal view left open), or null.</summary>
    public Exception Failure { get; private set; }

    /// <summary>True when every step ran.</summary>
    public bool Completed => _index >= _steps.Count && Failure == null;

    private TView Current => _app.DeskTop?.current;

    private bool ModalOpen => Current is TGroup g && g.GetState(Views.sfModal);

    /// <summary>A step that runs when <paramref name="ready"/> holds.</summary>
    public ModalScript When(string name, Func<bool> ready, Action act)
    {
        _steps.Add((name, ready, act));
        return this;
    }

    /// <summary>A step on the current view, once it is a <typeparamref name="T"/> matching <paramref name="filter"/>.</summary>
    public ModalScript On<T>(string name, Func<T, bool> filter, Action<T> act) where T : TView
        => When(name, () => Current is T t && filter(t), () => act((T)Current));

    /// <summary>A step on the current view, once it is a <typeparamref name="T"/>.</summary>
    public ModalScript On<T>(string name, Action<T> act) where T : TView => On(name, _ => true, act);

    /// <summary>Queues the events now and lets them be handled before the next step.</summary>
    public ModalScript Input(string name, params TEvent[] events)
        => When(name, () => true, () => Send(events));

    /// <summary>Queues events from inside a step; the next step waits until they are handled.</summary>
    public void Send(params TEvent[] events)
    {
        foreach (var e in events) TEventQueue.Enqueue(e);
        _settle = events.Length * 3 + 3;
    }

    /// <summary>Starts the script; it runs inside whatever event loop runs next.</summary>
    public void Start() => _app.DeskTop.Post(Run);

    private void Post() => _app.DeskTop.Post(Run);

    private void Run()
    {
        if (_aborting)
        {
            if (Current is TGroup g && g.GetState(Views.sfModal))
            {
                g.EndModal(Views.cmCancel);
                Post();
            }
            return;
        }
        if (_settle > 0)
        {
            _settle--;
            Post();
            return;
        }
        if (_index >= _steps.Count)
        {
            if (!ModalOpen) return;
            if (++_waits > 300) Abort(new InvalidOperationException($"{Current?.GetType().Name} was left open after the last step."));
            else Post();
            return;
        }

        var step = _steps[_index];
        bool ready;
        try
        {
            ready = step.Ready();
        }
        catch (Exception ex)
        {
            Abort(ex);
            return;
        }
        if (!ready)
        {
            if (++_waits > 3000)
                Abort(new TimeoutException($"Step '{step.Name}' never became ready; current view: {Current?.GetType().Name}."));
            else Post();
            return;
        }

        _waits = 0;
        _index++;
        Post();   // before acting: the step may run a modal loop of its own
        try
        {
            step.Act();
        }
        catch (Exception ex)
        {
            Abort(new InvalidOperationException($"Step '{step.Name}' failed: {ex.Message}", ex));
        }
    }

    private void Abort(Exception ex)
    {
        Failure ??= ex;
        _aborting = true;
        Post();
    }

    /// <summary>Throws the failure, if any, and checks that every step ran.</summary>
    public void AssertCompleted()
    {
        if (Failure != null) throw new Xunit.Sdk.XunitException("Modal script failed: " + Failure);
        if (_index < _steps.Count)
            throw new Xunit.Sdk.XunitException($"Modal script stopped before step '{_steps[_index].Name}'.");
    }
}
