#pragma warning disable TSVAUTO001 // The framework asks its own experimental automation which list is a secret.
using TSharpVision.Automation;
using TSharpVision.Constants;

namespace TSharpVision.Semantics;

/// <summary>
/// Built-in control adapters: read a view's own model and hit geometry and describe it. An adapter is registered for a
/// base type together with the types whose drawing it understands; a view whose <c>Draw</c> (or other drawing hook) is
/// declared anywhere else draws something the adapter cannot vouch for and falls back to Unknown + Keep, marked
/// <see cref="SemanticState.Fallback"/>. Views with no adapter and no description of their own are
/// Unknown + Keep.
/// </summary>
/// <remarks>
/// Part geometry always comes from the function the control uses for mouse handling (or, for drawn-only parts, from the
/// value its <c>Draw</c> uses): <see cref="TButton.PressRect"/>, <see cref="TFrame.ZoneAt"/>,
/// <see cref="TScrollBar.PartCodeAt"/>, <see cref="TCluster.ItemAt"/> and its column/row functions,
/// <see cref="TListViewer.ItemAtLocal"/>, <see cref="TMenuView.GetItemRect"/>, <see cref="TStatusLine.StatusItemAtLocal"/>.
/// Tests compare each part with that function cell by cell. The extension packages describe their own views through the
/// internal <see cref="TView.DescribeSemantics"/>, applications through the public <see cref="TView.DescribeSurface"/>. That
/// one comes first; when it gives no role, the view is described as if it were not there.
/// </remarks>
internal sealed class SemanticAdapters
{
    private delegate void Describer(TView view, SemanticNodeWriter writer);

    // A drawing hook: a delegate bound to the view's own override of one virtual drawing member. Its Method is the
    // implementation virtual dispatch runs, so its DeclaringType says who draws, without looking members up by name
    // (trim and Native AOT safe: no Type.GetMethod over a runtime type).
    private delegate Delegate DrawHook(TView view);

    private sealed record Entry(Type Type, Describer Describe, Type[] TrustedDrawers, DrawHook[] DrawHooks);

    private static readonly DrawHook DrawMember = static view => (Action)view.Draw;
    private static readonly DrawHook[] DrawOnly = [DrawMember];

    private delegate void RowWriter(int x, int y, int w, int h, Span<TScreenChar> row);
    private delegate void BufferWriter(int x, int y, int w, int h, TDrawBuffer row);

    // An editor's rows go through WriteLine, also when it redraws one line without Draw, so a subclass may colour them there.
    private static readonly DrawHook[] EditorHooks = [DrawMember, static view => (Func<TPalette>)view.GetPalette,
        static view => (Func<ushort, ushort>)view.GetColor, static view => (Func<int, byte>)view.MapColor,
        static view => (RowWriter)view.WriteLine];

    private readonly Dictionary<Type, Entry> _registered = new();
    // Per builder, not process-wide: the resolution of each runtime type, or null for Unknown.
    private readonly Dictionary<Type, Resolution> _resolved = new();

    /// <param name="Entry">Who describes the type, or null.</param>
    /// <param name="Fallback">Nobody may, although a base type is described.</param>
    /// <param name="Surface">The application's own description comes first.</param>
    private readonly record struct Resolution(Entry? Entry, bool Fallback, bool Surface);

    private readonly SurfaceDescription _surface = new();
    private HashSet<Type>? _failed; // types whose failing description was reported

    public SemanticAdapters()
    {
        Add(typeof(TProgram), Application, typeof(TGroup));
        Add(typeof(TGroup), Group, typeof(TGroup));
        Add(typeof(TDeskTop), Desktop, typeof(TGroup));
        Add(typeof(TBackground), Background, typeof(TBackground));
        Add(typeof(TWindow), Window, typeof(TGroup));
        Add(typeof(TDialog), Window, typeof(TGroup));
        Add(typeof(TFrame), Frame, typeof(TFrame));
        Add(typeof(TGroupBox), GroupBox, typeof(TGroupBox));
        // The group box's own fill child, the progress gauge, the file information pane, the editor indicator
        // and the history popup.
        Add(typeof(TGroupBox.Background), GroupBoxFill, typeof(TGroupBox.Background));
        Add(typeof(TProgressBar), ProgressBar, typeof(TProgressBar));
        Add(typeof(TFileInfoPane), InfoPane, typeof(TFileInfoPane));
        Add(typeof(TIndicator), Indicator, typeof(TIndicator));
        Add(typeof(THistoryWindow), HistoryWindow, typeof(TGroup));
        Add(typeof(TButton), Button, typeof(TButton));
        Add(typeof(TStaticText), StaticText, typeof(TStaticText));
        Add(typeof(TLabel), Label, typeof(TLabel));
        Add(typeof(TInputLine), InputLine, typeof(TInputLine));
        Add(typeof(TCheckBoxes), Cluster, typeof(TCheckBoxes));
        Add(typeof(TRadioButtons), Cluster, typeof(TRadioButtons));
        Add(typeof(TMultiCheckBoxes), Cluster, typeof(TMultiCheckBoxes));
        Add(typeof(TScrollBar), ScrollBar, [typeof(TScrollBar)], [DrawMember, static view => (Action<int>)((TScrollBar)view).DrawPos]);
        Add(typeof(TListViewer), ListViewer, typeof(TListViewer));
        Add(typeof(TMenuBar), Menu, typeof(TMenuBar));
        Add(typeof(TMenuBox), Menu, typeof(TMenuBox));
        Add(typeof(TStatusLine), StatusLine, typeof(TStatusLine));
        Add(typeof(THistory), History, typeof(THistory));
        // The combo box composite and its dropdown popup (all parts are internal, sealed views of TComboBox).
        Add(typeof(TComboBox), ComboBox, typeof(TGroup));
        Add(typeof(TComboBoxField), ComboField, typeof(TComboBoxField));
        Add(typeof(TComboBoxInputLine), ComboInput, typeof(TComboBoxInputLine));
        Add(typeof(TComboBoxButton), ComboButton, typeof(TComboBoxButton));
        Add(typeof(TComboBoxDropDown), ComboDropDown, typeof(TGroup));
        // The outline viewer (a list well with tree glyphs) and the help topic viewer (a document surface).
        Add(typeof(TOutlineViewer), Outline, typeof(TOutlineViewer));
        Add(typeof(THelpViewer), HelpViewer, typeof(THelpViewer));
        // The stock memo and the plain editors. The colours are hooks too: an editor with colours of its own keeps its cells.
        Add(typeof(TMemo), Memo, [typeof(TEditor), typeof(TMemo), typeof(TView)], EditorHooks);
        Type[] editor = [typeof(TEditor), typeof(TFileEditor), typeof(TView)];
        Add(typeof(TEditor), Editor, editor, EditorHooks);
        Add(typeof(TFileEditor), Editor, editor, EditorHooks);
    }

