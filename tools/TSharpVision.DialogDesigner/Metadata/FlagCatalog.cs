using System.Globalization;
using TSharpVision.Constants;

namespace TSharpVision.DialogDesigner.Metadata;

/// <summary>The TView bit-mask fields the designer edits with the flags editor.</summary>
public enum FlagGroupId
{
    Options,
    EventMask,
    GrowMode,
    DragMode,
}

/// <summary>One named bit (or named combination of bits) of a <see cref="FlagGroup"/>.</summary>
/// <param name="Name">The TSharpVision constant name (<c>ofSelectable</c>).</param>
/// <param name="Mask">Its value, taken from the TSharpVision constant itself.</param>
/// <param name="Description">A short description for the editor.</param>
public sealed record FlagDescriptor(string Name, int Mask, string Description)
{
    /// <summary>True when the descriptor names more than one bit (<c>ofCentered</c>, <c>gfGrowAll</c> …).</summary>
    public bool IsComposite => System.Numerics.BitOperations.PopCount((uint)Mask) > 1;
}

/// <summary>
/// The recognized flags of one TView field: the bits a user can tick, the named
/// combinations, the numeric width of the field and how values are shown.
/// <para>
/// Every mask comes from the TSharpVision 1.5 constants (<see cref="Views"/>,
/// <see cref="Events"/>), so the catalog cannot drift from the runtime. Bits of the
/// field that no constant names are "unknown": the editor shows and keeps them.
/// </para>
/// </summary>
public sealed class FlagGroup
{
    public FlagGroupId Id { get; }

    /// <summary>Title of the editor ("Options", "Event Mask" …).</summary>
    public string Title { get; }

    /// <summary>The .trc attribute (<c>options</c>, <c>eventmask</c> …).</summary>
    public string Attribute { get; }

    /// <summary>Width of the runtime field in bits: 16 (<c>ushort</c>) or 8 (<c>byte</c>). The field is unsigned.</summary>
    public int Bits { get; }

    /// <summary>Single-bit flags, in bit order: one check box each.</summary>
    public IReadOnlyList<FlagDescriptor> Flags { get; }

    /// <summary>Named combinations of the single bits (shown as hints, never stored separately).</summary>
    public IReadOnlyList<FlagDescriptor> Composites { get; }

    /// <summary>Largest value the field can hold.</summary>
    public int MaxValue => (1 << Bits) - 1;

    /// <summary>All bits named by the catalog.</summary>
    public int KnownMask { get; }

    private FlagGroup(FlagGroupId id, string title, string attribute, int bits,
                      FlagDescriptor[] flags, FlagDescriptor[] composites)
    {
        Id = id;
        Title = title;
        Attribute = attribute;
        Bits = bits;
        Flags = flags;
        Composites = composites;
        KnownMask = flags.Aggregate(0, (m, f) => m | f.Mask);
    }

    /// <summary>True when <paramref name="value"/> fits the unsigned field.</summary>
    public bool InRange(long value) => value >= 0 && value <= MaxValue;

    /// <summary>Bits of <paramref name="value"/> that no flag of the catalog names.</summary>
    public int UnknownBits(int value) => value & ~KnownMask & MaxValue;

    /// <summary>
    /// Checks a value: it must fit the field. Unknown bits are allowed (they are kept);
    /// no combination of the known flags is invalid at run time.
    /// Returns a problem description or null.
    /// </summary>
    public string Validate(long value)
        => InRange(value) ? null : $"must be between 0 and {MaxValue} ({Bits}-bit unsigned)";

    /// <summary>Hexadecimal text with the field's width (<c>0x0005</c>, <c>0x0F</c>).</summary>
    public string Hex(int value) => "0x" + value.ToString(Bits == 16 ? "X4" : "X2", CultureInfo.InvariantCulture);

    /// <summary>
    /// Symbolic form of a value: composites first where all their bits are set, then
    /// single flags, then the unknown bits in hex (<c>ofSelectable | ofCentered | 0x0800</c>).
    /// <c>0</c> is shown as <c>0</c>.
    /// </summary>
    public string Symbolic(int value)
    {
        if (value == 0) return "0";
        var parts = new List<string>();
        int rest = value & KnownMask;
        foreach (var c in Composites)
            if ((rest & c.Mask) == c.Mask)
            {
                parts.Add(c.Name);
                rest &= ~c.Mask;
            }
        foreach (var f in Flags)
            if ((rest & f.Mask) != 0)
                parts.Add(f.Name);
        int unknown = UnknownBits(value);
        if (unknown != 0) parts.Add(Hex(unknown));
        return string.Join(" | ", parts);
    }

