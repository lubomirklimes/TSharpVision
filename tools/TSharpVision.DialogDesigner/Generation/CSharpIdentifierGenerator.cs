using System.Globalization;
using System.Text;
using TSharpVision.DialogDesigner.Document;
using TSharpVision.DialogDesigner.Editing;
using TSharpVision.DialogDesigner.Metadata;
using TSharpVision.DialogDesigner.Model;

namespace TSharpVision.DialogDesigner.Generation;

/// <summary>Settings of the C# identifier generator.</summary>
public sealed record CSharpGeneratorSettings
{
    /// <summary>Namespace of the generated class (dotted identifiers).</summary>
    public string Namespace { get; init; } = "Resources";

    /// <summary>Name of the generated static class.</summary>
    public string ClassName { get; init; } = "ResourceIds";

    /// <summary>The output file (absolute, or relative to the script's folder).</summary>
    public string OutputPath { get; init; } = "ResourceIds.g.cs";

    /// <summary>Line ending of the generated text (the script's own line ending by default).</summary>
    public string NewLine { get; init; } = "\r\n";

    /// <summary>
    /// The settings a script starts with: namespace <c>&lt;FileStem&gt;.Resources</c>, class
    /// <c>ResourceIds</c>, output <c>&lt;stem&gt;.ResourceIds.g.cs</c> next to the script.
    /// </summary>
    public static CSharpGeneratorSettings DefaultFor(string trcPath, string newLine = "\r\n")
    {
        if (string.IsNullOrEmpty(trcPath))
            return new CSharpGeneratorSettings { NewLine = newLine };
        string stem = Path.GetFileNameWithoutExtension(trcPath);
        string ns = CSharpIdentifierGenerator.PascalCase(stem);
        return new CSharpGeneratorSettings
        {
            // A stem that is no identifier ("1", "class") falls back to the plain default.
            Namespace = CSharpIdentifierGenerator.IsIdentifier(ns) && !CSharpIdentifierGenerator.IsKeyword(ns)
                ? ns + ".Resources" : "Resources",
            ClassName = "ResourceIds",
            OutputPath = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(trcPath)) ?? string.Empty, stem + ".ResourceIds.g.cs"),
            NewLine = newLine,
        };
    }
}

/// <summary>Outcome of writing the generated file.</summary>
public enum CSharpWriteOutcome
{
    /// <summary>The file did not exist and was created.</summary>
    Created,
    /// <summary>An existing file was replaced (the caller confirmed it).</summary>
    Replaced,
    /// <summary>The file already holds exactly this text; nothing was written.</summary>
    Unchanged,
    /// <summary>The file exists with other content and replacing it was not confirmed; nothing was written.</summary>
    NeedsConfirmation,
}

/// <summary>The generator could not produce valid C# (an invalid namespace or class name).</summary>
public sealed class CSharpGenerationException : Exception
{
    public CSharpGenerationException(string message) : base(message) { }
}

/// <summary>
/// Generates a C# source file with the identifiers of a <c>.trc</c> script: its command
/// and help-context constants (<c>ushort</c>, the type TSharpVision's command and help APIs
/// take), its other constants (<c>int</c>) and the keys of its resources (<c>string</c>).
/// <para>
/// The output depends only on the document and the settings: members are sorted by
/// ordinal name (resources by key), there is no time stamp and no path, so regenerating an
/// unchanged script gives the same bytes. The script itself is never changed.
/// </para>
/// </summary>
public static class CSharpIdentifierGenerator
{
    private static readonly HashSet<string> Keywords = new(StringComparer.Ordinal)
    {
        "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked", "class", "const",
        "continue", "decimal", "default", "delegate", "do", "double", "else", "enum", "event", "explicit", "extern",
        "false", "finally", "fixed", "float", "for", "foreach", "goto", "if", "implicit", "in", "int", "interface",
        "internal", "is", "lock", "long", "namespace", "new", "null", "object", "operator", "out", "override",
        "params", "private", "protected", "public", "readonly", "ref", "return", "sbyte", "sealed", "short",
        "sizeof", "stackalloc", "static", "string", "struct", "switch", "this", "throw", "true", "try", "typeof",
        "uint", "ulong", "unchecked", "unsafe", "ushort", "using", "virtual", "void", "volatile", "while",
    };

    // Contextual keywords that cannot name a type.
    private static readonly HashSet<string> ReservedTypeNames = new(StringComparer.Ordinal)
    {
        "var", "dynamic", "record", "file", "required", "scoped", "nint", "nuint", "partial", "field",
    };

    /// <summary>True for a C# identifier (Unicode letter or _, then letters, digits, connectors, combining marks).</summary>
    public static bool IsIdentifier(string s)
    {
        if (string.IsNullOrEmpty(s)) return false;
        if (!IsStart(s[0])) return false;
        for (int i = 1; i < s.Length; i++)
            if (!IsPart(s[i])) return false;
        return true;
    }

