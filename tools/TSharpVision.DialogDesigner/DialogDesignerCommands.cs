namespace TSharpVision.DialogDesigner;

/// <summary>
/// Command numbers of the designer. They lie in 500–599, clear of the built-in
/// TSharpVision commands, and are all enabled or disabled by <see cref="CommandStates"/>.
/// </summary>
internal static class Cmd
{
    // File
    internal const ushort NewDocument        = 500;
    internal const ushort Open               = 501;
    internal const ushort ImportSvd          = 502;
    internal const ushort Save               = 503;
    internal const ushort SaveAs             = 504;
    internal const ushort Reload             = 505;
    internal const ushort CloseDocument      = 506;
    internal const ushort ChangeDir          = 507;

    // Edit
    internal const ushort Undo               = 510;
    internal const ushort Redo               = 511;
    internal const ushort EditSelected       = 512;
    internal const ushort DialogParameters   = 513;
    internal const ushort SelectAll          = 514;
    internal const ushort DeleteSelected     = 515;
    internal const ushort CopySelected       = 516;
    internal const ushort SelectNext         = 517;
    internal const ushort SelectPrevious     = 518;
    internal const ushort Constants          = 519;

    // Add
    internal const ushort AddStaticText      = 520;
    internal const ushort AddInputLine       = 521;
    internal const ushort AddInputLongint    = 522;
    internal const ushort AddButton          = 523;
    internal const ushort AddCheckBoxes      = 524;
    internal const ushort AddMultiCheckBoxes = 525;
    internal const ushort AddRadioButtons    = 526;
    internal const ushort AddListBox         = 527;
    internal const ushort AddMemo            = 528;
    internal const ushort AddHScrollBar      = 529;
    internal const ushort AddVScrollBar      = 530;
    internal const ushort AddLabel           = 531;

    // Resource
    internal const ushort NewDialog          = 532;
    internal const ushort NewMenu            = 533;
    internal const ushort NewStatusLine      = 534;
    internal const ushort NewStringTable     = 535;
    internal const ushort OpenResource       = 536;
    internal const ushort RenameResource     = 537;
    internal const ushort DuplicateResource  = 538;
    internal const ushort DeleteResource     = 539;

    // Operations
    internal const ushort Try                = 540;
    internal const ushort Order              = 541;
    internal const ushort CompileResources   = 542;
    internal const ushort CheckDocument      = 543;
    internal const ushort ViewSource         = 544;
    internal const ushort NewResource        = 545;
    internal const ushort GenerateCSharp     = 546;

    // Options
    internal const ushort Backups            = 550;
    internal const ushort ConstantNumbering  = 551;

    // Window
    internal const ushort ResourceExplorer   = 555;
    internal const ushort ShowToolPalette    = 556;
    internal const ushort DesignWindow       = 557;

    // Help
    internal const ushort HelpKeys           = 560;
    internal const ushort About              = 563;
}
