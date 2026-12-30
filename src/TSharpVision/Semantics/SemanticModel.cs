// Semantic core: an immutable description of the visible view tree, derived from the views, not from cells.
// Every type here is internal. Nothing in a snapshot references a TView or other mutable framework object.
namespace TSharpVision.Semantics;

/// <summary>Identity of one view for the lifetime of that view object, unique within its <see cref="SemanticIdTable"/>.</summary>
internal readonly record struct SemanticId(long Value)
{
    public static readonly SemanticId None = new(0);
    public bool IsNone => Value == 0;
    public override string ToString() => Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>What a node or part is, independent of how it is drawn.</summary>
internal enum SemanticRole : byte
{
    Unknown,
    Application,
    Desktop,
    Background,
    Group,
    Window,
    Dialog,
    Frame,
    TitleBar,
    CloseButton,
    ZoomButton,
    GrowHandle,
    Button,
    ButtonFace,
    ButtonShadow,
    StaticText,
    Label,
    InputLine,
    InputField,
    ScrollBack,
    ScrollForward,
    CheckBoxGroup,
    CheckBox,
    RadioGroup,
    RadioButton,
    MultiCheckGroup,
    MultiCheckBox,
    ScrollBar,
    ScrollArrowBack,
    ScrollPageBack,
    ScrollThumb,
    ScrollTrack,
    ScrollPageForward,
    ScrollArrowForward,
    ListBox,
    ListRow,
    ListSeparator,
    MenuBar,
    Menu,
    MenuItem,
    MenuSeparator,
    StatusLine,
    StatusItem,
    /// <summary>
    /// A titled group (<c>TGroupBox</c>). With its border shown the node is <c>Replace</c> (its own cells are
    /// exactly the border ring, its children are clipped inside it) and its title block is a <see cref="Label"/> part (the
    /// plain title text, no mnemonic, exactly the cells its <c>Draw</c> writes the title into); without a border the node
    /// has no cells of its own. Its private fill child is a <see cref="Group"/> node, <c>Replace</c> (blank cells).
    /// </summary>
    GroupBox,
    /// <summary>
    /// A part of a window: the frame cells reserved by one of its scroll bars docked in the frame's right column
    /// or bottom row, whether the bar is shown or hidden (<c>TEditWindow</c> hides its bars while inactive). Geometry only:
    /// a hidden bar is still not a node (no shape, no hit cells); the window's own treatment, so ownership is unchanged.
    /// </summary>
    ScrollBarSlot,
    /// <summary>
    /// A drop-down button beside an input line (<c>THistory</c>, the arrow that opens its history list). The
    /// node and its one face part (same role) are <c>Replace</c>: the styled scene draws a themed button face and arrow.
    /// The part is <see cref="SemanticState.Enabled"/> exactly when its <c>Draw</c> draws it enabled (view and linked input
    /// both enabled) and <see cref="SemanticState.Highlighted"/> while the linked input has focus. Input stays classic.
    /// </summary>
    DropDownButton,
    /// <summary>
    /// A frame's minimize gadget (<c>TFrame</c>'s minimize zone, command <c>cmMinimize</c>): a part only while
    /// the frame is active and the window <c>CanMinimize</c> now, so it is drawn exactly when a click on it acts.
    /// </summary>
    MinimizeButton,
    /// <summary>
    /// A combo box (<c>TComboBox</c>), the group of its field (<see cref="ComboBoxField"/> or, editable, an
    /// <see cref="InputLine"/>) and its arrow (<see cref="DropDownButton"/>). Keep (no cells of its own); content: the
    /// shown text, item count and selected index; <see cref="SemanticState.Editable"/>,
    /// <see cref="SemanticState.Expanded"/> while its dropdown is open.
    /// </summary>
    ComboBox,
    /// <summary>
    /// The read-only field of a selection-only combo box (<c>TComboBoxField</c>): GlyphOnly, its value, a
    /// selection over the shown text while focused (the classic focused colour), an <see cref="InputField"/> part and a
    /// <see cref="ScrollForward"/> part where its <c>Draw</c> shows the overflow mark.
    /// </summary>
    ComboBoxField,
    /// <summary>
    /// A progress gauge (<c>TProgressBar</c>), <c>Replace</c>. Content: the completed percentage (0..100, as the
    /// control computes it). Parts: a <see cref="ProgressBar"/> part with index 0 for the track (the bar's cells) and one
    /// with index 1 for the filled cells (determinate: the whole cells its <c>Draw</c> fills; indeterminate: the activity
    /// block, <see cref="SemanticState.Indeterminate"/>), and a <c>GlyphOnly</c> <see cref="StaticText"/> part for the
    /// percentage column when it is shown.
    /// </summary>
    ProgressBar,
    /// <summary>
    /// A read-only information panel (<c>TFileInfoPane</c>), <c>GlyphOnly</c> (grid-exact text the renderer only
    /// recolours). Content: the focused file name and the path row.
    /// </summary>
    InfoPane,
    /// <summary>
    /// An editor's position indicator (<c>TIndicator</c>), <c>Replace</c> (its frame-line fill is not drawn),
    /// with a <c>GlyphOnly</c> <see cref="StaticText"/> part (index 0) on exactly the cells of the <c>line:column</c> run its
    /// <c>Draw</c> writes, and one (index 1) on the modified mark's cell while it is shown.
    /// </summary>
    Indicator,
    /// <summary>
    /// The tree-connector cells at the start of an outline row (<c>TOutlineViewer.GetGraph</c>, after horizontal
    /// scrolling), a <c>GlyphOnly</c> part of a <see cref="ListBox"/> node that follows its row's <see cref="ListRow"/> part
    /// with the same state and index. Glyphs, indentation and expansion markers stay cells; a renderer only recolours them.
    /// </summary>
    TreeGraph,
    /// <summary>
    /// A help topic viewer (<c>THelpViewer</c>), <c>GlyphOnly</c>: the topic text stays grid-exact cells on a
    /// document surface. One <see cref="HelpLink"/> part per visible cross-reference. A viewer with page
    /// colors of its own (<c>THelpColors</c>) is <c>Keep</c>, node and parts: explicit RGB cells.
    /// </summary>
    HelpText,
    /// <summary>
    /// A cross-reference of a <see cref="HelpText"/> node, <c>GlyphOnly</c>, on exactly the cells its <c>Draw</c>
    /// gives the keyword colour; index = the one-based link number, <see cref="SemanticState.Current"/> for the selected
    /// link (the one Enter follows), <see cref="SemanticState.Focused"/> also while the viewer has the focus.
    /// </summary>
    HelpLink,
    /// <summary>
    /// A stock multi-line text field (<c>TMemo</c>), <c>GlyphOnly</c>: its text stays grid-exact cells of two
    /// colours, text and selection (the content's <c>Number</c>: both classic attributes, selected high). One
    /// <see cref="TextSelection"/> part per selected run of cells on a row.
    /// </summary>
    Memo,
    /// <summary>
    /// Selected cells of a <see cref="Memo"/> node, <c>GlyphOnly</c>: exactly the cells its <c>Draw</c> gives
    /// the selected attribute.
    /// </summary>
    TextSelection,
    /// <summary>
    /// A data table (<c>TTableView</c>), <c>GlyphOnly</c>: cell text stays grid-exact on a list surface. Parts in paint
    /// order: a <see cref="TableHeader"/>, one <see cref="ListRow"/> per row that has data or a row state, a
    /// <see cref="TableRowHeader"/>, <see cref="TableCell"/> parts for the cells that differ from their row, and the
    /// <see cref="TableLine"/> parts. Content: item count, current and top row, <c>Number</c> = current column.
    /// </summary>
    Table,
    /// <summary>The column titles of a <see cref="Table"/>.</summary>
    TableHeader,
    /// <summary>The label column of a <see cref="Table"/>.</summary>
    TableRowHeader,
    /// <summary>
    /// Cells of a <see cref="Table"/> that are not drawn like their row: the current cell
    /// (<see cref="SemanticState.Current"/>, with <see cref="SemanticState.Focused"/> as its <c>Draw</c> decides), or a
    /// text whose <see cref="ContentTone"/> (the part's value) differs. Index = column, -1 for a whole row or label.
    /// </summary>
    TableCell,
    /// <summary>
    /// A separator of a <see cref="Table"/>, <c>Replace</c>: the line under the titles, or a column separator
    /// (<see cref="SemanticState.Vertical"/>) over the consecutive rows that draw it.
    /// </summary>
    TableLine,
    /// <summary>A hexadecimal dump (<c>THexView</c>), <c>GlyphOnly</c>, with one <see cref="HexColumn"/> part per area.</summary>
    HexDump,
    /// <summary>An area of a <see cref="HexDump"/> over the rows that show data: index 0 offsets, 1 bytes, 2 characters.</summary>
    HexColumn,
    /// <summary>
    /// A terminal emulator's screen (<c>TTerminal</c>), <c>Keep</c>: characters, colours, selection and cursor belong to
    /// the program that runs in it, so a styled renderer draws the window around it and never its content.
    /// </summary>
    Terminal,
    /// <summary>
    /// The text of an editor window (<c>TEditor</c>, <c>TFileEditor</c>, <c>TCodeEditor</c>), <c>GlyphOnly</c>: grid-exact
    /// text whose cells may carry a syntax colour index in their foreground. Content <c>Number</c>: both classic attributes, as for <see cref="Memo"/>. One
    /// <see cref="TextSelection"/> part per selected run of cells on a row.
    /// </summary>
    CodeText,
    /// <summary>
    /// An application's view that describes itself (<see cref="TView.DescribeSurface"/>) as text on a window surface.
    /// <c>GlyphOnly</c>, like <see cref="CustomList"/> and <see cref="CustomDocument"/>; content <c>Number</c>: the attribute
    /// of plain text when colored text keeps its hue, no content otherwise.
    /// </summary>
    CustomPanel,
    /// <summary>As <see cref="CustomPanel"/>, a list of items.</summary>
    CustomList,
    /// <summary>As <see cref="CustomPanel"/>, the text of a viewer or editor.</summary>
    CustomDocument,
    /// <summary>
    /// Cells that an application described (<see cref="SurfaceDescription.AddRegion"/>), a part of any node; value = the
    /// <see cref="SurfaceRegion"/>. <c>GlyphOnly</c>, or <c>Keep</c> for <see cref="SurfaceRegion.OriginalColors"/>. Of an
    /// item, <see cref="SemanticState.Current"/>, <see cref="SemanticState.Focused"/> (active) and
    /// <see cref="SemanticState.Selected"/> (marked).
    /// </summary>
    CustomRegion,
}

internal static class SemanticRoles
{
    /// <summary>The roles that only <see cref="SurfaceDescription.SetRole"/> gives.</summary>
    public static bool IsCustomSurface(this SemanticRole role) =>
        role is SemanticRole.CustomPanel or SemanticRole.CustomList or SemanticRole.CustomDocument;
}

/// <summary>How the text of a <see cref="SemanticRole.TableCell"/> part stands out from ordinary text.</summary>
internal enum ContentTone
{
    Normal,
    /// <summary>Quieter than data: a missing or special value, a muted row, a row that is still loading.</summary>
    Muted,
    /// <summary>An error or warning (the text says so too).</summary>
    Alert,
}

/// <summary>State flags of a node or part, derived from the view's own state at capture time.</summary>
[Flags]
internal enum SemanticState : uint
{
    None = 0,
    /// <summary>The view and every owner are enabled (no <c>sfDisabled</c>); for an item, the item is enabled too.</summary>
    Enabled = 1 << 0,
    Focused = 1 << 1,
    Selected = 1 << 2,
    Active = 1 << 3,
    Modal = 1 << 4,
    Dragging = 1 << 5,
    /// <summary>The view casts a cell shadow (<c>sfShadow</c>); the dimmed cells are the node's shadow region.</summary>
    Shadowed = 1 << 6,
    /// <summary>Shown, but no cell of it reaches the root (clipped, occluded or off-screen).</summary>
    Obscured = 1 << 7,
    Default = 1 << 8,
    Pressed = 1 << 9,
    Checked = 1 << 10,
    /// <summary>The current item of a cluster, list or menu (keyboard position), whether or not the view has focus.</summary>
    Current = 1 << 11,
    Highlighted = 1 << 12,
    /// <summary>The value is a secret (password input): the snapshot carries no text, value or length for it.</summary>
    Masked = 1 << 13,
    HasSubmenu = 1 << 14,
    /// <summary>A zoom button whose window is zoomed (it restores).</summary>
    Expanded = 1 << 15,
    Vertical = 1 << 16,
    /// <summary>
    /// A built-in adapter matched the base type, or a base type describes itself, but the view overrides the drawing:
    /// described as Unknown + Keep.
    /// </summary>
    Fallback = 1 << 17,
    /// <summary>A frame's title bar that drags its window (active, enabled frame of a <c>wfMove</c> window).</summary>
    Movable = 1 << 18,
    /// <summary>A window with a scroll-bar slot (shown or hidden bar) in its frame's right column.</summary>
    DockedRight = 1 << 19,
    /// <summary>A window with a scroll-bar slot (shown or hidden bar) in its frame's bottom row.</summary>
    DockedBottom = 1 << 20,
    /// <summary>A window that may be minimized now (<c>TWindow.CanMinimize</c>); a minimized window is not in the snapshot.</summary>
    Minimizable = 1 << 21,
    /// <summary>
    /// On the title bar of an <i>inactive</i> frame, the window has a close gadget (<c>wfClose</c>) that acts once
    /// the window is active. Render-only: an inactive frame has no gadget parts, so nothing is hovered or clicked.
    /// </summary>
    InertClose = 1 << 22,
    /// <summary>As <see cref="InertClose"/>, for an eligible minimize slot (<c>TFrame.MinimizeZoneX</c>).</summary>
    InertMinimize = 1 << 23,
    /// <summary>As <see cref="InertClose"/>, for a zoom gadget (<c>wfZoom</c>).</summary>
    InertZoom = 1 << 24,
    /// <summary>A combo box whose text the user may type (an editable <c>TComboBox</c>).</summary>
    Editable = 1 << 25,
    /// <summary>
    /// A window that is a transient popup of a control (a combo box's dropdown): no title, no gadgets, modal
    /// while open. A styled renderer may draw it like a menu box instead of a window. Also a history list
    /// (<c>THistoryWindow</c>), which keeps its frame's close gadget (a renderer must still draw any gadget part).
    /// </summary>
    Popup = 1 << 26,
    /// <summary>A progress gauge whose total is unknown (an activity block replaces the fill and percentage).</summary>
    Indeterminate = 1 << 27,
    /// <summary>
    /// An Unknown view (a custom <c>Draw</c>, no adapter) inside a window whose own interior is drawn on light
    /// grey (its frame fills the interior with a <c>0x7_</c> attribute: the classic gray window and every dialog). Its
    /// cells that are exactly the classic "text on the window surface" pair — palette background index 7, palette
    /// foreground index 0 or an explicit RGB foreground, no explicit background — are window surface: a styled renderer
    /// may draw them on its panel with its own text colour (an explicit foreground stays). Every other cell of the view
    /// keeps its own colours. Decided per frame against the cells; the snapshot never changes cell data.
    /// </summary>
    PanelSurface = 1 << 28,
}

/// <summary>
/// The treatment a later styled renderer is proposed to give the cells of a node or part. A proposal only: the snapshot
/// never changes cell data, and classic drivers ignore it.
/// </summary>
internal enum CellTreatment : byte
{
    /// <summary>Classic cell background and glyph (unknown views, editable text the renderer must not reinterpret).</summary>
    Keep,
    /// <summary>Styled background under the classic cell glyph (grid-exact text such as list rows and input fields).</summary>
    GlyphOnly,
    /// <summary>The styled renderer owns the cells completely (frame lines, button shadow, check marks, scroll glyphs).</summary>
    Replace,
}

/// <summary>A rectangle in absolute screen cells (relative to the captured root's origin).</summary>
/// <summary>
/// One cell under a classic shadow and the attribute its lower window's own buffer holds there (see
/// <see cref="SemanticSnapshot.ShadowUnder"/>). Also a ring cell of a window and the lower window's attribute
/// there (<see cref="SemanticSnapshot.CoverUnder"/>). Also that cell's explicit RGB channels, packed as in
/// <see cref="TScreenChar"/> (0 = palette), so a repaint of the lower cell never loses its fixed colours and an RGB-only
/// change makes a different capture. Colour data copied from the cell, not owned by the snapshot.
/// </summary>
internal readonly record struct SemanticShadowCell(int X, int Y, byte Attr, uint ForegroundRgb = 0, uint BackgroundRgb = 0);

internal readonly record struct CellRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;
    public bool IsEmpty => Width <= 0 || Height <= 0;
    public long Area => IsEmpty ? 0 : (long)Width * Height;
    public bool Contains(int x, int y) => x >= X && x < Right && y >= Y && y < Bottom;

    public CellRect Intersect(CellRect other)
    {
        int x0 = Math.Max(X, other.X), y0 = Math.Max(Y, other.Y);
        int x1 = Math.Min(Right, other.Right), y1 = Math.Min(Bottom, other.Bottom);
        return x1 > x0 && y1 > y0 ? new CellRect(x0, y0, x1 - x0, y1 - y0) : default;
    }

    public override string ToString() =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{X},{Y} {Width}x{Height}");
}