    public static bool IsKeyword(string s) => Keywords.Contains(s);

    private static bool IsStart(char c)
        => c == '_' || CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.UppercaseLetter
               or UnicodeCategory.LowercaseLetter or UnicodeCategory.TitlecaseLetter or UnicodeCategory.ModifierLetter
               or UnicodeCategory.OtherLetter or UnicodeCategory.LetterNumber;

    private static bool IsPart(char c)
        => IsStart(c) || CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.DecimalDigitNumber
               or UnicodeCategory.ConnectorPunctuation or UnicodeCategory.NonSpacingMark
               or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.Format;

    /// <summary>Problems with the settings; empty when they are valid.</summary>
    public static List<string> CheckSettings(CSharpGeneratorSettings settings)
    {
        var problems = new List<string>();
        string ns = settings.Namespace ?? string.Empty;
        if (ns.Length == 0) problems.Add("The namespace is required.");
        else
            foreach (var part in ns.Split('.'))
                if (!IsIdentifier(part) || IsKeyword(part))
                {
                    problems.Add($"'{ns}' is not a valid C# namespace ('{part}').");
                    break;
                }
        string cls = settings.ClassName ?? string.Empty;
        if (!IsIdentifier(cls) || IsKeyword(cls) || ReservedTypeNames.Contains(cls))
            problems.Add($"'{cls}' is not a valid C# class name.");
        else if (cls is "Commands" or "HelpContexts" or "Constants" or "Resources")
            problems.Add($"'{cls}' is the name of a nested class; choose another class name.");
        if (string.IsNullOrWhiteSpace(settings.OutputPath))
            problems.Add("The output file is required.");
        return problems;
    }

    /// <summary>A member name for a constant: the name itself, escaped with @ when it is a keyword.</summary>
    public static string MemberName(string name) => IsKeyword(name) ? "@" + name : name;

    /// <summary>PascalCase of the letter and digit runs of <paramref name="text"/> (<c>dialog.main</c> → <c>DialogMain</c>).</summary>
    public static string PascalCase(string text)
    {
        var sb = new StringBuilder();
        bool upper = true;
        foreach (char c in text ?? string.Empty)
        {
            if (IsPart(c) && c != '_')
            {
                sb.Append(upper ? char.ToUpperInvariant(c) : c);
                upper = false;
            }
            else upper = true;
        }
        return sb.ToString();
    }

    /// <summary>
    /// Member names for resource keys, in key order: PascalCase, a leading <c>_</c> when it
    /// would start with a digit, <c>Resource</c> when nothing is left, and <c>_2</c>, <c>_3</c> …
    /// for keys that map to a name already taken.
    /// </summary>
    public static List<(string Key, string Member)> ResourceMembers(IEnumerable<string> keys, string enclosing = "Resources")
    {
        var taken = new HashSet<string>(StringComparer.Ordinal) { enclosing };
        var result = new List<(string, string)>();
        foreach (string key in keys.Distinct(StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal))
        {
            string name = PascalCase(key);
            if (name.Length == 0) name = "Resource";
            if (!IsStart(name[0])) name = "_" + name;
            if (IsKeyword(name)) name = "@" + name;
            string unique = name;
            for (int i = 2; !taken.Add(unique.TrimStart('@')); i++)
                unique = name + "_" + i.ToString(CultureInfo.InvariantCulture);
            result.Add((key, unique));
        }
        return result;
    }

    /// <summary>A C# regular string literal for <paramref name="s"/>.</summary>
    public static string StringLiteral(string s)
    {
        var sb = new StringBuilder("\"");
        foreach (char c in s ?? string.Empty)
        {
            switch (c)
            {
                case '\\': sb.Append("\\\\"); break;
                case '"':  sb.Append("\\\""); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                case '\0': sb.Append("\\0"); break;
                default:
                    if (char.IsControl(c) || char.IsSurrogate(c) || c is '\u0085' or '\u2028' or '\u2029')
                        sb.Append("\\u").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
                    else sb.Append(c);
                    break;
            }
        }
        return sb.Append('"').ToString();
    }

