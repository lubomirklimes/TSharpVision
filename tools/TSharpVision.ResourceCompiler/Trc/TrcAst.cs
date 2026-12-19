// TSharpVision Resource Compiler
// AST node types for the .trc grammar.
// AST node types for .trc source files.
namespace TSharpVision.ResourceCompiler;

// ── Top-level file ────────────────────────────────────────────────────────────

/// <summary>Root of the .trc AST. Contains const directives and resources.</summary>
public sealed class TrcFile
{
    public List<ConstDirective>  Consts    { get; } = new();
    public List<ResourceDecl>    Resources { get; } = new();
}

// ── Const directive ───────────────────────────────────────────────────────────

/// <summary>
/// <c>const NAME = VALUE;</c>
/// </summary>
public sealed class ConstDirective
{
    public string Name  { get; set; } = string.Empty;
    public int    Value { get; set; }
    public int    Line  { get; set; }
    public int    Column { get; set; }

    /// <summary>Source location; null for nodes not produced by the parser.</summary>
    public StatementSyntax? Syntax { get; set; }
}

// ── Source locations ──────────────────────────────────────────────────────────

/// <summary>
/// Source offsets of one parsed statement (a const, a resource, a field, a control,
/// a menu entry, a status range or item, a string entry). Offsets index the source
/// string the lexer was given. Used by tools that edit .trc text without
/// reformatting it; the compiler itself ignores them.
/// </summary>
public sealed class StatementSyntax
{
    /// <summary>Offset of the statement's first token.</summary>
    public int Start { get; set; }

    /// <summary>Offset just past the statement's last token (<c>;</c> or <c>}</c>).</summary>
    public int End { get; set; }

    /// <summary>Span of the title or key string literal; -1 when absent.</summary>
    public int TitleStart { get; set; } = -1;
    public int TitleEnd   { get; set; } = -1;

    /// <summary>For block statements: offset just past <c>{</c>; -1 otherwise.</summary>
    public int BodyStart { get; set; } = -1;

    /// <summary>For block statements: offset of the closing <c>}</c>; -1 otherwise.</summary>
    public int BodyEnd { get; set; } = -1;

    /// <summary>Attributes in source order (<c>name=value</c>, flags, or a positional value with an empty name).</summary>
    public List<AttributeSyntax> Attributes { get; } = new();
}

/// <summary>Source span of one attribute of a statement.</summary>
public sealed class AttributeSyntax
{
    /// <summary>Attribute name (<c>bounds</c>, <c>command</c>, <c>default</c> …); empty for a positional value.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Offset of the attribute's first token.</summary>
    public int Start { get; set; }

    /// <summary>Offset just past the attribute's last token.</summary>
    public int End { get; set; }
}

/// <summary>
/// A header field statement inside a resource body (<c>bounds (…);</c>, <c>title "…";</c>,
/// <c>palette …;</c>, <c>help …;</c>, <c>options …;</c>), recorded with its source location.
/// </summary>
public sealed class FieldDecl
{
    public string          Name   { get; set; } = string.Empty;
    public StatementSyntax Syntax { get; set; } = new();
}

// ── Resource declaration ──────────────────────────────────────────────────────

/// <summary>
/// <c>resource dialog|menu|statusbar|strings "key" { … }</c>
/// </summary>
public sealed class ResourceDecl
{
    public ResourceKind    Kind       { get; set; }
    public string          Key        { get; set; } = string.Empty;
    public int             Line       { get; set; }
    public int             Column     { get; set; }
    public DialogBody?     Dialog     { get; set; }   // non-null when Kind==Dialog
    public MenuBody?       Menu       { get; set; }   // non-null when Kind==Menu
    public StatusBarBody?  StatusBar  { get; set; }   // non-null when Kind==StatusBar
    public StringsBody?    Strings    { get; set; }   // non-null when Kind==Strings

    /// <summary>Source location (title span = key string, body span = braces); null when not parsed.</summary>
    public StatementSyntax? Syntax    { get; set; }
}

public enum ResourceKind { Dialog, Menu, StatusBar, Strings }

// ── Dialog body ───────────────────────────────────────────────────────────────