/// <summary>
/// Model content of a node: text taken from the view's own model (never from cells), with <c>~</c> hotkey markup
/// removed and its position kept, and the values a renderer or automation client needs. Immutable.
/// </summary>
/// <remarks>
/// Adapters fill a <see cref="SemanticContentDraft"/> on the stack; the builder turns it into a
/// <see cref="SemanticContent"/> only when it differs from the content the same node had in the previous capture, and
/// otherwise reuses that (immutable) object. An unchanged node therefore allocates no content.
/// </remarks>
internal sealed class SemanticContent
{
    internal SemanticContent(in SemanticContentDraft d)
    {
        Text = d.Text;
        HotkeyOffset = d.HotkeyOffset;
        HotkeyLength = d.HotkeyLength;
        Value = d.Value;
        Command = d.Command;
        CaretColumn = d.CaretColumn;
        SelectionStart = d.SelectionStart;
        SelectionEnd = d.SelectionEnd;
        RangeValue = d.RangeValue;
        RangeMin = d.RangeMin;
        RangeMax = d.RangeMax;
        PageStep = d.PageStep;
        ItemCount = d.ItemCount;
        CurrentItem = d.CurrentItem;
        TopItem = d.TopItem;
        Number = d.Number;
        Link = d.Link;
        Secret = d.Secret;
    }

