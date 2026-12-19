using System.Globalization;
using System.Text.Json;
using TSharpVision.DialogDesigner.Model;
using TSharpVision.ResourceCompiler;

namespace TSharpVision.DialogDesigner.Io;

/// <summary>
/// Imports a dialog saved by earlier versions of the designer in the JSON <c>.svd</c>
/// format ("TSharpVision Dialog Document", version 1). The designer edits and saves
/// <c>.trc</c> resource scripts; <c>.svd</c> files are read only.
/// <para>
/// Numeric commands become their built-in names (<c>cmOK</c>) or the names the file
/// declared, which are added as <c>const</c> declarations; links by control id become
/// links by control name; zero view fields mean "default" and are left out.
/// </para>
/// </summary>
public static class LegacySvdImporter
{
    public const string FileSignature = "TSharpVision Dialog Document";
    public const int    FormatVersion = 1;

    private const ushort SfDisabled = 0x100;
    private const int    BfDefault  = 1;

    /// <summary>Reads and converts <paramref name="path"/>. Throws <see cref="DesignDocumentFormatException"/>.</summary>
    public static DesignDocument Import(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        string json;
        try
        {
            json = File.ReadAllText(path, System.Text.Encoding.UTF8);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new DesignDocumentFormatException($"Could not read file: {ex.Message}", ex);
        }
        return ImportJson(json);
    }

    /// <summary>Converts the JSON text of an <c>.svd</c> file.</summary>
    public static DesignDocument ImportJson(string json)
    {
        JsonDocument parsed;
        try
        {
            parsed = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            throw new DesignDocumentFormatException("The file is not a valid TSharpVision Dialog Document.", ex);
        }

        using (parsed)
        {
            var root = parsed.RootElement;
            if (root.ValueKind != JsonValueKind.Object || Str(root, "signature") != FileSignature)
                throw new DesignDocumentFormatException(
                    "The file signature does not match. This is not a TSharpVision Dialog Document.");

            int version = Int(root, "version");
            if (version > FormatVersion)
                throw new DesignDocumentFormatException(
                    $"Unsupported format version {version}. Maximum supported version is {FormatVersion}.");

            if (!TryGet(root, "document", out var document) || document.ValueKind != JsonValueKind.Object)
                throw new DesignDocumentFormatException("The document payload is missing from the file.");

            try
            {
                return Convert(document);
            }
            catch (InvalidOperationException ex)
            {
                throw new DesignDocumentFormatException("The document payload is malformed: " + ex.Message, ex);
            }
            catch (FormatException ex)
            {
                throw new DesignDocumentFormatException("The document payload is malformed: " + ex.Message, ex);
            }
        }
    }

