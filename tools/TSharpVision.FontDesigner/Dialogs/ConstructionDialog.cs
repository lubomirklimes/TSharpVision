using System.Text;
using TSharpVision.FontDesigner.Glyphs;
using TSharpVision.FontDesigner.Views;
using TSharpVision.Tvf;
using Tv = TSharpVision.Constants.Views;

namespace TSharpVision.FontDesigner.Dialogs;

/// <summary>
/// The preview of a glyph operation before it reaches the font: each glyph it changes or adds, as it was, as it would
/// be and the difference, with what was clipped, generated approximately or needs a look. Apply gives the whole result
/// to the session as one step; Cancel leaves the font as it was.
/// </summary>
internal sealed class ConstructionDialog : TDialog
{
    private const int DialogWidth = 78, DialogHeight = 23;

    private readonly OperationResult _result;
    private readonly IReadOnlyList<Entry> _entries;
    private readonly GlyphPane _before, _after, _difference;
    private readonly TParamText _note;

    private sealed record Entry(int Id, TvfGlyph? Before, TvfGlyph After, string Row, string Note);

    public ConstructionDialog(string title, ushort help, OperationResult result, string summary)
        : base(new TRect(0, 0, DialogWidth, DialogHeight), title)
    {
        options |= Tv.ofCentered;
        helpCtx = help;
        _result = result;
        _entries = Entries(result);

        Insert(new TStaticText(new TRect(3, 1, DialogWidth - 3, 3), summary));
        var bar = new TScrollBar(new TRect(30, 4, 31, 15));
        Insert(bar);
        List = new RowList(new TRect(3, 4, 30, 15), bar, i => _entries[i].Row) { Focused = Show };
        Insert(List);
        Insert(new TStaticText(new TRect(32, 3, 46, 4), "Original"));
        Insert(new TStaticText(new TRect(47, 3, 61, 4), "Result"));
        Insert(new TStaticText(new TRect(62, 3, 76, 4), "Difference"));
        _before = new GlyphPane(new TRect(32, 4, 46, 15));
        _after = new GlyphPane(new TRect(47, 4, 61, 15));
        _difference = new GlyphPane(new TRect(62, 4, 76, 15));
        Insert(_before);
        Insert(_after);
        Insert(_difference);
        _note = new TParamText(new TRect(3, 16, DialogWidth - 3, 20), "", 0);
        Insert(_note);
        Insert(new TButton(new TRect(46, 20, 60, 22), "~A~pply", Tv.cmOK, ButtonConstants.bfDefault));
        Insert(new TButton(new TRect(61, 20, 75, 22), "~C~ancel", Tv.cmCancel, ButtonConstants.bfNormal));
        List.Show(_entries.Count);
        List.Select();
        Show(0);
    }

    public RowList List { get; }

    /// <summary>The glyphs the preview lists, in its order. Tests.</summary>
    public IEnumerable<int> Ids => _entries.Select(e => e.Id);

    /// <summary>Shows the preview and returns whether the result was accepted.</summary>
    public static bool Ask(TGroup host, string title, ushort help, OperationResult result, string summary)
    {
        var dialog = new ConstructionDialog(title, help, result, summary);
        try { return host.ExecView(dialog) == Tv.cmOK; }
        finally { dialog.ShutDown(); }
    }

    /// <summary>One line on what an operation would do, with what needs a look.</summary>
    public static string Summary(OperationResult result)
    {
        var text = new StringBuilder($"{result.Changed.Count} glyph(s) changed, {result.Added.Count} added, {result.Mappings.Count} mapping(s).");
        int clipped = result.Changed.Sum(c => c.Clipped);
        if (clipped > 0) text.Append($" {clipped} pixel(s) clipped.");
        var counts = result.Findings.Where(f => f.Code is not ("note" or "geometry")).GroupBy(f => f.Code)
            .Select(g => $"{g.Count()} {g.Key}").ToList();
        if (counts.Count > 0) text.Append(' ').Append(string.Join(", ", counts)).Append('.');
        return text.ToString();
    }

    private static List<Entry> Entries(OperationResult result)
    {
        TvfFont before = result.Before, after = result.Font;
        ILookup<int, int> scalars = after.Unicode.ToLookup(e => e.Value, e => e.Key);
        var entries = new List<Entry>();
        foreach (GlyphChange c in result.Changed)
            entries.Add(new Entry(c.Id, c.Before, c.After, Row(c.Id, "changed", scalars[c.Id]), Note(result, c.Id, scalars[c.Id],
                (c.Clipped > 0 ? $"{c.Clipped} pixel(s) clipped. " : "") + (c.Removed > 0 ? $"{c.Removed} pixel(s) removed. " : ""))));
        foreach (GlyphAddition a in result.Added)
            entries.Add(new Entry(a.Id, null, a.Glyph, Row(a.Id, a.Scalars.Count == 0 ? "alternative" : "added", scalars[a.Id]),
                Note(result, a.Id, scalars[a.Id], a.Scalars.Count == 0 ? "An unmapped alternative glyph. " : "")));
        // A mapping to a glyph that is otherwise unchanged: an alias.
        foreach (MappingChange m in result.Mappings.Where(m => entries.All(e => e.Id != m.After)))
            entries.Add(new Entry(m.After, before.Glyphs.GetValueOrDefault(m.After), after.Glyphs[m.After],
                Row(m.After, "mapped", [m.Scalar]), Note(result, m.After, [m.Scalar], $"{GlyphRef.Describe(m.Scalar)} shows this existing glyph. ")));
        return entries;
    }

    private static string Row(int id, string what, IEnumerable<int> scalars)
    {
        string names = string.Join(" ", scalars.Take(2).Select(s => Rune.IsControl(new Rune(s)) ? $"U+{s:X4}" : new Rune(s).ToString()));
        return $"#{id,-4} {names,-4} {what}";
    }

    private static string Note(OperationResult result, int id, IEnumerable<int> scalars, string start)
    {
        var text = new StringBuilder(start);
        if (result.Constructions.TryGetValue(id, out Construction? construction))
            text.Append($"{construction.Kind} by {construction.Algorithm}"
                + (construction.Sources.Count > 0 ? " from " + string.Join(", ", construction.Sources.Select(s => s.Scalar is { } sc ? $"{s.Font}:U+{sc:X4}" : $"{s.Font}:#{s.GlyphId}")) : "")
                + ". ");
        string[] subjects = [$"#{id}", $"glyph {id}", .. scalars.Select(s => $"U+{s:X4}")];
        foreach (OperationFinding f in result.Findings.Where(f => subjects.Any(s => f.Subject.StartsWith(s, StringComparison.Ordinal))))
            text.Append(f.Message.TrimEnd('.')).Append(". ");
        return text.ToString().Trim();
    }

    private void Show(int item)
    {
        if (item < 0 || item >= _entries.Count) return;
        Entry entry = _entries[item];
        int baseline = _result.Font.Baseline;
        _before.Show(entry.Before, entry.Before?.Height == _result.Font.Height ? baseline : _result.Before.Baseline);
        _after.Show(entry.After, baseline);
        _difference.Show(entry.Before is { } b && Bitmaps.SameSize(b, entry.After) ? Bitmaps.Difference(b, entry.After) : entry.After, baseline);
        _note.SetText(entry.Note.Length > 0 ? entry.Note : "No remarks.");
    }
}
