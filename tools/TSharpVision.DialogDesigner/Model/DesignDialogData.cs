namespace TSharpVision.DialogDesigner.Model;

/// <summary>A dialog resource: <c>resource dialog "key" { … }</c>.</summary>
public sealed class DesignDialogData : DesignResource
{
    public override DesignResourceKind Kind => DesignResourceKind.Dialog;

    /// <summary>Alias of <see cref="DesignResource.Key"/> (the dialog's resource name).</summary>
    public string Name
    {
        get => Key;
        set => Key = value;
    }

    /// <summary>Dialog bounds in desktop coordinates (<c>bounds (…);</c>).</summary>
    public DesignRect Bounds { get; set; } = new DesignRect();

    /// <summary>Window title (<c>title "…";</c>); <c>null</c> when the field is absent.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Palette name (<c>palette wpGrayDialog;</c>); <c>null</c> when absent.</summary>
    public string Palette { get; set; }

    /// <summary>Help context identifier or number (<c>help hcX;</c>); <c>null</c> when absent.</summary>
    public string Help { get; set; }

    /// <summary>Explicit TView options (<c>options N;</c>); <c>null</c> keeps the TDialog default.</summary>
    public int? Options { get; set; }

    /// <summary>Controls in insertion order, which is also the tab order and the z-order.</summary>
    public List<DesignControlData> Controls { get; set; } = new();

    /// <summary>Width of the dialog, frame included (control coordinates run from 0 to this).</summary>
    public int Width => Math.Max(0, Bounds.Right - Bounds.Left);

    /// <summary>Height of the dialog, frame included.</summary>
    public int Height => Math.Max(0, Bounds.Bottom - Bounds.Top);

    /// <summary>Finds a control by its internal id.</summary>
    public DesignControlData FindControl(string id)
        => id == null ? null : Controls.FirstOrDefault(c => c.Id == id);

    /// <summary>Finds a control by its source name (<c>id=</c>).</summary>
    public DesignControlData FindControlByName(string name)
        => string.IsNullOrEmpty(name) ? null
           : Controls.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.Ordinal));

    /// <summary>Renumbers <see cref="DesignControlData.TabOrder"/> from the list order.</summary>
    public void RenumberTabOrder()
    {
        for (int i = 0; i < Controls.Count; i++)
            Controls[i].TabOrder = i;
    }

    public override DesignResource Clone()
    {
        var copy = new DesignDialogData
        {
            Id = Id, Key = Key, Origin = Origin,
            Bounds = Bounds.Clone(), Title = Title, Palette = Palette, Help = Help, Options = Options,
        };
        copy.Controls = Controls.Select(c => c.Clone()).ToList();
        return copy;
    }

    /// <summary>A new, empty 60×18 dialog with the given key.</summary>
    public static DesignDialogData CreateDefault(string key) => new()
    {
        Key     = key,
        Bounds  = new DesignRect(0, 0, 60, 18),
        Title   = "Dialog",
        Palette = null,
    };
}
