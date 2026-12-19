using TSharpVision;
using TSharpVision.Constants;

namespace TSharpVision.DialogDesigner.Workspace;

/// <summary>A read-only window showing lines of text with scroll bars (help, source, diagnostics).</summary>
internal sealed class TextViewWindow : TWindow
{
    private readonly TextScroller _scroller;

    public TextViewWindow(TRect bounds, string title, IReadOnlyList<string> lines)
        : base(bounds, title, Views.wnNoNumber)
    {
        flags = (byte)(Views.wfMove | Views.wfGrow | Views.wfClose | Views.wfZoom);
        options |= Views.ofTileable;
        var r = GetExtent();
        r.Grow(-1, -1);
        _scroller = new TextScroller(r, StandardScrollBar(Views.sbHorizontal | Views.sbHandleKeyboard),
                                     StandardScrollBar(Views.sbVertical | Views.sbHandleKeyboard), lines);
        Insert(_scroller);
    }

    /// <summary>The lines shown.</summary>
    public IReadOnlyList<string> Lines => _scroller.Lines;

    /// <summary>Replaces the text.</summary>
    public void SetLines(IReadOnlyList<string> lines) => _scroller.SetLines(lines);

    /// <summary>Splits text into lines (CR LF, LF or CR) and expands tabs.</summary>
    public static List<string> SplitLines(string text)
        => text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n')
               .Select(l => l.Replace("\t", "    ")).ToList();

    private sealed class TextScroller : TScroller
    {
        public List<string> Lines { get; private set; }

        public TextScroller(TRect bounds, TScrollBar h, TScrollBar v, IReadOnlyList<string> lines) : base(bounds, h, v)
        {
            growMode = Views.gfGrowHiX | Views.gfGrowHiY;
            options |= Views.ofSelectable;
            SetLines(lines);
        }

        public void SetLines(IReadOnlyList<string> lines)
        {
            Lines = lines.ToList();
            SetLimit(Math.Max(1, Lines.Count == 0 ? 1 : Lines.Max(l => l.Length)), Math.Max(1, Lines.Count));
            DrawView();
        }

        public override void Draw()
        {
            ushort color = GetColor(1);
            for (int y = 0; y < size.y; y++)
            {
                var b = new TDrawBuffer();
                b.moveChar(0, ' ', color, size.x);
                int index = delta.y + y;
                if (index < Lines.Count)
                {
                    string line = Lines[index];
                    if (line.Length > delta.x)
                        b.moveStr(0, line.Substring(delta.x, Math.Min(size.x, line.Length - delta.x)), color);
                }
                WriteLine(0, y, size.x, 1, b);
            }
        }
    }
}
