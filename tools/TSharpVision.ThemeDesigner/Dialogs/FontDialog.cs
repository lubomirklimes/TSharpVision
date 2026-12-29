using TSharpVision.Constants;
using TSharpVision.Drivers.SDL.Themes;
using TSharpVision.ThemeDesigner.Editing;
using TSharpVision.ThemeDesigner.HelpSystem;
using Tv = TSharpVision.Constants.Views;

namespace TSharpVision.ThemeDesigner.Dialogs;

/// <summary>
/// Edits the ordered references of one font key, a row per reference. OK sets them through the document, which asks
/// the driver's loader; on an error the dialog stays with what was typed and nothing has changed. An OK without a
/// change leaves an inherited value inherited: <c>Make own</c> is the explicit way to copy it into this theme.
/// <c>Import into theme</c> puts a font file's reference into the focused row; the file is copied by Save.
/// </summary>
internal sealed class FontDialog : TDialog
{
    public const int SlotCount = 8; // schema v1's longest list

    private const int DialogWidth = 76;
    private const int ReferenceCapacity = 256; // a path may have 200 characters

    private readonly StyledThemeProperty _property;
    private readonly Func<IReadOnlyList<string>, string?> _apply;
    private readonly Func<string, string> _import;
    private readonly ImportFolder _folder;
    private readonly string? _themeFolder;
    private readonly bool _hasOwnUiFont;
    private readonly string[] _original;
    private int _slot;
    private bool _makeOwn;

    /// <param name="property">The font key as it is.</param>
    /// <param name="help">Its wording.</param>
    /// <param name="hasOwnUiFont">True when the theme sets <c>typography.uiFont</c> itself (the semibold key needs it).</param>
    /// <param name="apply">Sets the references; returns why not, or null.</param>
    /// <param name="import">Stages a font file; returns its reference, or throws why not.</param>
    /// <param name="folder">Where the import dialog starts.</param>
    /// <param name="themeFolder">The theme's own folder, or null before it has one.</param>
    public FontDialog(StyledThemeProperty property, PropertyHelp help, bool hasOwnUiFont,
        Func<IReadOnlyList<string>, string?> apply, Func<string, string> import, ImportFolder folder, string? themeFolder)
        : base(new TRect(0, 0, DialogWidth, 21), help.Label)
    {
        options |= Tv.ofCentered;
        helpCtx = HelpTopics.FontList;
        _property = property;
        _apply = apply;
        _import = import;
        _folder = folder;
        _themeFolder = themeFolder;
        _hasOwnUiFont = hasOwnUiFont;
        _original = property.Value is { } value ? [.. value.Fonts] : [];

        bool semibold = IsSemibold(property);
        string state = property.IsOverridden ? "This theme's own value."
            : semibold && !hasOwnUiFont ? "Set this theme's own UI font first; the semibold face needs it."
            : property.Value != null ? "Inherited. Change it, or Make own to copy it into this theme."
            : $"{help.WhenUnset}. Type a reference to override it.";
        Insert(new TStaticText(new TRect(3, 2, DialogWidth - 3, 3), state));
        Insert(new TStaticText(new TRect(3, 3, DialogWidth - 3, 4), "In order, the first installed font is used:"));

        Slots = new TInputLine[SlotCount];
        for (int i = 0; i < SlotCount; i++)
        {
            int slot = i;
            var input = new Slot(new TRect(7, 4 + i, DialogWidth - 4, 5 + i), () => _slot = slot);
            input.SetData(i < _original.Length ? _original[i] : "");
            Slots[i] = input;
            Insert(new TStaticText(new TRect(3, 4 + i, 6, 5 + i), $"{i + 1}."));
            Insert(input);
        }
        Insert(new TStaticText(new TRect(3, 13, DialogWidth - 3, 15),
            "system:file.ttf is an installed font. Any other row is a file in the theme's folder. Import into theme copies one there on Save."));

        Insert(new TButton(new TRect(3, 15, 17, 17), "Move ~u~p", Cmd.MoveUp, ButtonConstants.bfNormal));
        Insert(new TButton(new TRect(18, 15, 34, 17), "Move ~d~own", Cmd.MoveDown, ButtonConstants.bfNormal));
        if (!semibold) Insert(new TButton(new TRect(35, 15, 51, 17), "Use c~e~ll", Cmd.CellFont, ButtonConstants.bfNormal));
        if (!semibold || hasOwnUiFont)
            Insert(new TButton(new TRect(52, 15, 73, 17), "~I~mport into theme", Cmd.ImportFont, ButtonConstants.bfNormal));
        if (!property.IsOverridden && _original.Length > 0 && (!semibold || hasOwnUiFont))
            Insert(new TButton(new TRect(3, 18, 18, 20), "~M~ake own", Cmd.MakeOwn, ButtonConstants.bfNormal));
        Insert(new TButton(new TRect(DialogWidth - 32, 18, DialogWidth - 18, 20), "~O~K", Tv.cmOK, ButtonConstants.bfDefault));
        Insert(new TButton(new TRect(DialogWidth - 17, 18, DialogWidth - 3, 20), "~C~ancel", Tv.cmCancel, ButtonConstants.bfNormal));
        Slots[0].Select();
    }