    private void Add(Type type, Describer describe, Type trustedDrawer) => Add(type, describe, [trustedDrawer], DrawOnly);

    private void Add(Type type, Describer describe, Type[] trusted, DrawHook[] hooks) =>
        _registered[type] = new Entry(type, describe, trusted, hooks);

    public void Describe(TView view, SemanticNodeWriter writer)
    {
        (Entry? entry, bool fallback, bool surface) = Resolve(view);
        if (surface && DescribeSurface(view, writer)) return;
        if (entry == null)
        {
            writer.Role = SemanticRole.Unknown;
            writer.Treatment = CellTreatment.Keep;
            if (fallback) writer.ExtraState |= SemanticState.Fallback;
        }
        else
        {
            entry.Describe(view, writer);
            if ((writer.ExtraState & SemanticState.Fallback) == 0) return;
        }
        if (view is not TGroup && OnGrayWindowSurface(view)) writer.ExtraState |= SemanticState.PanelSurface;
    }

    // The application's description of the view. An exception in it must not end the application or lose the frame: the
    // view is then drawn as if it had no description, and the first one of each type is reported. Without its message, which
    // may quote what the view shows.
    private bool DescribeSurface(TView view, SemanticNodeWriter writer)
    {
        try
        {
            if (_surface.Describe(view, this, writer)) return true;
        }
        catch (Exception ex)
        {
            if ((_failed ??= []).Add(view.GetType()))
                Console.Error.WriteLine($"Warning: {view.GetType().FullName}.DescribeSurface failed " +
                    $"({ex.GetType().Name}); the view is drawn without its description.");
        }
        writer.Restart();
        return false;
    }

    /// <summary>
    /// The description of the framework control <paramref name="view"/> derives from, over the characters the view draws
    /// itself (<see cref="SurfaceDescription.UseBuiltInRole"/>). False when there is none that keeps the characters.
    /// </summary>
    internal bool DescribeBuiltIn(TView view, SemanticNodeWriter writer)
    {
        writer.Restart();
        if (SemanticsDescriber(view) != typeof(TView)) view.DescribeSemantics(writer);
        else RegisteredBase(view.GetType())?.Describe(view, writer);
        if (writer.Role is SemanticRole.MenuBar or SemanticRole.StatusLine)
            // Both palettes: normal, disabled and shortcut text, then the same in the selected item.
            writer.KeepBarGlyphs(view.GetColor(0x0301) | (byte)view.GetColor(0x02) << 16 | (byte)view.GetColor(0x06) << 24);
        if (writer.Role != SemanticRole.Unknown && writer.Treatment != CellTreatment.Replace) return true;
        writer.Restart();
        return false;
    }

    // The answer depends only on the view's runtime type, so it is cached per type.
    private Resolution Resolve(TView view)
    {
        Type type = view.GetType();
        if (_resolved.TryGetValue(type, out Resolution known)) return known;
        Type surface = view.SurfaceDescriber.Method.DeclaringType!;
        bool described = surface != typeof(TView);
        bool covers = described && KnowsDrawing(surface, view);
        Entry? entry = null;
        bool fallback = described && !covers;
        Type describer = SemanticsDescriber(view);
        if (describer != typeof(TView))
        {
            if (KnowsDrawing(describer, view)) (entry, fallback) = (SelfDescribed, false);
            else fallback = true;
        }
        else if (RegisteredBase(type) is { } registered)
        {
            if (Trusts(registered, view)) (entry, fallback) = (registered, false);
            else fallback = true;
        }
        return _resolved[type] = new Resolution(entry, fallback, covers);
    }

    private static Type SemanticsDescriber(TView view) =>
        ((Action<SemanticNodeWriter>)view.DescribeSemantics).Method.DeclaringType!;

    private Entry? RegisteredBase(Type type)
    {
        for (Type? t = type; t != null && t != typeof(object); t = t.BaseType)
            if (_registered.TryGetValue(t, out Entry? entry)) return entry;
        return null;
    }

    private static bool KnowsDrawing(Type describer, TView view) =>
        Knows(describer, (Action)view.Draw) && Knows(describer, (Func<TPalette>)view.GetPalette)
        && Knows(describer, (Func<ushort, ushort>)view.GetColor) && Knows(describer, (Func<int, byte>)view.MapColor)
        && Knows(describer, (RowWriter)view.WriteLine) && Knows(describer, (BufferWriter)view.WriteLine);

    // A view that describes itself (TView.DescribeSemantics).
    private static readonly Entry SelfDescribed = new(typeof(TView), static (view, w) => view.DescribeSemantics(w), [], []);

    // A self-description covers the drawing its type declares or inherits, not what a subclass overrides afterwards.
    private static bool Knows(Type describer, Delegate drawing) => drawing.Method.DeclaringType!.IsAssignableFrom(describer);

    /// <summary>
    /// Whether every drawing hook of <paramref name="view"/> runs an implementation declared by one of the entry's trusted
    /// types. A hook overridden anywhere else (in the application's subclass) draws something the adapter cannot vouch for.
    /// </summary>
    private static bool Trusts(Entry entry, TView view)
    {
        foreach (DrawHook hook in entry.DrawHooks)
            if (Array.IndexOf(entry.TrustedDrawers, hook(view).Method.DeclaringType) < 0) return false;
        return true;
    }