    private static DesignDocument Convert(JsonElement document)
    {
        var doc = new DesignDocument();
        var commandNames = NamedValues(document, "commands");
        var helpNames    = NamedValues(document, "helpContexts");

        string CommandName(int value)
        {
            if (value == 0) return null;
            foreach (string builtin in CommandIds.BuiltinNames)
                if (CommandIds.TryResolve(builtin, null, out ushort code) && code == value)
                    return builtin;
            if (commandNames.TryGetValue(value, out string name) && AstFormatter.IsIdentifier(name))
            {
                if (!doc.Constants.Any(c => c.Name == name))
                    doc.Constants.Add(new DesignConstItem { Name = name, Value = value });
                return name;
            }
            string generated = "cmCommand" + value.ToString(CultureInfo.InvariantCulture);
            if (!doc.Constants.Any(c => c.Name == generated))
                doc.Constants.Add(new DesignConstItem { Name = generated, Value = value });
            return generated;
        }

        string HelpName(int value)
        {
            if (value == 0) return null;
            if (!helpNames.TryGetValue(value, out string name) || !AstFormatter.IsIdentifier(name))
                return value.ToString(CultureInfo.InvariantCulture);
            if (!doc.Constants.Any(c => c.Name == name))
                doc.Constants.Add(new DesignConstItem { Name = name, Value = value });
            return name;
        }

        if (!TryGet(document, "dialog", out var dlg) || dlg.ValueKind != JsonValueKind.Object)
            throw new DesignDocumentFormatException("The document has no dialog.");

        string key = Str(dlg, "name");
        var dialog = new DesignDialogData
        {
            Key     = string.IsNullOrWhiteSpace(key) ? "MainDialog" : key,
            Bounds  = Rect(dlg, "bounds"),
            Title   = Str(dlg, "title") ?? string.Empty,
            Help    = HelpName(Int(dlg, "helpContext")),
            Options = NullIfZero(Int(dlg, "options")),
        };

        var oldIdToControl = new Dictionary<string, DesignControlData>(StringComparer.Ordinal);
        var pendingLinks = new List<Action>();
        var usedNames = new HashSet<string>(StringComparer.Ordinal);

        if (TryGet(dlg, "controls", out var controls) && controls.ValueKind == JsonValueKind.Array)
        {
            foreach (var c in controls.EnumerateArray())
            {
                var control = ConvertControl(c, CommandName, HelpName, pendingLinks, oldIdToControl, usedNames);
                if (control == null) continue;
                string oldId = Str(c, "id");
                if (!string.IsNullOrEmpty(oldId)) oldIdToControl[oldId] = control;
                dialog.Controls.Add(control);
            }
        }

        foreach (var link in pendingLinks) link();

        // Order by the stored tab order (stable for equal values).
        dialog.Controls = dialog.Controls
            .Select((ctrl, i) => (ctrl, i))
            .OrderBy(p => p.ctrl.TabOrder).ThenBy(p => p.i)
            .Select(p => p.ctrl).ToList();
        dialog.RenumberTabOrder();

        doc.Resources.Add(dialog);
        return doc;
    }