    /// <summary>Display text without hotkey markers, or null (always null for a masked value).</summary>
    public string? Text { get; }
    /// <summary>UTF-16 offset in <see cref="Text"/> of the hotkey run, or -1.</summary>
    public int HotkeyOffset { get; }
    /// <summary>UTF-16 length of the hotkey run (0 when none).</summary>
    public int HotkeyLength { get; }
    /// <summary>Editable value (input line), or null. Always null when <see cref="SemanticState.Masked"/> is set.</summary>
    public string? Value { get; }
    public ushort Command { get; }
    /// <summary>Caret column in node-local cells, or -1 when the node shows no caret.</summary>
    public int CaretColumn { get; }
    /// <summary>Highlighted columns [start, end) in node-local cells; empty when start == end.</summary>
    public int SelectionStart { get; }
    public int SelectionEnd { get; }
    /// <summary>
    /// The node belongs to a text that is or was masked. What the renderer needs of it is here, such as the caret, but may
    /// tell about the text and is not to be written anywhere.
    /// </summary>
    public bool Secret { get; }
    public int RangeValue { get; }
    public int RangeMin { get; }
    public int RangeMax { get; }
    public int PageStep { get; }
    /// <summary>Item count (lists, clusters), the focused or selected item, and the first visible item.</summary>
    public int ItemCount { get; }
    public int CurrentItem { get; }
    public int TopItem { get; }
    /// <summary>Window number (0 when none) or maximum input length.</summary>
    public int Number { get; }
    /// <summary>A related node: the control a label links to.</summary>
    public SemanticId Link { get; }

