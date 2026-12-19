using System.Globalization;
using TSharpVision.DialogDesigner.Model;
using TSharpVision.ResourceCompiler;

namespace TSharpVision.DialogDesigner.Properties;

/// <summary>
/// The editable properties of one element, as fields the property dialog shows. A sheet
/// works on a copy of the element: <see cref="TryApply"/> parses and checks every value
/// and only then writes them to the copy, so invalid input never reaches the document.
/// </summary>
public sealed class PropertySheet
{
    public string Title { get; }
    public List<PropertyField> Fields { get; } = new();

    /// <summary>A second page of fields (view fields), shown by a button; may be null.</summary>
    public PropertySheet Advanced { get; set; }

    public PropertySheet(string title) => Title = title;

    public PropertySheet Text(string label, Func<string> get, Func<string, string> set, int maxLength = 128)
    {
        Fields.Add(new TextField(label, get, set, maxLength));
        return this;
    }

    /// <summary>A text field whose value can also be chosen with a picker (flags, command, help context).</summary>
    public PropertySheet Picked(string label, Func<string> get, Func<string, string> set, int maxLength, FieldPicker picker)
    {
        Fields.Add(new TextField(label, get, set, maxLength) { Picker = picker });
        return this;
    }

    /// <summary>A choice of one of <paramref name="options"/> (radio buttons); the value is the index.</summary>
    public PropertySheet Choice(string label, IReadOnlyList<string> options, Func<int> get, Action<int> set)
    {
        Fields.Add(new ChoiceField(label, options, get, set));
        return this;
    }

    /// <summary>The field with <paramref name="label"/> (hot-key markers ignored), or null.</summary>
    public PropertyField Field(string label)
        => Fields.FirstOrDefault(f => f.Label.Replace("~", string.Empty) == label);

    public PropertySheet Flag(string label, Func<bool> get, Action<bool> set)
    {
        Fields.Add(new FlagField(label, get, set));
        return this;
    }

    public PropertySheet Lines(string label, Func<List<string>> get, Func<List<string>, string> set, int height = 4)
    {
        Fields.Add(new LinesField(label, get, set, height));
        return this;
    }

    /// <summary>The current values, in field order (text, flag or lines per field type).</summary>
    public List<object> ReadValues() => Fields.Select(f => f.Read()).ToList();

    /// <summary>
    /// Checks all <paramref name="values"/> (same order and kinds as <see cref="ReadValues"/>)
    /// and applies them when every one is valid. Returns the problems found; empty means applied.
    /// The advanced page, if any, is applied separately.
    /// </summary>
    public List<string> TryApply(IReadOnlyList<object> values)
    {
        if (values.Count != Fields.Count)
            throw new ArgumentException("One value per field is required.", nameof(values));

        var errors = new List<string>();
        for (int i = 0; i < Fields.Count; i++)
        {
            string problem = Fields[i].Check(values[i]);
            if (problem != null) errors.Add(Fields[i].Label.Replace("~", string.Empty) + ": " + problem);
        }
        if (errors.Count > 0) return errors;

        for (int i = 0; i < Fields.Count; i++)
        {
            string problem = Fields[i].Apply(values[i]);
            if (problem != null) errors.Add(Fields[i].Label.Replace("~", string.Empty) + ": " + problem);
        }
        return errors;
    }

    /// <summary>Convenience for tests and scripts: applies text values by field label (others unchanged).</summary>
    public List<string> TryApply(IReadOnlyDictionary<string, object> byLabel)
    {
        var values = ReadValues();
        foreach (var (label, value) in byLabel)
        {
            int index = Fields.FindIndex(f => f.Label.Replace("~", string.Empty) == label);
            if (index < 0) throw new ArgumentException($"No field named '{label}'.", nameof(byLabel));
            values[index] = value;
        }
        return TryApply(values);
    }
}

public abstract class PropertyField
{
    public string Label { get; }
    protected PropertyField(string label) => Label = label;
    public abstract object Read();

    /// <summary>Returns a problem description, or null when the value is acceptable.</summary>
    public abstract string Check(object value);

    /// <summary>Writes the value; returns a problem description or null.</summary>
    public abstract string Apply(object value);
}

/// <summary>A one-line text value. The setter parses and returns an error message or null.</summary>
public sealed class TextField : PropertyField
{
    private readonly Func<string> _get;
    private readonly Func<string, string> _set;
    public int MaxLength { get; }

    public TextField(string label, Func<string> get, Func<string, string> set, int maxLength) : base(label)
    {
        _get = get;
        _set = set;
        MaxLength = maxLength;
    }

    /// <summary>A picker that chooses the value (null for a plain input line).</summary>
    public FieldPicker Picker { get; init; }

    public override object Read() => _get() ?? string.Empty;

