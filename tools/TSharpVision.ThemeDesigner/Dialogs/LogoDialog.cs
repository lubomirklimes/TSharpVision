using TSharpVision.Drivers.SDL.Themes;
using TSharpVision.ThemeDesigner.HelpSystem;
using Tv = TSharpVision.Constants.Views;

namespace TSharpVision.ThemeDesigner.Dialogs;

/// <summary>
/// Sets the theme's own logo file. The row starts with the theme's own path only: a parent's path is a file of the
/// parent's folder, so it is shown and never copied. <c>Import into theme</c> stages a PNG and fills the row; Save
/// copies it. OK sets it through the document, which asks the driver's loader.
/// </summary>
internal sealed class LogoDialog : TDialog
{
    private const int DialogWidth = 70;
    private const int PathCapacity = 256; // a path may have 200 characters

    private readonly Func<string, string?> _apply;
    private readonly Func<string, string> _import;
    private readonly ImportFolder _folder;
    private readonly string? _themeFolder;
    private readonly string _original;

    /// <param name="property"><c>assets.logo.path</c> as it is.</param>
    /// <param name="parentId">The parent's id.</param>
    /// <param name="apply">Sets the path; returns why not, or null.</param>
    /// <param name="import">Stages an image file; returns its path, or throws why not.</param>
    /// <param name="folder">Where the import dialog starts.</param>
    /// <param name="themeFolder">The theme's own folder, or null before it has one.</param>
    public LogoDialog(StyledThemeProperty property, string parentId, Func<string, string?> apply, Func<string, string> import,
        ImportFolder folder, string? themeFolder)
        : base(new TRect(0, 0, DialogWidth, 15), "Logo")
    {
        options |= Tv.ofCentered;
        helpCtx = HelpTopics.ImportLogo;
        _apply = apply;
        _import = import;
        _folder = folder;
        _themeFolder = themeFolder;
        _original = property.IsOverridden ? property.Value!.AssetPath : "";

        string state = property.IsOverridden ? "This theme's own logo."
            : property.InheritedValue is { } inherited
                ? $"Inherited from {parentId}: {inherited}. It stays in the parent's folder; import a file to replace it."
            : "No logo. Import a PNG to add one.";
        Insert(new TStaticText(new TRect(3, 2, DialogWidth - 3, 4), state));

        PathInput = new TInputLine(new TRect(12, 5, DialogWidth - 3, 6), PathCapacity);
        PathInput.SetData(_original);
        Insert(new TLabel(new TRect(2, 5, 11, 6), "~P~ath", PathInput));
        Insert(PathInput);

        Insert(new TStaticText(new TRect(3, 7, DialogWidth - 3, 11),
            "PNG, 8-bit, not interlaced, at most 1 MiB and 1024 x 1024. The path is inside the theme's folder; "
            + "Import into theme copies a file there on Save. A new logo keeps the placement, size and opacity in use."));

        Insert(new TButton(new TRect(3, 12, 24, 14), "~I~mport into theme", Cmd.ImportLogo, ButtonConstants.bfNormal));
        Insert(new TButton(new TRect(DialogWidth - 32, 12, DialogWidth - 18, 14), "~O~K", Tv.cmOK, ButtonConstants.bfDefault));
        Insert(new TButton(new TRect(DialogWidth - 17, 12, DialogWidth - 3, 14), "~C~ancel", Tv.cmCancel, ButtonConstants.bfNormal));
        PathInput.Select();
    }

    public TInputLine PathInput { get; }

    /// <summary>True when OK set a value.</summary>
    public bool Applied { get; private set; }

    public override void HandleEvent(ref TEvent @event)
    {
        if (@event.What == Constants.Events.evCommand && @event.message.command == Cmd.ImportLogo)
        {
            ClearEvent(ref @event); // first: the file dialog runs a loop of its own
            Import();
            return;
        }
        base.HandleEvent(ref @event);
    }

    public override bool Valid(ushort command)
    {
        if (command != Tv.cmOK) return base.Valid(command);
        string entered = PathInput.Data;
        if (entered == _original) return true;
        string? error = entered.Length == 0 ? "Enter a path, or cancel and press F4 on Logo file to remove this theme's logo." : _apply(entered);
        if (error == null)
        {
            Applied = true;
            return true;
        }
        Report(error);
        return false;
    }

    private void Import()
    {
        if (owner is not { } host || LogoPicker.Pick(host, _folder.Start(_themeFolder)) is not { } file) return;
        try
        {
            PathInput.SetData(_import(file));
            _folder.Used(file);
        }
        catch (StyledThemeDocumentException ex)
        {
            Report(string.Join("\n", ex.Errors));
            return;
        }
        PathInput.DrawView();
        PathInput.Focus();
    }

    private void Report(string message)
    {
        if (owner != null) MsgBox.MessageBox(owner, message, (ushort)(MsgBox.mfError | MsgBox.mfOKButton));
    }
}