    /// <summary>True when this content holds exactly the values of <paramref name="d"/> (strings by ordinal value).</summary>
    internal bool Matches(in SemanticContentDraft d) =>
        string.Equals(Text, d.Text, StringComparison.Ordinal) && HotkeyOffset == d.HotkeyOffset && HotkeyLength == d.HotkeyLength
        && string.Equals(Value, d.Value, StringComparison.Ordinal) && Command == d.Command && CaretColumn == d.CaretColumn
        && SelectionStart == d.SelectionStart && SelectionEnd == d.SelectionEnd && RangeValue == d.RangeValue
        && RangeMin == d.RangeMin && RangeMax == d.RangeMax && PageStep == d.PageStep && ItemCount == d.ItemCount
        && CurrentItem == d.CurrentItem && TopItem == d.TopItem && Number == d.Number && Link == d.Link
        && Secret == d.Secret;
}

/// <summary>The values an adapter reports for <see cref="SemanticContent"/>, filled on the stack (no allocation).</summary>
internal struct SemanticContentDraft
{
    public SemanticContentDraft() { }

    public string? Text;
    public int HotkeyOffset = -1;
    public int HotkeyLength;
    public string? Value;
    public ushort Command;
    public int CaretColumn = -1;
    public int SelectionStart;
    public int SelectionEnd;
    public int RangeValue;
    public int RangeMin;
    public int RangeMax;
    public int PageStep;
    public int ItemCount;
    public int CurrentItem = -1;
    public int TopItem;
    public int Number;
    public SemanticId Link;
    public bool Secret;
}