public sealed class DialogBody
{
    public BoundsNode?    Bounds  { get; set; }  // null → error in builder
    public string?        Title   { get; set; }  // null → empty
    public string?        Palette { get; set; }  // null → wpGrayDialog implied

    /// <summary>Optional help context identifier or number (<c>help hcX;</c>).</summary>
    public string?        Help    { get; set; }

    /// <summary>Optional explicit <c>options</c> value (<c>options 1234;</c>).</summary>
    public int?           Options { get; set; }

    public List<ControlDecl> Controls { get; } = new();

    /// <summary>Header field statements in source order, with locations.</summary>
    public List<FieldDecl> Fields { get; } = new();
}

// ── Bounds ────────────────────────────────────────────────────────────────────

public sealed class BoundsNode
{
    public int X1 { get; set; }
    public int Y1 { get; set; }
    public int X2 { get; set; }
    public int Y2 { get; set; }
    public int Line   { get; set; }
    public int Column { get; set; }
}

// ── Control declarations ──────────────────────────────────────────────────────

public sealed class ControlDecl
{
    public ControlKind     Kind      { get; set; }
    public string          Title     { get; set; } = string.Empty;

    /// <summary>
    /// False when the optional title string was omitted (allowed for <c>listbox</c>,
    /// <c>memo</c>, <c>scrollbar</c> and <c>inputlong</c>).
    /// </summary>
    public bool            HasTitle  { get; set; } = true;
    public BoundsNode?     Bounds    { get; set; }
    public string?         Command   { get; set; }  // identifier (built-in or user const)
    public bool            IsDefault { get; set; }
    public ValidatorNode?  Validator { get; set; }
    public List<string>?   Items     { get; set; }  // for checkbox/radio/multicheck/listbox

    /// <summary><c>id=NAME</c>: name used by <c>link</c>, <c>hscroll</c> and <c>vscroll</c>.</summary>
    public string?         Id        { get; set; }

    /// <summary><c>help=ID|N</c>: help context identifier or number.</summary>
    public string?         Help      { get; set; }

    /// <summary><c>options=N</c>, <c>eventmask=N</c>, <c>growmode=N</c>, <c>dragmode=N</c>: explicit TView fields.</summary>
    public int?            Options   { get; set; }
    public int?            EventMask { get; set; }
    public int?            GrowMode  { get; set; }
    public int?            DragMode  { get; set; }

    /// <summary><c>disabled</c>: the view starts with <c>sfDisabled</c>.</summary>
    public bool            Disabled  { get; set; }

    /// <summary><c>flags=N</c>: button flags (combined with <c>default</c>) or multicheck flags.</summary>
    public int?            Flags     { get; set; }

    /// <summary><c>maxlen=N</c>: input line maximum length.</summary>
    public int?            MaxLen    { get; set; }

    /// <summary><c>link=NAME</c>: control a label focuses.</summary>
    public string?         Link      { get; set; }

    /// <summary><c>hscroll=NAME</c>, <c>vscroll=NAME</c>: scroll bars of a list box or memo.</summary>
    public string?         HScroll   { get; set; }
    public string?         VScroll   { get; set; }

    /// <summary><c>columns=N</c>: list box column count.</summary>
    public int?            Columns   { get; set; }

    /// <summary><c>range=(MIN, MAX)</c>: scroll bar or input longint range.</summary>
    public RangeNode?      Range     { get; set; }

    /// <summary><c>value=N</c>: initial scroll bar position or cluster value.</summary>
    public long?           Value     { get; set; }

    /// <summary><c>bufsize=N</c>: memo buffer size in characters.</summary>
    public int?            BufSize   { get; set; }

    /// <summary><c>states="…"</c> and <c>selrange=N</c>: multicheck state characters and states per item.</summary>
    public string?         States    { get; set; }
    public int?            SelRange  { get; set; }

    public int             Line      { get; set; }
    public int             Column    { get; set; }

    /// <summary>Source location; null when not produced by the parser.</summary>
    public StatementSyntax? Syntax   { get; set; }
}

/// <summary>A <c>(MIN, MAX)</c> pair.</summary>
public sealed class RangeNode
{
    public long Min { get; set; }
    public long Max { get; set; }
}