    /// <summary>
    /// Whether the nearest window around <paramref name="view"/>
    /// draws its interior on light grey (background index 7 of its frame's interior attribute).
    /// </summary>
    internal static bool OnGrayWindowSurface(TView view)
    {
        for (TGroup? g = view.owner; g != null; g = g.owner)
            if (g is TWindow window)
                return window.frame is { } frame && (frame.InteriorColor() & 0xF0) == 0x70;
        return false;
    }

    // ── Groups ─────────────────────────────────────────────────────────────

    private static void Application(TView view, SemanticNodeWriter w) => w.Role = SemanticRole.Application;

    private static void Group(TView view, SemanticNodeWriter w) => w.Role = SemanticRole.Group;

    private static void Desktop(TView view, SemanticNodeWriter w) => w.Role = SemanticRole.Desktop;

    private static void Background(TView view, SemanticNodeWriter w)
    {
        w.Role = SemanticRole.Background;
        w.Treatment = CellTreatment.Replace;
    }

    private static void Window(TView view, SemanticNodeWriter w)
    {
        var window = (TWindow)view;
        w.Role = view is TDialog ? SemanticRole.Dialog : SemanticRole.Window;
        w.SetContent(new SemanticContentDraft
        {
            Text = window.GetTitle(short.MaxValue),
            Number = window.number == Views.wnNoNumber ? 0 : window.number,
        });
        if (window.CanMinimize) w.ExtraState |= SemanticState.Minimizable;
        AddScrollBarSlots(window, w);
    }

    // The frame cells reserved by the window's docked scroll bars, shown or hidden — where
    // TWindow.StandardScrollBar and TEditWindow put them (a direct child in the frame's right column between the title
    // and bottom rows, or in its bottom row between the corners). A stable geometric fact of the window, so a styled
    // frame does not change shape when TEditor hides the bars of an inactive window. Reads the child ring only.
    private static void AddScrollBarSlots(TWindow window, SemanticNodeWriter w)
    {
        if (window.last == null) return;
        int width = window.size.x, height = window.size.y;
        TView? first = window.First();
        int guard = 0;
        for (TView? p = first; p != null && guard++ < 100_000; p = p.Next)
        {
            if (p is TScrollBar bar)
            {
                int x = bar.origin.x, y = bar.origin.y, bw = bar.size.x, bh = bar.size.y;
                if (bw == 1 && bh > 1 && x == width - 1 && y > 0 && y + bh < height)
                {
                    w.ExtraState |= SemanticState.DockedRight;
                    w.AddPart(SemanticRole.ScrollBarSlot, x, y, bw, bh, w.Treatment, SemanticState.Vertical);
                }
                else if (bh == 1 && bw > 1 && y == height - 1 && x > 0 && x + bw < width)
                {
                    w.ExtraState |= SemanticState.DockedBottom;
                    w.AddPart(SemanticRole.ScrollBarSlot, x, y, bw, bh, w.Treatment);
                }
            }
            if (ReferenceEquals(p, window.last)) break;
        }
    }

    // TGroupBox.Draw writes the border ring (its only own cells: the children are clipped to ContentRect) and
    // the title block in the top border; the title is plain presentation text (no mnemonic markup is interpreted).
    private static void GroupBox(TView view, SemanticNodeWriter w)
    {
        var box = (TGroupBox)view;
        w.Role = SemanticRole.GroupBox;
        w.SetContent(new SemanticContentDraft { Text = box.Title });
        if (!box.ShowBorder || view.size.x <= 0 || view.size.y <= 0) return;
        w.Treatment = CellTreatment.Replace;
        if (box.TryGetTitleBlock(out int start, out int block, out int length, out _))
            w.AddPart(SemanticRole.Label, start, 0, block, 1, CellTreatment.Replace,
                w.Enabled ? SemanticState.Enabled : SemanticState.None, value: (int)box.TitleAlignment, plainText: box.Title[..length]);
    }

    // The group box's bottommost fill child: blank cells in the group's background colour.
    private static void GroupBoxFill(TView view, SemanticNodeWriter w)
    {
        w.Role = SemanticRole.Group;
        w.Treatment = CellTreatment.Replace;
    }

    // ── Progress bar, information pane, indicator ──────────────

    // TProgressBar.Draw: row 0 = the track over BarWidth cells, FilledCells whole cells filled (determinate) or the
    // GetActivityCells block (indeterminate), the percentage column after the bar; the rows below in the track colour.
    private static void ProgressBar(TView view, SemanticNodeWriter w)
    {
        var bar = (TProgressBar)view;
        w.Role = SemanticRole.ProgressBar;
        w.Treatment = CellTreatment.Replace;
        bool indeterminate = bar.IsIndeterminate;
        if (indeterminate) w.ExtraState |= SemanticState.Indeterminate;
        int width = bar.BarWidth;
        w.SetContent(new SemanticContentDraft
        {
            RangeMin = 0,
            RangeMax = 100,
            RangeValue = indeterminate ? 0 : bar.Percent,
            ItemCount = Math.Max(0, width),
        });
        if (view.size.x <= 0 || view.size.y <= 0) return;
        SemanticState enabled = w.Enabled ? SemanticState.Enabled : SemanticState.None;
        if (width > 0) w.AddPart(SemanticRole.ProgressBar, 0, 0, width, 1, CellTreatment.Replace, enabled, index: 0);
        (int start, int length) = indeterminate ? bar.GetActivityCells() : (0, bar.FilledCells);
        if (length > 0)
            w.AddPart(SemanticRole.ProgressBar, start, 0, length, 1, CellTreatment.Replace,
                enabled | (indeterminate ? SemanticState.Indeterminate : SemanticState.None), index: 1, value: length);
        if (bar.ShowPercentage && view.size.x > TProgressBar.PercentageWidth)
            w.AddPart(SemanticRole.StaticText, width, 0, TProgressBar.PercentageWidth, 1, CellTreatment.GlyphOnly, enabled,
                plainText: indeterminate ? string.Empty : bar.Percent.ToString(System.Globalization.CultureInfo.InvariantCulture) + "%");
    }