/// <summary>A visual or interactive subpart of a node, in absolute cells, from the control's own hit geometry.</summary>
internal readonly struct SemanticPart
{
    public SemanticRole Role { get; init; }
    public SemanticState State { get; init; }
    public CellTreatment Treatment { get; init; }
    /// <summary>The part rectangle (absolute, inside the node bounds, before clipping).</summary>
    public CellRect Bounds { get; init; }
    /// <summary>Item index (list item, cluster item, menu item position) or part code (scroll bar), -1 when none.</summary>
    public int Index { get; init; }
    /// <summary>Item text without hotkey markers, or null.</summary>
    public string? Text { get; init; }
    public int HotkeyOffset { get; init; }
    public int HotkeyLength { get; init; }
    /// <summary>Secondary text (a menu item's shortcut), or null.</summary>
    public string? Detail { get; init; }
    public ushort Command { get; init; }
    public int Value { get; init; }
    internal int VisibleStart { get; init; }
    internal int VisibleCount { get; init; }
}

/// <summary>One shown view. Fields that index shared snapshot arrays are internal to the snapshot.</summary>
internal readonly struct SemanticNode
{
    public SemanticId Id { get; init; }
    /// <summary>Index of the parent node in <see cref="SemanticSnapshot.Nodes"/>, -1 for the root.</summary>
    public int Parent { get; init; }
    public int Depth { get; init; }
    public SemanticRole Role { get; init; }
    public SemanticState State { get; init; }
    /// <summary>Treatment of the node's own visible cells; parts override it inside their visible cells.</summary>
    public CellTreatment Treatment { get; init; }
    /// <summary>The view rectangle in absolute cells, unclipped.</summary>
    public CellRect Bounds { get; init; }
    /// <summary>Runtime type name of the view (diagnostics only; not a stable role).</summary>
    public string? TypeName { get; init; }
    public SemanticContent? Content { get; init; }
    internal int VisibleStart { get; init; }
    internal int VisibleCount { get; init; }
    internal int ShadowStart { get; init; }
    internal int ShadowCount { get; init; }
    internal int PartStart { get; init; }
    internal int PartCount { get; init; }
}