public enum ControlKind
{
    Button,
    Static,
    Label,
    Input,
    Checkbox,
    Radio,
    ListBox,
    Memo,
    ScrollBar,
    InputLong,
    MultiCheck,
}

// ── Validator ─────────────────────────────────────────────────────────────────

public abstract class ValidatorNode
{
    public int Line   { get; set; }
    public int Column { get; set; }
}

public sealed class FilterValidatorNode : ValidatorNode
{
    public string ValidChars { get; set; } = string.Empty;
}

public sealed class RangeValidatorNode : ValidatorNode
{
    public long Min { get; set; }
    public long Max { get; set; }
}

public sealed class PictureValidatorNode : ValidatorNode
{
    public string Pic { get; set; } = string.Empty;
}

// ── Menu resource ─────────────────────────────────────────────────────────────

/// <summary>
/// Body of a <c>resource menu "key" { … }</c> declaration.
/// </summary>
public sealed class MenuBody
{
    /// <summary>Optional explicit bounds; defaults to (0,0,80,1) in the builder.</summary>
    public BoundsNode?        Bounds   { get; set; }
    public List<MenuItemDecl> Items    { get; } = new();

    /// <summary>Header field statements (<c>bounds</c>) with locations.</summary>
    public List<FieldDecl>    Fields   { get; } = new();
}

/// <summary>
/// One entry inside a menu or submenu: either an item, a separator, or a nested submenu.
/// </summary>
public sealed class MenuItemDecl
{
    public MenuItemKind      Kind      { get; set; }
    public string?           Title     { get; set; }  // null for separator
    public string?           Command   { get; set; }  // identifier; null for submenu/separator
    public string?           Key       { get; set; }  // key text (e.g. "F3"); null = no key
    public List<MenuItemDecl> Children { get; } = new(); // non-empty only when Kind==Submenu
    public int               Line      { get; set; }
    public int               Column    { get; set; }

    /// <summary>Source location; null when not produced by the parser.</summary>
    public StatementSyntax?  Syntax    { get; set; }
}

public enum MenuItemKind { Item, Separator, Submenu }

// ── StatusBar resource ────────────────────────────────────────────────────────

/// <summary>
/// Body of a <c>resource statusbar "key" { … }</c> declaration.
/// </summary>
public sealed class StatusBarBody
{
    /// <summary>Optional explicit bounds; defaults to (0,24,80,25) in the builder.</summary>
    public BoundsNode?          Bounds { get; set; }
    public List<StatusRangeDecl> Ranges { get; } = new();

    /// <summary>Header field statements (<c>bounds</c>) with locations.</summary>
    public List<FieldDecl>      Fields { get; } = new();
}

/// <summary>
/// A single <c>range MIN MAX { … }</c> block inside a statusbar resource.
/// </summary>
public sealed class StatusRangeDecl
{
    public int                   Min   { get; set; }
    public int                   Max   { get; set; }
    public List<StatusItemDecl>  Items { get; } = new();
    public int                   Line   { get; set; }
    public int                   Column { get; set; }

    /// <summary>Source location; null when not produced by the parser.</summary>
    public StatementSyntax?      Syntax { get; set; }
}

/// <summary>
/// One status item: <c>item "text" command=ID key="F1";</c>
/// </summary>
public sealed class StatusItemDecl
{
    public string  Text    { get; set; } = string.Empty;
    public string? Command { get; set; }  // identifier
    public string? Key     { get; set; }  // key text; null = kbNoKey
    public int     Line    { get; set; }
    public int     Column  { get; set; }

    /// <summary>Source location; null when not produced by the parser.</summary>
    public StatementSyntax? Syntax { get; set; }
}

// ── String table resource ─────────────────────────────────────────────────

/// <summary>
/// Body of a <c>resource strings "key" { … }</c> declaration.
/// </summary>
public sealed class StringsBody
{
    public List<StringEntryDecl> Entries { get; } = new();
}

/// <summary>
/// One string entry: <c>Identifier = "value";</c> or <c>"key" = "value";</c>.
/// </summary>
public sealed class StringEntryDecl
{
    public string Key { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public int Line { get; set; }
    public int Column { get; set; }

    /// <summary>Source location; null when not produced by the parser.</summary>
    public StatementSyntax? Syntax { get; set; }
}