    public TInputLine[] Slots { get; }

    /// <summary>True when OK set a value.</summary>
    public bool Applied { get; private set; }

    public override void HandleEvent(ref TEvent @event)
    {
        if (@event.What == Events.evCommand)
        {
            switch (@event.message.command)
            {
                case Cmd.MoveUp:
                    Move(-1);
                    ClearEvent(ref @event);
                    return;
                case Cmd.MoveDown:
                    Move(1);
                    ClearEvent(ref @event);
                    return;
                case Cmd.CellFont:
                    for (int i = 0; i < SlotCount; i++) Slots[i].SetData(i == 0 ? "cell" : "");
                    Slots[0].Focus();
                    ClearEvent(ref @event);
                    return;
                case Cmd.ImportFont:
                    ClearEvent(ref @event); // first: the file dialog runs a loop of its own
                    Import();
                    return;
                case Cmd.MakeOwn:
                    _makeOwn = true;
                    PutEvent(Events.evCommand, Tv.cmOK, null);
                    ClearEvent(ref @event);
                    return;
            }
        }
        base.HandleEvent(ref @event);
    }

    public override bool Valid(ushort command)
    {
        if (command != Tv.cmOK) return base.Valid(command);
        bool makeOwn = _makeOwn;
        _makeOwn = false;

        // An empty row is an unused row. Nothing else is trimmed.
        string[] entered = Slots.Select(s => s.Data).Where(text => text.Length > 0).ToArray();
        if (!makeOwn && entered.SequenceEqual(_original)) return true;

        string? error;
        if (IsSemibold(_property) && !_hasOwnUiFont) error = "Set this theme's own UI font first.";
        else if (entered.Length == 0)
            error = _property.IsOverridden
                ? "Enter a font, or cancel and press F4 to inherit."
                : "Enter a font, or cancel to keep the inherited one.";
        else error = _apply(entered);

        if (error == null)
        {
            Applied = true;
            return true;
        }
        Report(error);
        return false;
    }

    private static bool IsSemibold(StyledThemeProperty property) => property.Key == ThemeProperties.SemiboldKey;

    // The imported font takes the focused row's place in the order and moves the others down.
    private void Import()
    {
        if (owner is not { } host) return;
        int row = _slot;
        string[] rows = Slots.Select(s => s.Data).ToArray();
        List<string> fonts = rows.Where(text => text.Length > 0).ToList();
        // An untouched inherited list becomes this theme's own: its files are in the parent's folder, so only the
        // installed fonts stay as fallbacks. "cell" cannot be in a list.
        if (!_property.IsOverridden && fonts.SequenceEqual(_original))
            fonts.RemoveAll(font => !font.StartsWith("system:", StringComparison.Ordinal));
        fonts.RemoveAll(font => font == "cell");
        if (fonts.Count >= SlotCount)
        {
            Report($"All {SlotCount} rows are used. Empty one first.");
            return;
        }
        if (FontPicker.Pick(host, _folder.Start(_themeFolder)) is not { } file) return;

        string reference;
        try { reference = _import(file); }
        catch (StyledThemeDocumentException ex)
        {
            Report(string.Join("\n", ex.Errors));
            return;
        }
        _folder.Used(file);
        int at = fonts.IndexOf(reference);
        if (at < 0)
        {
            at = Math.Min(rows.Take(row).Count(text => text.Length > 0), fonts.Count);
            fonts.Insert(at, reference);
        }
        for (int i = 0; i < SlotCount; i++)
        {
            Slots[i].SetData(i < fonts.Count ? fonts[i] : "");
            Slots[i].DrawView();
        }
        Slots[at].Focus();
        _slot = at;
    }

    private void Report(string message)
    {
        if (owner != null) MsgBox.MessageBox(owner, message, (ushort)(MsgBox.mfError | MsgBox.mfOKButton));
    }

    private void Move(int step)
    {
        int from = _slot, to = from + step;
        if (to < 0 || to >= SlotCount)
        {
            Slots[from].Focus();
            return;
        }
        string above = Slots[to].Data;
        Slots[to].SetData(Slots[from].Data);
        Slots[from].SetData(above);
        Slots[from].DrawView();
        Slots[to].DrawView();
        Slots[to].Focus();
        _slot = to;
    }

    // Reports which row had the focus last, for the two move buttons.
    private sealed class Slot(TRect bounds, Action focused) : TInputLine(bounds, ReferenceCapacity)
    {
        public override void SetState(ushort aState, bool enable)
        {
            base.SetState(aState, enable);
            if (enable && (aState & Tv.sfFocused) != 0) focused();
        }
    }
}