    // TFileInfoPane.Draw: three rows of grid-exact text (path, name, size and date) on one colour.
    private static void InfoPane(TView view, SemanticNodeWriter w)
    {
        var pane = (TFileInfoPane)view;
        w.Role = SemanticRole.InfoPane;
        w.Treatment = CellTreatment.GlyphOnly;
        w.SetContent(new SemanticContentDraft { Text = pane.FileBlock.name ?? string.Empty, Value = pane.ShownPath });
    }

    // TIndicator.Draw: its row filled with a frame line, "●" in column 0 while modified, and " line:column " placed so the
    // colon lands in column 8. Only the run and the mark are glyphs the styled scene keeps; the line fill is not drawn.
    private static void Indicator(TView view, SemanticNodeWriter w)
    {
        var indicator = (TIndicator)view;
        w.Role = SemanticRole.Indicator;
        w.Treatment = CellTreatment.Replace;
        string s = " " + (indicator.location.y + 1) + ":" + (indicator.location.x + 1) + " ";
        w.SetContent(new SemanticContentDraft { Text = s.Trim() });
        if (view.size.x <= 0 || view.size.y <= 0) return;
        int start = 8 - s.IndexOf(':'), length = s.Length;
        if (start < 0) { length += start; start = 0; }
        if (length > 0) w.AddPart(SemanticRole.StaticText, start, 0, length, 1, CellTreatment.GlyphOnly, index: 0, plainText: s.Trim());
        if (indicator.modified) w.AddPart(SemanticRole.StaticText, 0, 0, 1, 1, CellTreatment.GlyphOnly, index: 1);
    }

    // THistoryWindow: the modal history list THistory opens beside its input line — a window (frame with its close gadget,
    // the viewer, its scroll bars), marked as a popup of its control like the combo box's dropdown.
    private static void HistoryWindow(TView view, SemanticNodeWriter w)
    {
        Window(view, w);
        w.ExtraState |= SemanticState.Popup;
    }

    // ── Frame ──────────────────────────────────────────────────────────────

    private static void Frame(TView view, SemanticNodeWriter w)
    {
        var frame = (TFrame)view;
        w.Role = SemanticRole.Frame;
        w.Treatment = CellTreatment.Replace;
        if (frame.owner is not TWindow window) return;
        string? title = window.GetTitle(short.MaxValue);
        w.SetContent(new SemanticContentDraft { Text = title });
        int width = frame.size.x, height = frame.size.y;
        if (width <= 0 || height <= 0) return;
        // Movable = the condition under which TFrame.HandleEvent drags from the title row.
        bool movable = (frame.state & Views.sfActive) != 0 && (window.flags & Views.wfMove) != 0
            && ((frame.state | window.state) & Views.sfDisabled) == 0;
        bool active = (frame.state & Views.sfActive) != 0;
        // An inactive title bar records which gadgets the window has (read-only marks for a styled renderer that
        // shows inactive controls, e.g. grey traffic lights); it creates no gadget part, so nothing new can act.
        SemanticState titleState = movable ? SemanticState.Movable : SemanticState.None;
        if (!active)
        {
            if ((window.flags & Views.wfClose) != 0) titleState |= SemanticState.InertClose;
            if (frame.MinimizeZoneX() >= 0) titleState |= SemanticState.InertMinimize;
            if ((window.flags & Views.wfZoom) != 0) titleState |= SemanticState.InertZoom;
        }
        w.AddPart(SemanticRole.TitleBar, 0, 0, width, 1, CellTreatment.Replace, titleState, plainText: title);
        // The icons are drawn, and act, only while the frame is active (TFrame.Draw and HandleEvent).
        if (!active) return;
        bool zoomed = false;
        if ((window.flags & Views.wfZoom) != 0)
        {
            TPoint min = default, max = default;
            window.SizeLimits(ref min, ref max);
            zoomed = window.size == max;
        }
        // The minimize gadget is a part only while it acts now (CanMinimize follows the modal scope).
        bool canMinimize = window.CanMinimize;
        AddZoneRuns(frame, w, 0, window.flags, zoomed, canMinimize);
        if (height > 1) AddZoneRuns(frame, w, height - 1, window.flags, zoomed, canMinimize);
    }

    // One part per run of equal TFrame.ZoneAt results on a row, for the zones the window flags enable.
    private static void AddZoneRuns(TFrame frame, SemanticNodeWriter w, int y, byte flags, bool zoomed, bool canMinimize)
    {
        int width = frame.size.x;
        int x = 0;
        while (x < width)
        {
            TFrame.FrameZone zone = frame.ZoneAt(new TPoint(x, y));
            int start = x;
            while (x < width && frame.ZoneAt(new TPoint(x, y)) == zone) x++;
            switch (zone)
            {
                case TFrame.FrameZone.Close when (flags & Views.wfClose) != 0:
                    w.AddPart(SemanticRole.CloseButton, start, y, x - start, 1, CellTreatment.Replace, command: Views.cmClose);
                    break;
                case TFrame.FrameZone.Zoom when (flags & Views.wfZoom) != 0:
                    w.AddPart(SemanticRole.ZoomButton, start, y, x - start, 1, CellTreatment.Replace,
                        zoomed ? SemanticState.Expanded : SemanticState.None, command: Views.cmZoom);
                    break;
                case TFrame.FrameZone.Minimize when canMinimize:
                    w.AddPart(SemanticRole.MinimizeButton, start, y, x - start, 1, CellTreatment.Replace, command: Views.cmMinimize);
                    break;
                case TFrame.FrameZone.GrowCorner when (flags & Views.wfGrow) != 0:
                    w.AddPart(SemanticRole.GrowHandle, start, y, x - start, 1, CellTreatment.Replace);
                    break;
            }
        }
    }

    // ── Button ─────────────────────────────────────────────────────────────