/// <summary>
/// Immutable semantic description of one view tree at one moment, in paint order: a parent precedes its children and
/// siblings run back to front, so a later node is drawn over an earlier one. Safe to read from any thread; it holds
/// no reference to a view.
/// </summary>
/// <remarks>
/// <para>Ownership: the node, part and rectangle arrays live in a <see cref="SemanticSceneData"/> that is
/// written once, by the builder, before the snapshot exists, and never again. Nothing is pooled or double-buffered:
/// a later capture either allocates new arrays or, when the scene came out identical, shares the previous
/// <see cref="Scene"/> object as a whole. A reader holding any snapshot therefore sees it unchanged for as long as it
/// holds it, on any thread, whatever the builder does next.</para>
/// <para><see cref="FrameGeneration"/> is the <see cref="TSharpVision.Drivers.ScreenGeneration"/> value the capture
/// saw: the snapshot describes the frame core had sent to the driver at that generation.</para>
/// </remarks>
internal sealed class SemanticSnapshot
{
    private readonly SemanticNode[] _nodes;
    private readonly SemanticPart[] _parts;
    private readonly CellRect[] _rects;

    private readonly SemanticShadowCell[] _shadowUnder;
    private readonly SemanticShadowCell[] _coverUnder;

    internal SemanticSnapshot(long sequence, long frameGeneration, SemanticSceneData scene)
        : this(sequence, frameGeneration, scene, []) { }

