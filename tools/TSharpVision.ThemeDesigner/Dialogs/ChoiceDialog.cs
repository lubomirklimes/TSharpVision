using TSharpVision.Drivers.SDL.Themes;
using TSharpVision.ThemeDesigner.Editing;
using TSharpVision.ThemeDesigner.HelpSystem;
using TSharpVision.ThemeDesigner.Views;
using Tv = TSharpVision.Constants.Views;

namespace TSharpVision.ThemeDesigner.Dialogs;

/// <summary>
/// Picks one of a property's allowed values, with the meaning of each. Moving the highlight changes nothing: only OK,
/// Enter or a double click chooses.
/// </summary>
internal sealed class ChoiceDialog : TDialog
{
    private const int DialogWidth = 72;

    private readonly IReadOnlyList<string> _values;
    private readonly int _initial;

    public ChoiceDialog(StyledThemeProperty property, PropertyHelp help)
        : base(new TRect(0, 0, DialogWidth, property.Choices.Count + 11), help.Label)
    {
        options |= Tv.ofCentered;
        helpCtx = HelpTopics.ForProperty(property.Key);
        _values = property.Choices;
        int count = _values.Count;
        string? current = property.Value?.Choice;
        for (int i = 0; i < count; i++)
            if (_values[i] == current) _initial = i;

        Insert(new TStaticText(new TRect(3, 2, DialogWidth - 3, 4), help.Summary));
        // One row more than the values: the styled list frame must not cut the last.
        var bar = new TScrollBar(new TRect(DialogWidth - 4, 4, DialogWidth - 3, 5 + count));
        Insert(bar);
        List = new RowList(new TRect(3, 4, DialogWidth - 4, 5 + count), bar, i => Row(help, _values[i]), _ => { },
            _ => PutEvent(Constants.Events.evCommand, Tv.cmOK, null));
        Insert(List);

        string inherited = property.InheritedValue?.Choice ?? "-";
        Insert(new TStaticText(new TRect(3, count + 6, DialogWidth - 3, count + 7), $"Now {current}; parent {inherited}"));
        Insert(new TButton(new TRect(DialogWidth - 33, count + 8, DialogWidth - 19, count + 10), "~O~K", Tv.cmOK, ButtonConstants.bfDefault));
        Insert(new TButton(new TRect(DialogWidth - 17, count + 8, DialogWidth - 3, count + 10), "~C~ancel", Tv.cmCancel, ButtonConstants.bfNormal));
        List.Show(count, _initial);
        List.Select();
    }

    public RowList List { get; }

    /// <summary>The chosen value, or null when the dialog was cancelled or the value is unchanged.</summary>
    public string? Result { get; private set; }

    public override bool Valid(ushort command)
    {
        if (command != Tv.cmOK) return base.Valid(command);
        if (List.focused != _initial) Result = _values[List.focused];
        return true;
    }

    private static string Row(PropertyHelp help, string value) =>
        $"{value,-18} {help.Values.FirstOrDefault(v => v.Name == value)?.Meaning}";
}
