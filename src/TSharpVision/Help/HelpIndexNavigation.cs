using TSharpVision.Constants;

namespace TSharpVision;

// Keyboard navigation of the index topic (THelpViewer.IndexContext), which is a long list of links: typing selects the
// first link that starts with what was typed, and the arrows and page keys keep the selected link in sight. Text
// without links still scrolls a line or a page at a time.
internal sealed class HelpIndexNavigation
{
    private readonly THelpViewer _viewer;
    private string _typed = string.Empty;

    internal HelpIndexNavigation(THelpViewer viewer) => _viewer = viewer;

    internal void Reset() => _typed = string.Empty;

    // Returns whether the key was the index's.
    internal bool Handle(in TEvent ev)
    {
        switch (ev.keyDown.keyCode)
        {
            case Keys.kbDown: Line(forward: true); break;
            case Keys.kbUp: Line(forward: false); break;
            case Keys.kbPgDn: Page(forward: true); break;
            case Keys.kbPgUp: Page(forward: false); break;
            default:
                string text = KeyText.PrintableText(ev.keyDown);
                if (text.Length == 0) return false;
                Type(text);
                return true;
        }
        Reset();
        return true;
    }

    private int Top => _viewer.delta.y + 1;

    private int Bottom => _viewer.delta.y + _viewer.size.y;

    private int LineOf(int number)
    {
        TPoint at = default;
        _viewer.topic.GetCrossRef(number - 1, ref at, out _, out _);
        return at.y;
    }

    // The first or last link in sight, or 0.
    private int InSight(bool first)
    {
        int found = 0;
        for (int number = 1; number <= _viewer.topic.GetNumCrossRefs(); number++)
        {
            int y = LineOf(number);
            if (y < Top) continue;
            if (y > Bottom) break;
            found = number;
            if (first) break;
        }
        return found;
    }

    private void Line(bool forward)
    {
        int count = _viewer.topic.GetNumCrossRefs(), selected = _viewer.selected;
        if (count > 0 && selected >= 1 && selected <= count)
        {
            int y = LineOf(selected);
            if (y < Top || y > Bottom)
            {
                if (InSight(forward) is var seen and > 0)
                {
                    Select(seen);
                    return;
                }
            }
            else
            {
                int next = selected + (forward ? 1 : -1);
                if (next >= 1 && next <= count)
                {
                    // A link a little beyond the edge is brought in; one farther away is reached by scrolling.
                    int at = LineOf(next), reach = _viewer.size.y / 2;
                    if (forward ? at <= Bottom + reach : at >= Top - reach)
                    {
                        Select(next);
                        return;
                    }
                }
            }
        }
        _viewer.ScrollTo(_viewer.delta.x, _viewer.delta.y + (forward ? 1 : -1));
    }

    private void Page(bool forward)
    {
        int before = _viewer.delta.y, step = Math.Max(1, _viewer.size.y - 1);
        _viewer.ScrollTo(_viewer.delta.x, before + (forward ? step : -step));
        // At either end of the topic the key goes on to the last or first link.
        bool moved = _viewer.delta.y != before;
        if (InSight(first: moved == forward) is var seen and > 0) _viewer.selected = seen;
        _viewer.DrawView();
    }

    private void Type(string text)
    {
        string topicText = THelpCollection.PlainText(_viewer.topic);
        string wanted = _typed + text;
        int found = Find(topicText, wanted);
        if (found == 0 && _typed.Length > 0)
        {
            // No link goes on like that: the character may start another word.
            wanted = text;
            found = Find(topicText, wanted);
        }
        if (found == 0) return;
        _typed = wanted;
        Select(found);
    }

    private int Find(string topicText, string prefix)
    {
        THelpTopic topic = _viewer.topic;
        for (int i = 0; i < topic.GetNumCrossRefs(); i++)
        {
            if (topic.crossRefs?[i] is not { } link || link.offset < 0 || prefix.Length > link.length
                || link.offset + prefix.Length > topicText.Length)
                continue;
            if (topicText.AsSpan(link.offset, prefix.Length).Equals(prefix, StringComparison.OrdinalIgnoreCase))
                return i + 1;
        }
        return 0;
    }

    private void Select(int number)
    {
        _viewer.selected = number;
        TPoint at = default;
        _viewer.MakeSelectVisible(number - 1, ref at, out _, out _);
        _viewer.DrawView();
    }
}
