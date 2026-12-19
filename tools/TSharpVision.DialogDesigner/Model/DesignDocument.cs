namespace TSharpVision.DialogDesigner.Model;

/// <summary>
/// The editable model of one <c>.trc</c> resource script: constants and resources in
/// source order. Produced from the source by <see cref="Document.TrcModelMapper"/> and
/// written back by <see cref="Document.TrcSourceWriter"/>.
/// </summary>
public sealed class DesignDocument
{
    /// <summary><c>const NAME = VALUE;</c> declarations, in source order.</summary>
    public List<DesignConstItem> Constants { get; set; } = new();

    /// <summary>Resources in source order.</summary>
    public List<DesignResource> Resources { get; set; } = new();

    /// <summary>All dialog resources, in source order.</summary>
    public IEnumerable<DesignDialogData> Dialogs => Resources.OfType<DesignDialogData>();

    /// <summary>
    /// The first dialog resource (the one a new document is created with), or <c>null</c>.
    /// Setting it replaces the first dialog, or adds the dialog when the document has none.
    /// </summary>
    public DesignDialogData Dialog
    {
        get => Dialogs.FirstOrDefault();
        set
        {
            int index = Resources.FindIndex(r => r is DesignDialogData);
            if (index >= 0) Resources[index] = value;
            else Resources.Add(value);
        }
    }

    /// <summary>Finds a resource by its stable internal id.</summary>
    public DesignResource FindResource(string id)
        => id == null ? null : Resources.FirstOrDefault(r => r.Id == id);

    /// <summary>Finds a resource by its key (ordinal comparison, as the compiler does).</summary>
    public DesignResource FindResourceByKey(string key)
        => Resources.FirstOrDefault(r => string.Equals(r.Key, key, StringComparison.Ordinal));

    /// <summary>Deep copy that keeps internal ids and source references (used by undo/redo).</summary>
    public DesignDocument Clone() => new()
    {
        Constants = Constants.Select(c => c.Clone()).ToList(),
        Resources = Resources.Select(r => r.Clone()).ToList(),
    };

    /// <summary>
    /// Creates a new document holding one empty dialog, the state the designer starts with.
    /// </summary>
    public static DesignDocument CreateDefault()
    {
        var doc = new DesignDocument();
        doc.Resources.Add(DesignDialogData.CreateDefault("MainDialog"));
        return doc;
    }
}