    /// <summary>The generated source text. Throws <see cref="CSharpGenerationException"/> for invalid settings.</summary>
    /// <param name="doc">The document.</param>
    /// <param name="settings">Namespace, class name and line ending.</param>
    /// <param name="sourceName">File name of the script for the header comment (no folder), or null.</param>
    public static string Generate(DesignDocument doc, CSharpGeneratorSettings settings, string sourceName = null)
    {
        var problems = CheckSettings(settings);
        if (problems.Count > 0) throw new CSharpGenerationException(string.Join("\n", problems));

        var commands = new List<DesignConstItem>();
        var help = new List<DesignConstItem>();
        var other = new List<(DesignConstItem Item, string Note)>();
        foreach (var c in doc.Constants)
        {
            var category = ConstantReferences.Classify(doc, c);
            bool fitsUShort = c.Value is >= IdentifierCatalog.MinValue and <= IdentifierCatalog.MaxValue;
            if (category == ConstantCategory.Command && fitsUShort) commands.Add(c);
            else if (category == ConstantCategory.HelpContext && fitsUShort) help.Add(c);
            else other.Add((c, category == ConstantCategory.Other ? null
                : $"{IdentifierCatalog.DisplayName(category).ToLowerInvariant()} value outside 0-65535; kept as int"));
        }

        string nl = settings.NewLine ?? "\r\n";
        var w = new StringBuilder();
        void Line(string text = "") => w.Append(text).Append(nl);

        Line("// <auto-generated />");
        Line(sourceName == null
            ? "// Resource identifiers generated by svdlgdsn."
            : "// Resource identifiers generated by svdlgdsn from " + sourceName + ".");
        Line("// The .trc script is the source: regenerate this file instead of editing it.");
        Line();
        Line("namespace " + settings.Namespace + ";");
        Line();
        Line("/// <summary>Identifiers of the resource script" + (sourceName == null ? "" : " " + XmlText(sourceName)) + ".</summary>");
        Line("public static class " + settings.ClassName);
        Line("{");

        bool first = true;
        void Section(string name, string summary, IEnumerable<string> members)
        {
            var list = members.ToList();
            if (list.Count == 0) return;
            if (!first) Line();
            first = false;
            Line("    /// <summary>" + summary + "</summary>");
            Line("    public static class " + name);
            Line("    {");
            foreach (var m in list) Line("        " + m);
            Line("    }");
        }

        string Const(string type, DesignConstItem c, string enclosing)
        {
            string member = MemberName(c.Name);
            if (member == enclosing) member += "_";
            return $"public const {type} {member} = {c.Value.ToString(CultureInfo.InvariantCulture)};";
        }

        Section("Commands", "Command codes (<c>ushort</c>, as TSharpVision commands).",
                commands.OrderBy(c => c.Name, StringComparer.Ordinal).Select(c => Const("ushort", c, "Commands")));
        Section("HelpContexts", "Help contexts (<c>ushort</c>, as <c>TView.helpCtx</c>).",
                help.OrderBy(c => c.Name, StringComparer.Ordinal).Select(c => Const("ushort", c, "HelpContexts")));
        Section("Constants", "Other constants of the script.",
                other.OrderBy(o => o.Item.Name, StringComparer.Ordinal)
                     .Select(o => Const("int", o.Item, "Constants") + (o.Note == null ? "" : " // " + o.Note)));

        var kinds = doc.Resources.GroupBy(r => r.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Kind, StringComparer.Ordinal);
        Section("Resources", "Resource keys, for <c>TResourceFile.Get</c>.",
                ResourceMembers(doc.Resources.Select(r => r.Key))
                    .Select(m => $"public const string {m.Member} = {StringLiteral(m.Key)}; // {DesignResource.KindDisplayName(kinds[m.Key]).ToLowerInvariant()}"));

        Line("}");
        return w.ToString();
    }

    private static string XmlText(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    /// <summary>The output path resolved against the script's folder (or the current folder for an untitled script).</summary>
    public static string ResolveOutputPath(string outputPath, string trcPath)
    {
        if (Path.IsPathRooted(outputPath)) return Path.GetFullPath(outputPath);
        string baseDir = string.IsNullOrEmpty(trcPath) ? Directory.GetCurrentDirectory() : Path.GetDirectoryName(Path.GetFullPath(trcPath));
        return Path.GetFullPath(Path.Combine(baseDir ?? string.Empty, outputPath));
    }

    /// <summary>
    /// Writes <paramref name="text"/> (UTF-8, no byte-order mark) to <paramref name="path"/> safely:
    /// the destination is either the old or the complete new file. An existing file with other
    /// content is replaced only when <paramref name="overwrite"/> is true.
    /// Throws <see cref="SafeFileWriteException"/> when writing fails (the old file stays).
    /// </summary>
    public static CSharpWriteOutcome Write(string path, string text, bool overwrite)
    {
        byte[] bytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(text);
        bool exists = File.Exists(path);
        if (exists)
        {
            byte[] old;
            try
            {
                old = File.ReadAllBytes(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new SafeFileWriteException($"Cannot read '{path}': {ex.Message}", ex);
            }
            if (old.AsSpan().SequenceEqual(bytes)) return CSharpWriteOutcome.Unchanged;
            if (!overwrite) return CSharpWriteOutcome.NeedsConfirmation;
        }
        SafeFileWriter.Write(path, bytes, backup: false);
        return exists ? CSharpWriteOutcome.Replaced : CSharpWriteOutcome.Created;
    }
}