    private static void Button(TView view, SemanticNodeWriter w)
    {
        var button = (TButton)view;
        w.Role = SemanticRole.Button;
        w.Treatment = CellTreatment.Replace;
        if (button.AmDefault) w.ExtraState |= SemanticState.Default;
        if (button.DrawnPressed) w.ExtraState |= SemanticState.Pressed;
        w.SetMarkedContent(button.Title, button.Command);

        TRect face = button.PressRect();
        int width = button.size.x, height = button.size.y;
        SemanticState faceState = button.DrawnPressed ? SemanticState.Pressed : SemanticState.None;
        if (button.AmDefault) faceState |= SemanticState.Default;
        w.AddPart(SemanticRole.ButtonFace, face.a.x, face.a.y, face.b.x - face.a.x, face.b.y - face.a.y,
            CellTreatment.Replace, faceState, markedText: button.Title, command: button.Command,
            value: button.Flags & ButtonConstants.bfLeftJust);
        // The cells around the face: left column, right shadow column, bottom shadow row.
        w.AddPart(SemanticRole.ButtonShadow, 0, 0, face.a.x, face.b.y, CellTreatment.Replace);
        w.AddPart(SemanticRole.ButtonShadow, face.b.x, 0, width - face.b.x, face.b.y, CellTreatment.Replace);
        w.AddPart(SemanticRole.ButtonShadow, 0, face.b.y, width, height - face.b.y, CellTreatment.Replace);
    }

    // ── Drop-down button ───────────────────────────────────────────────────

    // THistory, the arrow beside an input line that opens its history list. Its Draw decides the same three
    // states: disabled when the view is, or its linked input is disabled or holds a secret; the arrow highlighted while
    // the input has focus.
    private static void History(TView view, SemanticNodeWriter w)
    {
        var history = (THistory)view;
        w.Role = SemanticRole.DropDownButton;
        w.Treatment = CellTreatment.Replace;
        bool enabled = w.Enabled && history.LinkAllowsHistory;
        SemanticState state = enabled ? SemanticState.Enabled : SemanticState.None;
        if (enabled && history.Link?.GetState(Views.sfFocused) == true) state |= SemanticState.Highlighted;
        if (state.HasFlag(SemanticState.Highlighted)) w.ExtraState |= SemanticState.Highlighted;
        if (history.Link != null) w.SetContent(new SemanticContentDraft { Link = w.IdOf(history.Link) });
        w.AddPart(SemanticRole.DropDownButton, 0, 0, view.size.x, view.size.y, CellTreatment.Replace, state);
    }

    // ── Combo box ────────────────────────────────────────────────

    // The combo box group: no cells of its own (its field and arrow cover it); what it shows and whether it is open.
    private static void ComboBox(TView view, SemanticNodeWriter w)
    {
        var combo = (TComboBox)view;
        w.Role = SemanticRole.ComboBox;
        if (combo.IsEditable) w.ExtraState |= SemanticState.Editable;
        if (combo.IsDropDownOpen) w.ExtraState |= SemanticState.Expanded;
        if (combo.IsArrowHighlighted) w.ExtraState |= SemanticState.Highlighted;
        bool secret = combo.HoldsSecret;   // then neither the text nor which item it is
        w.SetContent(new SemanticContentDraft
        {
            Text = secret ? null : combo.Text,
            ItemCount = combo.ItemCount,
            CurrentItem = secret ? -1 : combo.SelectedIndex,
        });
    }

    // The combo box a part belongs to, or null when the part is not in one or the combo box draws itself (a subclass
    // with its own Draw): then the part is Unknown + Keep + Fallback, so a custom-drawn combo is never half replaced.
    private TComboBox? TrustedCombo(TView part, SemanticNodeWriter w)
    {
        if (part.owner is TComboBox combo && Resolve(combo).Entry != null) return combo;
        w.Role = SemanticRole.Unknown;
        w.Treatment = CellTreatment.Keep;
        w.ExtraState |= SemanticState.Fallback;
        return null;
    }

    // TComboBoxField.Draw: the selected item from column 1, clipped to the field less one cell at each side, a '>' in the
    // last column when clipped (not when disabled); the whole field in the "selected" colour while focused.
    private void ComboField(TView view, SemanticNodeWriter w)
    {
        if (TrustedCombo(view, w) is not { } combo) return;
        w.Role = SemanticRole.ComboBoxField;
        w.Treatment = CellTreatment.GlyphOnly;
        int width = view.size.x;
        string text = combo.SelectedItem ?? string.Empty;
        string shown = width > 2 && text.Length > 0 ? TComboBox.ClipCells(text, width - 2) : string.Empty;
        bool focused = (view.state & Views.sfFocused) != 0 && !combo.IsDisabled;
        int cells = shown.Length > 0 ? CellText.Measure(shown) : 0;
        w.SetContent(new SemanticContentDraft
        {
            Value = text,
            SelectionStart = focused && cells > 0 ? 1 : 0,
            SelectionEnd = focused && cells > 0 ? 1 + cells : 0,
        });
        if (width > 2) w.AddPart(SemanticRole.InputField, 1, 0, width - 2, view.size.y, CellTreatment.GlyphOnly);
        if (shown.Length < text.Length && width > 2 && !combo.IsDisabled)
            w.AddPart(SemanticRole.ScrollForward, width - 1, 0, 1, 1, CellTreatment.Replace);
    }

    // The editable combo's TInputLine: exactly an input line while enabled (its Draw is TInputLine.Draw); disabled, its
    // own Draw shows the text from column 1 with no arrows, caret or selection.
    private void ComboInput(TView view, SemanticNodeWriter w)
    {
        if (TrustedCombo(view, w) is not { } combo) return;
        if (!combo.IsDisabled)
        {
            InputLine(view, w);
            return;
        }
        var input = (TInputLine)view;
        w.Role = SemanticRole.InputLine;
        w.Treatment = CellTreatment.GlyphOnly;
        if (input.PasswordChar != null) w.ExtraState |= SemanticState.Masked;
        w.SetContent(new SemanticContentDraft
        {
            Value = input.HoldsSecret ? null : input.Data,
            Number = input.HoldsSecret ? 0 : input.MaxLen,
        });
        if (input.size.x > 2)
            w.AddPart(SemanticRole.InputField, 1, 0, input.size.x - 2, input.size.y, CellTreatment.GlyphOnly);
    }