    internal SemanticSnapshot(long sequence, long frameGeneration, SemanticSceneData scene, SemanticShadowCell[] shadowUnder)
        : this(sequence, frameGeneration, scene, shadowUnder, []) { }

    internal SemanticSnapshot(long sequence, long frameGeneration, SemanticSceneData scene, SemanticShadowCell[] shadowUnder,
        SemanticShadowCell[] coverUnder)
    {
        _coverUnder = coverUnder;
        Sequence = sequence;
        FrameGeneration = frameGeneration;
        Scene = scene;
        _nodes = scene.Nodes;
        _parts = scene.Parts;
        _rects = scene.Rects;
        _shadowUnder = shadowUnder;
    }

    /// <summary>
    /// Cells of a lower window that a caster's shadow dims (<see cref="ShadowOf"/>) with the attribute that
    /// window's own buffer holds there, i.e. what the cell would carry without the classic shadow. Over a group that
    /// is not a window (the desktop under a dialog of the application) the topmost window in it counts. Cells without such a
    /// buffer are not listed; a cell under two shadows is listed twice, with the same attribute. Read-only data for the styled renderer, whose theme draws
    /// its own shadow; core's cells are unchanged. Cell data of this capture, not of the shared <see cref="Scene"/>: it
    /// follows the cells (typing under a shadow) without making an unchanged scene look changed.
    /// </summary>
    public ReadOnlySpan<SemanticShadowCell> ShadowUnder => _shadowUnder;

    /// <summary>
    /// The outer ring cells of each window, dialog and menu box (the cells a styled theme's inset panel only
    /// partly covers) with the attribute that the topmost lower sibling's own buffer holds there, i.e. the lower view's
    /// cell that the caster hides; found as for <see cref="ShadowUnder"/>. Listed from the lowest caster to the topmost: the
    /// last entry of a cell counts. Read-only data
    /// for the styled renderer, which fills the uncovered part of such a cell with that cell's background instead of
    /// the lower window's panel. Cell data of this capture, like <see cref="ShadowUnder"/>; the same array as the
    /// previous capture's when equal.
    /// </summary>
    public ReadOnlySpan<SemanticShadowCell> CoverUnder => _coverUnder;

    /// <summary>The <see cref="CoverUnder"/> array itself (identity: a renderer cache key).</summary>
    internal SemanticShadowCell[] CoverUnderArray => _coverUnder;

    /// <summary>Capture number of the builder that produced it (1 for its first capture).</summary>
    public long Sequence { get; }
    /// <summary>The screen generation this snapshot describes (see <see cref="TSharpVision.Drivers.ScreenGeneration"/>).</summary>
    public long FrameGeneration { get; }
    /// <summary>The immutable scene arrays; the same object as an earlier snapshot's when nothing changed in between.</summary>
    internal SemanticSceneData Scene { get; }
    /// <summary>True when both snapshots describe the very same scene (shared arrays, no change between them).</summary>
    public bool SharesSceneWith(SemanticSnapshot? other) => other != null && ReferenceEquals(Scene, other.Scene);
    public int Columns => Scene.Columns;
    public int Rows => Scene.Rows;
    public ReadOnlySpan<SemanticNode> Nodes => _nodes;
    public int Count => _nodes.Length;