    private static DesignControlData ConvertControl(
        JsonElement c, Func<int, string> commandName, Func<int, string> helpName,
        List<Action> pendingLinks, Dictionary<string, DesignControlData> byOldId, HashSet<string> usedNames)
    {
        string type = Str(c, "$type");
        DesignControlData d;
        switch (type)
        {
            case "label":
            {
                var label = new DesignLabelData { Text = Str(c, "text") ?? string.Empty };
                string target = Str(c, "linkedControlId");
                if (!string.IsNullOrEmpty(target))
                    pendingLinks.Add(() => label.LinkedControl = NameOf(byOldId, target, usedNames));
                d = label;
                break;
            }
            case "inputLine":
            {
                var input = new DesignInputLineData
                {
                    Text = Str(c, "text") ?? string.Empty,
                    MaxLength = TryGet(c, "maxLength", out _) ? Int(c, "maxLength") : 80,
                };
                string expression = Str(c, "validatorExpression") ?? string.Empty;
                switch ((DesignValidatorKind)Int(c, "validatorKind"))
                {
                    case DesignValidatorKind.Filter:
                        input.Validator = new DesignValidator { Kind = DesignValidatorKind.Filter, Text = expression };
                        break;
                    case DesignValidatorKind.Picture:
                        input.Validator = new DesignValidator { Kind = DesignValidatorKind.Picture, Text = expression };
                        break;
                    case DesignValidatorKind.Range:
                        var parts = expression.Split(new[] { ',', ';' }, StringSplitOptions.TrimEntries);
                        if (parts.Length == 2
                            && long.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out long min)
                            && long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out long max))
                            input.Validator = new DesignValidator { Kind = DesignValidatorKind.Range, Min = min, Max = max };
                        break;
                }
                d = input;
                break;
            }
            case "memo":
            {
                var memo = new DesignMemoData { Text = Str(c, "text") ?? string.Empty };
                string h = Str(c, "horizontalScrollBarId"), v = Str(c, "verticalScrollBarId");
                pendingLinks.Add(() =>
                {
                    memo.HorizontalScrollBar = NameOf(byOldId, h, usedNames);
                    memo.VerticalScrollBar   = NameOf(byOldId, v, usedNames);
                });
                d = memo;
                break;
            }
            case "staticText":
                d = new DesignStaticTextData { Text = Str(c, "text") ?? string.Empty };
                break;
            case "button":
            {
                int flags = Int(c, "flags");
                d = new DesignButtonData
                {
                    Text = Str(c, "text") ?? string.Empty,
                    Command = commandName(Int(c, "command")),
                    IsDefault = (flags & BfDefault) != 0,
                    Flags = NullIfZero(flags & ~BfDefault),
                };
                break;
            }
            case "listBox":
            {
                int columns = TryGet(c, "columns", out _) ? Int(c, "columns") : 1;
                var list = new DesignListBoxData { Items = Strings(c, "items"), Columns = columns == 1 ? null : columns };
                string v = Str(c, "verticalScrollBarId");
                pendingLinks.Add(() => list.VerticalScrollBar = NameOf(byOldId, v, usedNames));
                d = list;
                break;
            }
            case "checkBoxes":
                d = new DesignCheckBoxesData { Items = Strings(c, "items") };
                break;
            case "radioButtons":
                d = new DesignRadioButtonsData { Items = Strings(c, "items"), Value = NullIfZero(Int(c, "selectedIndex")) };
                break;
            case "scrollBar":
                d = new DesignScrollBarData
                {
                    MinValue = Int(c, "minValue"),
                    MaxValue = TryGet(c, "maxValue", out _) ? Int(c, "maxValue") : 100,
                    Value    = NullIfZero(Int(c, "value")),
                };
                break;
            default:
                throw new DesignDocumentFormatException($"Unknown control type '{type}'.");
        }

        d.Bounds    = Rect(c, "bounds");
        d.Help      = helpName(Int(c, "helpContext"));
        d.Options   = NullIfZero(Int(c, "options"));
        d.EventMask = NullIfZero(Int(c, "eventMask"));
        d.GrowMode  = NullIfZero(Int(c, "growMode"));
        d.DragMode  = NullIfZero(Int(c, "dragMode"));
        d.Disabled  = (Int(c, "state") & SfDisabled) != 0;
        d.TabOrder  = Int(c, "tabOrder");

        string name = Str(c, "name");
        if (!string.IsNullOrEmpty(name) && AstFormatter.IsIdentifier(name) && usedNames.Add(name))
            d.Name = name;
        return d;
    }

    /// <summary>Name of the control an old id refers to, giving it one when it has none.</summary>
    private static string NameOf(Dictionary<string, DesignControlData> byOldId, string oldId, HashSet<string> usedNames)
    {
        if (string.IsNullOrEmpty(oldId) || !byOldId.TryGetValue(oldId, out var target)) return null;
        if (string.IsNullOrEmpty(target.Name))
        {
            string prefix = target.ControlType.ToString();
            int n = 1;
            while (!usedNames.Add(prefix + n)) n++;
            target.Name = prefix + n;
        }
        return target.Name;
    }

    private static Dictionary<int, string> NamedValues(JsonElement doc, string property)
    {
        var map = new Dictionary<int, string>();
        if (!TryGet(doc, property, out var list) || list.ValueKind != JsonValueKind.Array) return map;
        foreach (var item in list.EnumerateArray())
        {
            string name = Str(item, "name");
            int value = Int(item, "value");
            if (!string.IsNullOrEmpty(name)) map.TryAdd(value, name);
        }
        return map;
    }

    private static DesignRect Rect(JsonElement e, string property)
    {
        if (!TryGet(e, property, out var r) || r.ValueKind != JsonValueKind.Object)
            throw new DesignDocumentFormatException($"A '{property}' value is missing.");
        return new DesignRect(Int(r, "left"), Int(r, "top"), Int(r, "right"), Int(r, "bottom"));
    }

    private static List<string> Strings(JsonElement e, string property)
    {
        var list = new List<string>();
        if (TryGet(e, property, out var a) && a.ValueKind == JsonValueKind.Array)
            foreach (var item in a.EnumerateArray())
                list.Add(item.ValueKind == JsonValueKind.String ? item.GetString() : item.ToString());
        return list;
    }

    private static bool TryGet(JsonElement e, string property, out JsonElement value)
    {
        foreach (var p in e.EnumerateObject())
            if (string.Equals(p.Name, property, StringComparison.OrdinalIgnoreCase))
            {
                value = p.Value;
                return true;
            }
        value = default;
        return false;
    }

    private static string Str(JsonElement e, string property)
        => TryGet(e, property, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static int Int(JsonElement e, string property)
        => TryGet(e, property, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int i) ? i : 0;

    private static int? NullIfZero(int value) => value == 0 ? null : value;
}