    /// <summary>The text a property field shows: <c>ofSelectable | ofFirstClick (0x0005)</c>, or empty when absent.</summary>
    public string Display(int? value)
        => value is not { } v ? string.Empty
           : InRange(v) ? $"{Symbolic(v)} ({Hex(v)})"
           : $"{v} (out of range)";

    // ── The catalog ───────────────────────────────────────────────────────

    public static FlagGroup Options { get; } = new(
        FlagGroupId.Options, "Options", "options", 16,
        new FlagDescriptor[]
        {
            new("ofSelectable",  Views.ofSelectable,  "Can be selected (focused)"),
            new("ofTopSelect",   Views.ofTopSelect,   "Comes to the front when selected"),
            new("ofFirstClick",  Views.ofFirstClick,  "The selecting click is also handled"),
            new("ofFramed",      Views.ofFramed,      "Has a frame drawn by its owner"),
            new("ofPreProcess",  Views.ofPreProcess,  "Sees events before the focused view"),
            new("ofPostProcess", Views.ofPostProcess, "Sees events after the focused view"),
            new("ofBuffered",    Views.ofBuffered,    "Group keeps a cache buffer"),
            new("ofTileable",    Views.ofTileable,    "Takes part in Tile and Cascade"),
            new("ofCenterX",     Views.ofCenterX,     "Centered horizontally when inserted"),
            new("ofCenterY",     Views.ofCenterY,     "Centered vertically when inserted"),
            new("ofValidate",    Views.ofValidate,    "Validated before it loses the focus"),
        },
        new FlagDescriptor[]
        {
            new("ofCentered", Views.ofCentered, "ofCenterX + ofCenterY"),
        });

    public static FlagGroup EventMask { get; } = new(
        FlagGroupId.EventMask, "Event Mask", "eventmask", 16,
        new FlagDescriptor[]
        {
            new("evMouseDown",       Events.evMouseDown,       "Mouse button pressed"),
            new("evMouseUp",         Events.evMouseUp,         "Mouse button released"),
            new("evMouseMove",       Events.evMouseMove,       "Mouse moved"),
            new("evMouseAuto",       Events.evMouseAuto,       "Button held (auto repeat)"),
            new("evKeyDown",         Events.evKeyDown,         "Key pressed"),
            new("evMouseWheel",      Events.evMouseWheel,      "Mouse wheel (opt-in)"),
            new("evModifierChanged", Events.evModifierChanged, "Shift/Ctrl/Alt state changed"),
            new("evKeyUp",           Events.evKeyUp,           "Key released (some drivers)"),
            new("evCommand",         Events.evCommand,         "Commands"),
            new("evBroadcast",       Events.evBroadcast,       "Broadcast messages"),
        },
        new FlagDescriptor[]
        {
            new("evMouse", Events.evMouse, "The four classic mouse events"),
        });

    public static FlagGroup GrowMode { get; } = new(
        FlagGroupId.GrowMode, "Grow Mode", "growmode", 8,
        new FlagDescriptor[]
        {
            new("gfGrowLoX", Views.gfGrowLoX, "Left edge follows the owner's width"),
            new("gfGrowLoY", Views.gfGrowLoY, "Top edge follows the owner's height"),
            new("gfGrowHiX", Views.gfGrowHiX, "Right edge follows the owner's width"),
            new("gfGrowHiY", Views.gfGrowHiY, "Bottom follows the owner's height"),
            new("gfGrowRel", Views.gfGrowRel, "Edges move in proportion"),
            new("gfFixed",   Views.gfFixed,   "Size not limited to the owner's size"),
        },
        new FlagDescriptor[]
        {
            new("gfGrowAll", Views.gfGrowAll, "All four edges"),
        });

    public static FlagGroup DragMode { get; } = new(
        FlagGroupId.DragMode, "Drag Mode", "dragmode", 8,
        new FlagDescriptor[]
        {
            new("dmDragMove", Views.dmDragMove, "Can be moved with the mouse"),
            new("dmDragGrow", Views.dmDragGrow, "Can be resized with the mouse"),
            new("dmLimitLoX", Views.dmLimitLoX, "Left edge kept inside the limits"),
            new("dmLimitLoY", Views.dmLimitLoY, "Top edge kept inside the limits"),
            new("dmLimitHiX", Views.dmLimitHiX, "Right edge kept inside the limits"),
            new("dmLimitHiY", Views.dmLimitHiY, "Bottom edge kept inside the limits"),
        },
        new FlagDescriptor[]
        {
            new("dmLimitAll", Views.dmLimitAll, "All four limits"),
        });

    /// <summary>Every group, in the order the View Fields page shows them.</summary>
    public static IReadOnlyList<FlagGroup> All { get; } = new[] { Options, EventMask, GrowMode, DragMode };

    public static FlagGroup Get(FlagGroupId id) => All.First(g => g.Id == id);
}