    /// <summary>Cells of the node that reach the root, as disjoint rectangles in row order.</summary>
    public ReadOnlySpan<CellRect> VisibleOf(in SemanticNode node) => _rects.AsSpan(node.VisibleStart, node.VisibleCount);
    /// <summary>Cells the node's shadow dims (cells of views below it), as disjoint rectangles.</summary>
    public ReadOnlySpan<CellRect> ShadowOf(in SemanticNode node) => _rects.AsSpan(node.ShadowStart, node.ShadowCount);
    public ReadOnlySpan<SemanticPart> PartsOf(in SemanticNode node) => _parts.AsSpan(node.PartStart, node.PartCount);
    /// <summary>Visible cells of a part (part ∩ node visible region).</summary>
    public ReadOnlySpan<CellRect> VisibleOf(in SemanticPart part) => _rects.AsSpan(part.VisibleStart, part.VisibleCount);

    public int IndexOf(SemanticId id)
    {
        for (int i = 0; i < _nodes.Length; i++)
            if (_nodes[i].Id == id) return i;
        return -1;
    }

    public long VisibleArea(in SemanticNode node)
    {
        long area = 0;
        foreach (CellRect r in VisibleOf(node)) area += r.Area;
        return area;
    }
}

/// <summary>
/// The arrays of one captured scene. Created only by <see cref="SemanticSnapshotBuilder"/> from fresh arrays it never
/// touches again; shared by consecutive snapshots of an unchanged scene.
/// </summary>
internal sealed class SemanticSceneData
{
    internal SemanticSceneData(int columns, int rows, SemanticNode[] nodes, SemanticPart[] parts, CellRect[] rects)
    {
        Columns = columns;
        Rows = rows;
        Nodes = nodes;
        Parts = parts;
        Rects = rects;
    }

    public int Columns { get; }
    public int Rows { get; }
    internal SemanticNode[] Nodes { get; }
    internal SemanticPart[] Parts { get; }
    internal CellRect[] Rects { get; }

    /// <summary>True when the scene equals the builder's scratch output, field by field (content by reference: the
    /// builder reuses an unchanged node's content object, so equal content is the same object).</summary>
    internal bool SameAs(int columns, int rows, List<SemanticNode> nodes, List<SemanticPart> parts, List<CellRect> rects)
    {
        if (columns != Columns || rows != Rows || nodes.Count != Nodes.Length || parts.Count != Parts.Length
            || rects.Count != Rects.Length)
            return false;
        if (!System.Runtime.InteropServices.CollectionsMarshal.AsSpan(rects).SequenceEqual(Rects)) return false;
        for (int i = 0; i < Nodes.Length; i++)
            if (!Same(in Nodes[i], nodes[i])) return false;
        for (int i = 0; i < Parts.Length; i++)
            if (!Same(in Parts[i], parts[i])) return false;
        return true;
    }

    private static bool Same(in SemanticNode a, in SemanticNode b) =>
        a.Id == b.Id && a.Parent == b.Parent && a.Depth == b.Depth && a.Role == b.Role && a.State == b.State
        && a.Treatment == b.Treatment && a.Bounds == b.Bounds && ReferenceEquals(a.Content, b.Content)
        && string.Equals(a.TypeName, b.TypeName, StringComparison.Ordinal)
        && a.VisibleStart == b.VisibleStart && a.VisibleCount == b.VisibleCount && a.ShadowStart == b.ShadowStart
        && a.ShadowCount == b.ShadowCount && a.PartStart == b.PartStart && a.PartCount == b.PartCount;

    private static bool Same(in SemanticPart a, in SemanticPart b) =>
        a.Role == b.Role && a.State == b.State && a.Treatment == b.Treatment && a.Bounds == b.Bounds && a.Index == b.Index
        && string.Equals(a.Text, b.Text, StringComparison.Ordinal) && a.HotkeyOffset == b.HotkeyOffset
        && a.HotkeyLength == b.HotkeyLength && string.Equals(a.Detail, b.Detail, StringComparison.Ordinal)
        && a.Command == b.Command && a.Value == b.Value && a.VisibleStart == b.VisibleStart && a.VisibleCount == b.VisibleCount;
}
