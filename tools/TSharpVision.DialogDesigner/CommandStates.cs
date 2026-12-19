namespace TSharpVision.DialogDesigner;

/// <summary>What the designer shows right now, as far as command availability depends on it.</summary>
internal readonly record struct DesignerState
{
    /// <summary>The document was loaded from or saved to a file.</summary>
    public bool HasFile { get; init; }
    public bool CanUndo { get; init; }
    public bool CanRedo { get; init; }

    /// <summary>A design window is open.</summary>
    public bool DesignOpen { get; init; }

    /// <summary>The design window is the active window.</summary>
    public bool DesignActive { get; init; }

    /// <summary>Number of controls in the dialog being designed.</summary>
    public int ControlCount { get; init; }

    /// <summary>At least one control is selected.</summary>
    public bool HasSelection { get; init; }

    /// <summary>The active window has something "Edit selected" can open (control, entry, resource).</summary>
    public bool HasEditTarget { get; init; }

    /// <summary>A resource is selected in the explorer.</summary>
    public bool ExplorerSelection { get; init; }

    /// <summary>There is a resource "Try" can run (active design or list window, or explorer selection).</summary>
    public bool HasTryTarget { get; init; }
}

/// <summary>Decides which designer commands are available in a <see cref="DesignerState"/>.</summary>
internal static class CommandStates
{
    /// <summary>Commands that are always available.</summary>
    public static readonly ushort[] AlwaysEnabled =
    {
        Cmd.NewDocument, Cmd.Open, Cmd.ImportSvd, Cmd.Save, Cmd.SaveAs, Cmd.CloseDocument, Cmd.ChangeDir,
        Cmd.Constants, Cmd.NewResource, Cmd.NewDialog, Cmd.NewMenu, Cmd.NewStatusLine, Cmd.NewStringTable,
        Cmd.CompileResources, Cmd.CheckDocument, Cmd.ViewSource, Cmd.GenerateCSharp, Cmd.Backups, Cmd.ConstantNumbering,
        Cmd.ResourceExplorer, Cmd.ShowToolPalette, Cmd.HelpKeys, Cmd.About,
    };

    /// <summary>The availability of every state-dependent command.</summary>
    public static IReadOnlyDictionary<ushort, bool> Compute(DesignerState s)
    {
        var map = new Dictionary<ushort, bool>
        {
            [Cmd.Reload]            = s.HasFile,
            [Cmd.Undo]              = s.CanUndo,
            [Cmd.Redo]              = s.CanRedo,
            [Cmd.EditSelected]      = s.HasEditTarget,
            [Cmd.DialogParameters]  = s.DesignOpen,
            [Cmd.SelectAll]         = s.DesignOpen && s.ControlCount > 0,
            [Cmd.DeleteSelected]    = s.DesignOpen && s.HasSelection,
            [Cmd.CopySelected]      = s.DesignOpen && s.HasSelection,
            [Cmd.SelectNext]        = s.DesignOpen && s.ControlCount > 0,
            [Cmd.SelectPrevious]    = s.DesignOpen && s.ControlCount > 0,
            [Cmd.OpenResource]      = s.ExplorerSelection,
            [Cmd.RenameResource]    = s.ExplorerSelection,
            [Cmd.DuplicateResource] = s.ExplorerSelection,
            [Cmd.DeleteResource]    = s.ExplorerSelection,
            [Cmd.Try]               = s.HasTryTarget,
            [Cmd.Order]             = s.DesignOpen && s.ControlCount > 1,
            [Cmd.DesignWindow]      = s.DesignOpen || s.ExplorerSelection,
        };
        for (ushort c = Cmd.AddStaticText; c <= Cmd.AddLabel; c++)
            map[c] = s.DesignOpen;
        foreach (ushort c in AlwaysEnabled)
            map[c] = true;
        return map;
    }
}