    // TComboBoxButton.Draw: one surface with the arrow; disabled with the combo box, highlighted while the combo box has
    // the focus or its dropdown is open. Pressed = the dropdown is open.
    private void ComboButton(TView view, SemanticNodeWriter w)
    {
        if (TrustedCombo(view, w) is not { } combo) return;
        w.Role = SemanticRole.DropDownButton;
        w.Treatment = CellTreatment.Replace;
        bool enabled = w.Enabled && !combo.IsDisabled;
        SemanticState state = enabled ? SemanticState.Enabled : SemanticState.None;
        if (enabled && combo.IsArrowHighlighted) state |= SemanticState.Highlighted;
        if (combo.IsDropDownOpen) state |= SemanticState.Pressed;
        w.ExtraState |= state & (SemanticState.Highlighted | SemanticState.Pressed);
        w.SetContent(new SemanticContentDraft { Link = w.IdOf(combo) });
        w.AddPart(SemanticRole.DropDownButton, 0, 0, view.size.x, view.size.y, CellTreatment.Replace, state);
    }

    // The dropdown is a window (frame, list, optional scroll bar), marked as a popup of its control.
    private static void ComboDropDown(TView view, SemanticNodeWriter w)
    {
        Window(view, w);
        w.ExtraState |= SemanticState.Popup;
    }

    // ── Text ───────────────────────────────────────────────────────────────

    private static void StaticText(TView view, SemanticNodeWriter w)
    {
        var text = (TStaticText)view;
        w.Role = SemanticRole.StaticText;
        // Wrapped multi-line text keeps its exact cell layout: styled background, classic glyphs.
        w.Treatment = CellTreatment.GlyphOnly;
        text.GetText(out string s);
        w.SetContent(new SemanticContentDraft { Text = s });
    }

    private static void Label(TView view, SemanticNodeWriter w)
    {
        var label = (TLabel)view;
        w.Role = SemanticRole.Label;
        w.Treatment = CellTreatment.Replace;
        if (label.Light) w.ExtraState |= SemanticState.Highlighted;
        label.GetText(out string s);
        (string? text, int offset, int length) = w.StripHotkey(s);
        w.SetContent(new SemanticContentDraft
        {
            Text = text,
            HotkeyOffset = offset,
            HotkeyLength = length,
            Link = label.Link != null ? w.IdOf(label.Link) : SemanticId.None,
        });
    }

    // ── Input line ─────────────────────────────────────────────────────────

    private static void InputLine(TView view, SemanticNodeWriter w)
    {
        var input = (TInputLine)view;
        w.Role = SemanticRole.InputLine;
        w.Treatment = CellTreatment.GlyphOnly;
        bool masked = input.PasswordChar != null;
        if (masked) w.ExtraState |= SemanticState.Masked;

        int width = input.size.x;
        bool focused = (input.state & Views.sfFocused) != 0;
        int selStart = 0, selEnd = 0;
        if ((input.state & Views.sfSelected) != 0)
        {
            (int left, int right) = input.SelectionColumns();
            if (left < right) { selStart = left + 1; selEnd = right + 1; }
        }
        w.SetContent(new SemanticContentDraft
        {
            // Data minimization: a line that is or was masked exposes neither its value nor its length, as in Automation.
            Value = input.HoldsSecret ? null : input.Data,
            Number = input.HoldsSecret ? 0 : input.MaxLen,
            CaretColumn = focused && (input.state & Views.sfCursorVis) != 0 ? input.cursor.x : -1,
            SelectionStart = selStart,
            SelectionEnd = selEnd,
            Secret = input.HoldsSecret,
        });
        if (width > 2)
            w.AddPart(SemanticRole.InputField, 1, 0, width - 2, input.size.y, CellTreatment.GlyphOnly,
                masked ? SemanticState.Masked : SemanticState.None);
        // The overflow arrows are drawn from CanScroll, as Draw does.
        if (input.CanScroll(-1)) w.AddPart(SemanticRole.ScrollBack, 0, 0, 1, 1, CellTreatment.Replace);
        if (input.CanScroll(1) && width > 1) w.AddPart(SemanticRole.ScrollForward, width - 1, 0, 1, 1, CellTreatment.Replace);
    }

    // ── Clusters ───────────────────────────────────────────────────────────

    private static void Cluster(TView view, SemanticNodeWriter w)
    {
        var cluster = (TCluster)view;
        (SemanticRole group, SemanticRole item) = view switch
        {
            TRadioButtons => (SemanticRole.RadioGroup, SemanticRole.RadioButton),
            TMultiCheckBoxes => (SemanticRole.MultiCheckGroup, SemanticRole.MultiCheckBox),
            _ => (SemanticRole.CheckBoxGroup, SemanticRole.CheckBox),
        };
        w.Role = group;
        w.Treatment = CellTreatment.Replace;
        int count = cluster.Strings.Count;
        w.SetContent(new SemanticContentDraft { ItemCount = count, CurrentItem = cluster.sel, RangeValue = unchecked((int)cluster.value) });
        int rows = cluster.size.y, width = cluster.size.x;
        if (rows <= 0 || width <= 0) return;
        int cachedGroup = -1, x0 = 0, x1 = 0;
        for (int i = 0; i < count; i++)
        {
            // FindSel's geometry: item i sits in column group i / rows, which spans [Column(g), Column(g + rows)).
            int groupStart = i - i % rows;
            if (groupStart != cachedGroup)
            {
                cachedGroup = groupStart;
                x0 = cluster.ItemColumn(groupStart);
                x1 = Math.Min(width, cluster.ItemColumn(groupStart + rows));
            }
            if (x0 >= width || x1 <= x0) continue;
            byte mark = cluster.MultiMark(i);
            SemanticState state = SemanticState.None;
            if (w.Enabled && cluster.ButtonState(i)) state |= SemanticState.Enabled;
            if (mark != 0) state |= SemanticState.Checked;
            if (i == cluster.sel) state |= SemanticState.Current;
            if (i == cluster.sel && (cluster.state & Views.sfFocused) != 0) state |= SemanticState.Focused;
            w.AddPart(item, x0, cluster.ItemRow(i), x1 - x0, 1, CellTreatment.Replace, state, i,
                markedText: cluster.GetItemText(i), value: mark, detail: (view as TMultiCheckBoxes)?.StateMark(mark));
        }
    }