    // Setters made by PropertyParsers.Setter can parse without storing (a dry run), so a
    // sheet checks every field before it changes any of them.
    public override string Check(object value)
        => value is not string text ? "must be text"
           : _set.Target is CheckedSetter c ? c.Check(text) : null;
    public override string Apply(object value) => _set((string)value);
}

/// <summary>A setter that can check a value without applying it.</summary>
public sealed class CheckedSetter
{
    private readonly Func<string, (bool Ok, string Error, Action Apply)> _parse;
    public CheckedSetter(Func<string, (bool Ok, string Error, Action Apply)> parse) => _parse = parse;

    public string Check(string text) => _parse(text ?? string.Empty).Error;

    public string Set(string text)
    {
        var (ok, error, apply) = _parse(text ?? string.Empty);
        if (!ok) return error;
        apply();
        return null;
    }

    public static implicit operator Func<string, string>(CheckedSetter s) => s.Set;
}

public sealed class FlagField : PropertyField
{
    private readonly Func<bool> _get;
    private readonly Action<bool> _set;

    public FlagField(string label, Func<bool> get, Action<bool> set) : base(label)
    {
        _get = get;
        _set = set;
    }

    public override object Read() => _get();
    public override string Check(object value) => value is bool ? null : "must be on or off";
    public override string Apply(object value)
    {
        _set((bool)value);
        return null;
    }
}

/// <summary>One of a few options, shown as radio buttons; the value is the option index.</summary>
public sealed class ChoiceField : PropertyField
{
    private readonly Func<int> _get;
    private readonly Action<int> _set;
    public IReadOnlyList<string> Options { get; }

    public ChoiceField(string label, IReadOnlyList<string> options, Func<int> get, Action<int> set) : base(label)
    {
        Options = options;
        _get = get;
        _set = set;
    }

    public override object Read() => _get();
    public override string Check(object value)
        => value is int i && i >= 0 && i < Options.Count ? null : "must be one of the options";
    public override string Apply(object value)
    {
        _set((int)value);
        return null;
    }
}

/// <summary>What a picker chooses.</summary>
public enum PickerKind
{
    /// <summary>A bit mask, edited with the flags editor; the field shows the flag names and cannot be typed into.</summary>
    Flags,
    /// <summary>A command identifier (built-in or a constant of the document); the field can also be typed.</summary>
    Command,
    /// <summary>A help context (identifier or number); the field can also be typed.</summary>
    HelpContext,
    /// <summary>A menu or status item key (<c>key="F3"</c>), from the key picker or a captured key press; the field can also be typed.</summary>
    Key,
}

/// <summary>
/// How the property dialog lets the user choose a field's value: a picker button next
/// to the field (mouse), Down or Space on it (keyboard). <see cref="Pick"/> receives the
/// field's current text and returns the new text, or null when the user cancelled.
/// </summary>
public sealed class FieldPicker
{
    public PickerKind Kind { get; init; }

    /// <summary>For <see cref="PickerKind.Flags"/>: the flag group.</summary>
    public Metadata.FlagGroup Group { get; init; }

    /// <summary>The field shows <see cref="Display"/> and is changed only through the picker.</summary>
    public bool ReadOnly => Kind == PickerKind.Flags;

    /// <summary>Text shown for a value (flags: the flag names and the number).</summary>
    public Func<string, string> Display { get; init; } = s => s;

    /// <summary>Opens the picker: (program, current text) → new text, or null when cancelled.</summary>
    public Func<TSharpVision.TProgram, string, string> Pick { get; init; }
}

/// <summary>A list of lines (list items, cluster items, memo text).</summary>
public sealed class LinesField : PropertyField
{
    private readonly Func<List<string>> _get;
    private readonly Func<List<string>, string> _set;
    public int Height { get; }

    public LinesField(string label, Func<List<string>> get, Func<List<string>, string> set, int height) : base(label)
    {
        _get = get;
        _set = set;
        Height = height;
    }

    public override object Read() => new List<string>(_get() ?? new List<string>());
    public override string Check(object value) => value is List<string> ? null : "must be a list of lines";
    public override string Apply(object value) => _set((List<string>)value);
}

/// <summary>Parsers for the value formats of the property dialogs.</summary>
public static class PropertyParsers
{
    /// <summary>A setter that parses with <paramref name="parse"/> and stores the result with <paramref name="store"/>.</summary>
    public static Func<string, string> Setter<T>(Func<string, (bool Ok, T Value, string Error)> parse, Action<T> store)
        => new CheckedSetter(text =>
        {
            var (ok, value, error) = parse(text);
            return (ok, error, () => store(value));
        });

    /// <summary>Any text (stored as is).</summary>
    public static (bool, string, string) AnyText(string text) => (true, text, null);

