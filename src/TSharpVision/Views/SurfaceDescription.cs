using TSharpVision.Semantics;

namespace TSharpVision;

/// <summary>What a view with its own <see cref="TView.Draw"/> is, for a styled theme. See <see cref="SurfaceDescription.SetRole"/>.</summary>
public enum SurfaceRole
{
    /// <summary>
    /// Text on the surface of a window or dialog, also where there is no window: captions, information lines, the prompt of
    /// a command line.
    /// </summary>
    Panel = 0,
    /// <summary>A list, table or tree of items.</summary>
    List = 1,
    /// <summary>The text of a viewer or editor.</summary>
    Document = 2,
    /// <summary>A menu bar.</summary>
    MenuBar = 3,
    /// <summary>A status line.</summary>
    StatusLine = 4,
}

/// <summary>What some cells of a described view are. See <see cref="SurfaceDescription.AddRegion"/>.</summary>
public enum SurfaceRegion
{
    /// <summary>A row of a list or a title of a bar. Only its <see cref="SurfaceItemState"/> changes how it looks.</summary>
    Item = 0,
    /// <summary>Column titles.</summary>
    Heading = 1,
    /// <summary>Characters that only divide, such as a line between columns. They become faint, like the lines of a theme.</summary>
    Separator = 2,
    /// <summary>Selected text.</summary>
    Selection = 3,
    /// <summary>Text quieter than the rest: line numbers, units, hints.</summary>
    SecondaryText = 4,
    /// <summary>The characters of a shortcut key.</summary>
    Hotkey = 5,
    /// <summary>The text of an error or a warning.</summary>
    Alert = 6,
    /// <summary>
    /// Cells whose own colors are their meaning, such as a color sample. They are drawn like the cells of a view without a
    /// description.
    /// </summary>
    OriginalColors = 7,
}

/// <summary>States of a <see cref="SurfaceRegion.Item"/>. They are independent of each other.</summary>
[Flags]
public enum SurfaceItemState
{
    /// <summary>An ordinary item.</summary>
    None = 0,
    /// <summary>The item at the cursor of the view.</summary>
    Current = 1,
    /// <summary>With <see cref="Current"/>: the view is the active one, so the keyboard acts on this item.</summary>
    Active = 2,
    /// <summary>The user marked the item, wherever the cursor is.</summary>
    Marked = 4,
    /// <summary>The item cannot be used now.</summary>
    Disabled = 8,
}

/// <summary>
/// What a view with its own <see cref="TView.Draw"/> shows, so that a styled theme can color it. A view fills it in
/// <see cref="TView.DescribeSurface"/>.
/// </summary>
/// <remarks>
/// <para>The description only chooses colors. Every character stays the one that <see cref="TView.Draw"/> wrote, in its
/// cell. The background color of a described cell is replaced by the theme's, and so is its palette foreground; an explicit
/// RGB foreground stays.</para>
/// <para>Coordinates are cells of the view, from (0, 0). What lies outside the view, or under another view, has no effect.
/// Regions are applied in the order in which they are added: where two overlap, the later one decides, and one that only
/// colors text keeps the background of the one below it.</para>
/// <para>The object is valid only during the call of <see cref="TView.DescribeSurface"/>.</para>
/// </remarks>
public sealed class SurfaceDescription
{
    private SemanticAdapters? _adapters;
    private SemanticNodeWriter? _writer;
    private bool _hasRole;

    internal SurfaceDescription() { }

    private SemanticNodeWriter Writer => _writer
        ?? throw new InvalidOperationException("A surface description is valid only while DescribeSurface runs.");

    /// <summary>Whether the view and all its owners are enabled. The text of a disabled view is dimmed without further regions.</summary>
    public bool IsEnabled => Writer.Enabled;

    /// <summary>
    /// Describes the view as the framework control it derives from, for a subclass that draws itself but still shows the
    /// content of that control in the places where the control has it. Starts the description over; regions may follow.
    /// </summary>
    /// <returns>
    /// False, with nothing described, when the view derives from no such control or from one that a styled theme draws
    /// without its characters, such as a button, a check box, a scroll bar or a frame.
    /// </returns>
    /// <remarks>
    /// Works for menu bars and status lines (items at the places of <see cref="TMenuView.GetItemRect"/> and of the status
    /// items), editors, memos, input lines, lists, outlines, static text, help text, windows, and the table, hex and code
    /// views. In a menu bar or status line the text in the disabled and shortcut colors of the control's palette keeps that
    /// meaning, wherever it is.
    /// </remarks>
    public bool UseBuiltInRole()
    {
        SemanticNodeWriter writer = Writer;
        return _hasRole = _adapters!.DescribeBuiltIn(writer.View, writer);
    }

