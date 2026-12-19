using System.Runtime.CompilerServices;

namespace TSharpVision.Semantics;

/// <summary>
/// Stable identities for views, kept beside the views instead of in them: a <see cref="ConditionalWeakTable{TKey, TValue}"/>
/// never keeps a view alive, adds no field to <see cref="TView"/> and nothing to its stream format. An id lives exactly as
/// long as its view object (redraws, moves, resizes and re-insertion keep it) and is never handed out again, so a removed
/// view cannot be resurrected under a new view. Each table numbers from 1, so captures are deterministic per table.
/// UI thread only.
/// </summary>
internal sealed class SemanticIdTable
{
    private sealed class Box(long value) { public readonly long Value = value; }

    private readonly ConditionalWeakTable<TView, Box> _ids = new();
    private long _next;

    /// <summary>The id of <paramref name="view"/>, assigning the next one on first sight.</summary>
    public SemanticId Of(TView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        if (!_ids.TryGetValue(view, out Box? box))
        {
            box = new Box(++_next);
            _ids.Add(view, box);
        }
        return new SemanticId(box.Value);
    }

    /// <summary>The id of a view this table has seen, without assigning one.</summary>
    public bool TryGet(TView view, out SemanticId id)
    {
        if (_ids.TryGetValue(view, out Box? box)) { id = new SemanticId(box.Value); return true; }
        id = SemanticId.None;
        return false;
    }

    /// <summary>Ids handed out so far (the highest id).</summary>
    public long Issued => _next;
}
