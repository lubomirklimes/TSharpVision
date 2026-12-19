namespace TSharpVision.DialogDesigner.Model;

/// <summary>Kinds of resources a <c>.trc</c> script can contain.</summary>
public enum DesignResourceKind
{
    Dialog,
    Menu,
    StatusBar,
    Strings,
}

/// <summary>
/// Identity of a parsed source statement. Model elements that came from the source
/// keep the reference (clones share it), so the writer can find the original text of
/// an element even in undo snapshots. New elements have no reference.
/// </summary>
public sealed class SourceRef
{
}

/// <summary>Base of every resource in a <see cref="DesignDocument"/>.</summary>
public abstract class DesignResource
{
    /// <summary>Stable internal identity (selection, undo, windows); never written to source.</summary>
    public string Id { get; set; } = NewId();

    /// <summary>The resource key, unique in the document (<c>resource dialog "key"</c>).</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>Source statement this resource was read from; <c>null</c> for a new resource.</summary>
    public SourceRef Origin { get; set; }

    public abstract DesignResourceKind Kind { get; }

    /// <summary>Deep copy keeping <see cref="Id"/> and <see cref="Origin"/>.</summary>
    public abstract DesignResource Clone();

    /// <summary>Short lowercase name of the kind as written in source.</summary>
    public static string KindKeyword(DesignResourceKind kind) => kind switch
    {
        DesignResourceKind.Dialog    => "dialog",
        DesignResourceKind.Menu      => "menu",
        DesignResourceKind.StatusBar => "statusbar",
        _                            => "strings",
    };

    /// <summary>User-facing name of the kind.</summary>
    public static string KindDisplayName(DesignResourceKind kind) => kind switch
    {
        DesignResourceKind.Dialog    => "Dialog",
        DesignResourceKind.Menu      => "Menu",
        DesignResourceKind.StatusBar => "Status line",
        _                            => "Strings",
    };

    internal static string NewId() => Guid.NewGuid().ToString("N")[..8];
}

/// <summary>A <c>const NAME = VALUE;</c> declaration.</summary>
public sealed class DesignConstItem
{
    public string    Name   { get; set; }
    public int       Value  { get; set; }
    public SourceRef Origin { get; set; }

    // A .trc constant has no category; the designer derives it from the script alone
    // (Editing.ConstantReferences.Classify), so it is the same before and after reopening.

    public DesignConstItem Clone() => new() { Name = Name, Value = Value, Origin = Origin };
}