    // ── Scroll bar ─────────────────────────────────────────────────────────

    private static void ScrollBar(TView view, SemanticNodeWriter w)
    {
        var bar = (TScrollBar)view;
        bool vertical = bar.size.x == 1;
        w.Role = SemanticRole.ScrollBar;
        w.Treatment = CellTreatment.Replace;
        if (vertical) w.ExtraState |= SemanticState.Vertical;
        w.SetContent(new SemanticContentDraft
        {
            RangeValue = bar.value,
            RangeMin = bar.minVal,
            RangeMax = bar.maxVal,
            PageStep = bar.pgStep,
            Secret = TAutomation.MaskedPopupOf(bar) != null,   // tells the current row
        });
        int length = vertical ? bar.size.y : bar.size.x;
        int across = vertical ? bar.size.x : bar.size.y;
        if (length <= 0 || across <= 0) return;

        // The same inputs mouse handling gives PartCodeAt: thumb as drawn, far arrow at GetSize() - 1, grown extent.
        int thumb = bar.DrawnThumbPos >= 0 ? bar.DrawnThumbPos : bar.GetPos();
        int last = bar.GetSize() - 1;
        TRect extent = bar.GetExtent();
        extent.Grow(1, 1);
        bool hasThumb = bar.maxVal != bar.minVal;
        int pos = 0;
        while (pos < length)
        {
            int code = PartAt(pos);
            int start = pos;
            while (pos < length && PartAt(pos) == code) pos++;
            SemanticRole role = code switch
            {
                Views.sbLeftArrow or Views.sbUpArrow => SemanticRole.ScrollArrowBack,
                Views.sbPageLeft or Views.sbPageUp => SemanticRole.ScrollPageBack,
                Views.sbPageRight or Views.sbPageDown => SemanticRole.ScrollPageForward,
                Views.sbRightArrow or Views.sbDownArrow => SemanticRole.ScrollArrowForward,
                // A zero range draws no thumb: the indicator cell is plain track (it still hit-tests as the indicator).
                Views.sbIndicator => hasThumb ? SemanticRole.ScrollThumb : SemanticRole.ScrollTrack,
                _ => SemanticRole.Unknown,
            };
            if (role == SemanticRole.Unknown) continue;
            if (vertical) w.AddPart(role, 0, start, across, pos - start, CellTreatment.Replace, index: code);
            else w.AddPart(role, start, 0, pos - start, across, CellTreatment.Replace, index: code);
        }

        int PartAt(int along) => TScrollBar.PartCodeAt(vertical ? new TPoint(0, along) : new TPoint(along, 0),
            extent, thumb, last, vertical);
    }

    // ── List viewer ────────────────────────────────────────────────────────

    private static void ListViewer(TView view, SemanticNodeWriter w)
    {
        var list = (TListViewer)view;
        w.Role = SemanticRole.ListBox;
        w.Treatment = CellTreatment.GlyphOnly;
        // The open list of a masked line or combo box: its rows and the current one tell the text, as in Automation.
        bool secret = TAutomation.MaskedPopupOf(list) != null;
        w.SetContent(new SemanticContentDraft
        {
            Secret = secret,
            ItemCount = list.range,
            CurrentItem = list.range > 0 && !secret ? list.focused : -1,
            TopItem = list.topItem,
            Number = list.numCols,
        });
        int rows = list.size.y, width = list.size.x, cols = list.numCols;
        if (rows <= 0 || width <= 0 || cols <= 0) return;
        bool drawnFocused = (list.state & (Views.sfSelected | Views.sfActive)) == (Views.sfSelected | Views.sfActive);
        int indent = list.hScrollBar?.value ?? 0;
        int colWidth = list.ColumnWidth;
        for (int j = 0; j < cols; j++)
        {
            int curCol = j * colWidth;
            if (curCol >= width) break;
            // Draw's column width: the last column runs to the right edge (its separator lands outside the view).
            int cellWidth = j == cols - 1 ? width - curCol + 1 : colWidth;
            for (int i = 0; i < rows; i++)
            {
                int item = j * rows + i + list.topItem;
                int separator = curCol + cellWidth - 1;
                if (item < list.range)
                {
                    SemanticState state = SemanticState.None;
                    if (w.Enabled) state |= SemanticState.Enabled;
                    if (item == list.focused) state |= SemanticState.Current;
                    if (item == list.focused && drawnFocused) state |= SemanticState.Focused;
                    if (list.IsSelected(item)) state |= SemanticState.Selected;
                    w.AddPart(SemanticRole.ListRow, curCol, i, Math.Min(separator, width) - curCol, 1,
                        CellTreatment.GlyphOnly, state, item, plainText: secret ? null : list.GetText(item, cellWidth + indent));
                }
                if (separator < width)
                    w.AddPart(SemanticRole.ListSeparator, separator, i, 1, 1, CellTreatment.Replace,
                        index: item < list.range ? item : -1);
            }
        }
    }