    /// <summary>Text where empty means "absent" (null).</summary>
    public static (bool, string, string) OptionalText(string text) => (true, text.Length == 0 ? null : text, null);

    /// <summary>An identifier or nothing.</summary>
    public static (bool, string, string) OptionalIdentifier(string text)
    {
        text = text.Trim();
        if (text.Length == 0) return (true, null, null);
        return AstFormatter.IsIdentifier(text) ? (true, text, null) : (false, null, "must be an identifier (letters, digits, _)");
    }

    /// <summary>A required identifier.</summary>
    public static (bool, string, string) Identifier(string text)
    {
        var (ok, value, error) = OptionalIdentifier(text);
        if (ok && value == null) return (false, null, "is required");
        return (ok, value, error);
    }

    /// <summary>A help context: identifier, number, or nothing.</summary>
    public static (bool, string, string) OptionalSymbolOrNumber(string text)
    {
        text = text.Trim();
        if (text.Length == 0) return (true, null, null);
        if (AstFormatter.IsIdentifier(text)) return (true, text, null);
        return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) && n >= 0
            ? (true, n.ToString(CultureInfo.InvariantCulture), null)
            : (false, null, "must be an identifier or a non-negative number");
    }

    /// <summary>A key name the compiler knows (F1, Alt+X …) or nothing.</summary>
    public static (bool, string, string) OptionalKey(string text)
    {
        text = text.Trim();
        if (text.Length == 0) return (true, null, null);
        return CommandIds.TryResolveKey(text, out _) ? (true, text, null) : (false, null, $"'{text}' is not a known key name");
    }

    /// <summary>A number (decimal or 0x hexadecimal) or nothing.</summary>
    public static (bool, int?, string) OptionalInt(string text)
    {
        text = text.Trim();
        if (text.Length == 0) return (true, null, null);
        return TryInt(text, out long v) && v >= int.MinValue && v <= int.MaxValue
            ? (true, (int)v, null) : (false, null, "must be a number (decimal or 0x hex) or empty");
    }

    /// <summary>A number within a range, or nothing.</summary>
    public static Func<string, (bool, int?, string)> OptionalIntIn(int min, int max) => text =>
    {
        var (ok, v, error) = OptionalInt(text);
        if (!ok) return (ok, v, error);
        return v == null || (v >= min && v <= max) ? (true, v, null) : (false, null, $"must be between {min} and {max}");
    };

    /// <summary>A 64-bit number or nothing.</summary>
    public static (bool, long?, string) OptionalLong(string text)
    {
        text = text.Trim();
        if (text.Length == 0) return (true, null, null);
        return TryInt(text, out long v) ? (true, v, null) : (false, null, "must be a whole number or empty");
    }

    /// <summary>A required number.</summary>
    public static (bool, int, string) Int(string text)
    {
        var (ok, v, error) = OptionalInt(text);
        if (ok && v == null) return (false, 0, "is required");
        return (ok, v ?? 0, error);
    }

    /// <summary>"MIN, MAX" or nothing (both null).</summary>
    public static (bool, (long? Min, long? Max), string) OptionalRange(string text)
    {
        text = text.Trim();
        if (text.Length == 0) return (true, (null, null), null);
        var parts = text.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length == 2 && TryInt(parts[0], out long min) && TryInt(parts[1], out long max))
            return min <= max ? (true, (min, max), null) : (false, default, "the minimum must not exceed the maximum");
        return (false, default, "must be 'min, max' or empty");
    }

    /// <summary>"X, Y, W, H" with W and H at least 1.</summary>
    public static (bool, DesignRect, string) PositionAndSize(string text)
    {
        var parts = text.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length == 4 && parts.All(p => TryInt(p, out _)))
        {
            TryInt(parts[0], out long x); TryInt(parts[1], out long y);
            TryInt(parts[2], out long w); TryInt(parts[3], out long h);
            if (x < 0 || y < 0) return (false, null, "X and Y must not be negative");
            if (w < 1 || h < 1) return (false, null, "W and H must be at least 1");
            if (x + w > 1000 || y + h > 1000) return (false, null, "is too large");
            return (true, new DesignRect((int)x, (int)y, (int)(x + w), (int)(y + h)), null);
        }
        return (false, null, "must be 'X, Y, W, H'");
    }

    public static string FormatPositionAndSize(DesignRect r) => $"{r.Left}, {r.Top}, {r.Width}, {r.Height}";

    public static string FormatRange(long? min, long? max)
        => min.HasValue || max.HasValue ? $"{min ?? 0}, {max ?? 0}" : string.Empty;

    public static string FormatOptional(int? v) => v?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
    public static string FormatOptional(long? v) => v?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;

    private static bool TryInt(string text, out long value)
    {
        text = text.Trim();
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return long.TryParse(text[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
        return long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }
}