    /// <summary>Gives the whole view the surface and the text color of <paramref name="role"/>. Starts the description over.</summary>
    /// <remarks>A group is described only where its own cells show; the views in it are described on their own.</remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="role"/> is not defined.</exception>
    public void SetRole(SurfaceRole role)
    {
        SemanticNodeWriter writer = Writer;
        SemanticRole node = role switch
        {
            SurfaceRole.Panel => SemanticRole.CustomPanel,
            SurfaceRole.List => SemanticRole.CustomList,
            SurfaceRole.Document => SemanticRole.CustomDocument,
            SurfaceRole.MenuBar => SemanticRole.MenuBar,
            SurfaceRole.StatusLine => SemanticRole.StatusLine,
            _ => throw new ArgumentOutOfRangeException(nameof(role), role, null),
        };
        writer.Restart();
        writer.Role = node;
        writer.Treatment = CellTreatment.GlyphOnly;
        _hasRole = true;
    }

    /// <summary>
    /// Keeps the hue of colored text, such as syntax classes, on a <see cref="SurfaceRole.Panel"/>,
    /// <see cref="SurfaceRole.List"/> or <see cref="SurfaceRole.Document"/>. Each of the 16 foreground colors is adjusted
    /// until it reads on the surface. Regions with a color of their own are not affected.
    /// </summary>
    /// <param name="plainText">
    /// The attribute of ordinary text, for example <c>GetColor(1)</c>. It gets the text color of the theme, as does text on
    /// another background color.
    /// </param>
    /// <exception cref="InvalidOperationException">The view has none of these roles yet.</exception>
    public void KeepTextColors(ushort plainText)
    {
        SemanticNodeWriter writer = Writer;
        if (!writer.Role.IsCustomSurface())
            throw new InvalidOperationException("KeepTextColors needs the role Panel, List or Document.");
        writer.SetContent(new SemanticContentDraft { Number = (byte)plainText });
    }

    /// <summary>Says what the cells in <paramref name="bounds"/> are.</summary>
    /// <param name="region">What they are.</param>
    /// <param name="bounds">Cells of the view. The part outside the view is ignored.</param>
    /// <param name="state">The states of an <see cref="SurfaceRegion.Item"/>; not used for other regions.</param>
    /// <exception cref="InvalidOperationException">The view has no role yet.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="region"/> is not defined.</exception>
    public void AddRegion(SurfaceRegion region, TRect bounds, SurfaceItemState state = SurfaceItemState.None)
    {
        SemanticNodeWriter writer = Writer;
        if (!_hasRole) throw new InvalidOperationException("Give the view a role before its regions.");
        if (region is < SurfaceRegion.Item or > SurfaceRegion.OriginalColors)
            throw new ArgumentOutOfRangeException(nameof(region), region, null);
        // Clipped here: extreme coordinates must not overflow when the view's position is added.
        TPoint size = writer.View.size;
        int x0 = Math.Max(bounds.a.x, 0), y0 = Math.Max(bounds.a.y, 0);
        int x1 = Math.Min(bounds.b.x, size.x), y1 = Math.Min(bounds.b.y, size.y);
        if (x1 <= x0 || y1 <= y0) return;
        SemanticState states = SemanticState.None;
        if (writer.Enabled && (region != SurfaceRegion.Item || (state & SurfaceItemState.Disabled) == 0)) states |= SemanticState.Enabled;
        if (region == SurfaceRegion.Item)
        {
            if ((state & SurfaceItemState.Current) != 0) states |= SemanticState.Current;
            if ((state & SurfaceItemState.Active) != 0) states |= SemanticState.Focused;
            if ((state & SurfaceItemState.Marked) != 0) states |= SemanticState.Selected;
        }
        writer.AddPart(SemanticRole.CustomRegion, x0, y0, x1 - x0, y1 - y0,
            region == SurfaceRegion.OriginalColors ? CellTreatment.Keep : CellTreatment.GlyphOnly, states, value: (int)region);
    }

    /// <summary>Lets <paramref name="view"/> describe itself. False when it gave itself no role.</summary>
    internal bool Describe(TView view, SemanticAdapters adapters, SemanticNodeWriter writer)
    {
        _adapters = adapters;
        _writer = writer;
        _hasRole = false;
        try
        {
            view.SurfaceDescriber(this);
            return _hasRole;
        }
        finally
        {
            _adapters = null;
            _writer = null;
        }
    }
}