    // An outline is a list well whose rows keep their cells (tree glyphs, indentation, '+' markers); each row is
    // a ListRow part with the state its Draw colours it by, its graph cells a TreeGraph part right after it.
    private static void Outline(TView view, SemanticNodeWriter w)
    {
        var outline = (TOutlineViewer)view;
        w.Role = SemanticRole.ListBox;
        w.Treatment = CellTreatment.GlyphOnly;
        w.SetContent(new SemanticContentDraft
        {
            ItemCount = outline.limit.y,
            CurrentItem = outline.limit.y > 0 ? outline.foc : -1,
            TopItem = outline.delta.y,
            Number = 1,
        });
        if (outline.size.x <= 0 || outline.size.y <= 0) return;
        bool enabled = w.Enabled;
        int width = outline.size.x;
        outline.VisitDrawnRows((y, position, focused, selected, graphCells, text) =>
        {
            SemanticState state = enabled ? SemanticState.Enabled : SemanticState.None;
            if (position == outline.foc) state |= SemanticState.Current;
            if (focused) state |= SemanticState.Focused;
            if (selected) state |= SemanticState.Selected;
            w.AddPart(SemanticRole.ListRow, 0, y, width, 1, CellTreatment.GlyphOnly, state, position, plainText: text);
            if (graphCells > 0)
                w.AddPart(SemanticRole.TreeGraph, 0, y, graphCells, 1, CellTreatment.GlyphOnly, state, position);
        });
    }

    // A help topic is grid-exact text on a document surface; every visible cross-reference is a HelpLink part on
    // exactly the cells its Draw recolours (THelpViewer.VisitDrawnLinks).
    private static void HelpViewer(TView view, SemanticNodeWriter w)
    {
        var help = (THelpViewer)view;
        w.Role = SemanticRole.HelpText;
        // A page with colors of its own (THelpColors) is its cells.
        CellTreatment treatment = help.HasOwnColors ? CellTreatment.Keep : CellTreatment.GlyphOnly;
        w.Treatment = treatment;
        w.SetContent(new SemanticContentDraft { CurrentItem = help.selected, TopItem = help.delta.y });
        bool enabled = w.Enabled;
        bool focused = (help.state & Views.sfFocused) != 0;
        help.VisitDrawnLinks((y, x, width, number, isSelected) =>
        {
            SemanticState state = enabled ? SemanticState.Enabled : SemanticState.None;
            if (isSelected) state |= SemanticState.Current | (focused ? SemanticState.Focused : SemanticState.None);
            w.AddPart(SemanticRole.HelpLink, x, y, width, 1, treatment, state, number);
        });
    }

    // TEditor and TFileEditor: the text of an editor window, as the code editor describes its own, without syntax colours.
    private static void Editor(TView view, SemanticNodeWriter w)
    {
        var editor = (TEditor)view;
        w.Role = SemanticRole.CodeText;
        w.Treatment = CellTreatment.GlyphOnly;
        w.SetContent(new SemanticContentDraft
        {
            Number = view.GetColor(0x0201), TopItem = editor.delta.y, CurrentItem = editor.curPos.y,
        });
        editor.VisitDrawnSelection(w, static (writer, y, x, width) =>
            writer.AddPart(SemanticRole.TextSelection, x, y, width, 1, CellTreatment.GlyphOnly));
    }

    // A memo is grid-exact text in two colours. Its selection is the cells TEditor.FormatLine colours as
    // selected, so tabs, wide clusters and horizontal scrolling need no geometry of their own. Number is the two
    // attributes Draw uses (selected << 8 | normal): they follow the window and application palettes (0x2F30 in a
    // dialog, 0x2F70 in a cyan window).
    private static void Memo(TView view, SemanticNodeWriter w)
    {
        w.Role = SemanticRole.Memo;
        w.Treatment = CellTreatment.GlyphOnly;
        w.SetContent(new SemanticContentDraft { Number = view.GetColor(0x0201) });
        ((TMemo)view).VisitDrawnSelection(w, static (writer, y, x, width) =>
            writer.AddPart(SemanticRole.TextSelection, x, y, width, 1, CellTreatment.GlyphOnly));
    }

    // ── Menus and status line ──────────────────────────────────────────────

    private static void Menu(TView view, SemanticNodeWriter w)
    {
        var menu = (TMenuView)view;
        w.Role = view is TMenuBar ? SemanticRole.MenuBar : SemanticRole.Menu;
        w.Treatment = CellTreatment.Replace;
        int index = 0;
        for (TMenuItem? p = menu.Menu?.Items; p != null; p = p.Next, index++)
        {
            TRect r = menu.GetItemRect(p);
            int width = r.b.x - r.a.x, height = r.b.y - r.a.y;
            if (width <= 0 || height <= 0) continue;
            if (string.IsNullOrEmpty(p.Name))
            {
                w.AddPart(SemanticRole.MenuSeparator, r.a.x, r.a.y, width, height, CellTreatment.Replace, index: index);
                continue;
            }
            SemanticState state = SemanticState.None;
            if (w.Enabled && !p.Disabled) state |= SemanticState.Enabled;
            if (ReferenceEquals(p, menu.Current)) state |= SemanticState.Current;
            if (p.Command == 0) state |= SemanticState.HasSubmenu;
            w.AddPart(SemanticRole.MenuItem, r.a.x, r.a.y, width, height, CellTreatment.Replace, state, index,
                markedText: p.Name, detail: p.Param, command: p.Command);
        }
    }

    private static void StatusLine(TView view, SemanticNodeWriter w)
    {
        var line = (TStatusLine)view;
        w.Role = SemanticRole.StatusLine;
        w.Treatment = CellTreatment.Replace;
        int width = line.size.x;
        if (width <= 0 || line.size.y <= 0) return;
        // The item spans StatusItemAtLocal walks; the part rectangle is clipped to the view later.
        TStatusItem? t = line.Items;
        int i = 0, index = 0, shown = 0;
        while (TStatusLine.NextItemSpan(ref t, ref i, out TStatusItem item, out int start, out int end) && start < width)
        {
            shown = end;
            if (end > width) continue; // Draw leaves out an item that does not fit whole
            SemanticState state = w.Enabled && TView.CommandEnabled(item.Command) ? SemanticState.Enabled : SemanticState.None;
            w.AddPart(SemanticRole.StatusItem, start, 0, end - start, 1, CellTreatment.Replace, state, index++,
                markedText: item.Text, command: item.Command);
        }
        // Draw's hint for the current help context, two cells (its separator) after the items.
        if (shown < width - 2 && line.CurrentHint is { Length: > 0 } hint)
            w.AddPart(SemanticRole.Label, shown + 2, 0, width - shown - 2, 1, CellTreatment.Replace, plainText: hint);
    }
}
