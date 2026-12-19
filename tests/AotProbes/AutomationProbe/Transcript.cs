using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using TSharpVision.Automation;

namespace AutomationProbe;

/// <summary>Texts made for this run that nothing the program writes may contain. They are never printed.</summary>
internal sealed partial class Secrets
{
    private const string Alphabet = "abcdefghjkmnpqrstuvwxyz";

    public readonly string Password = Make(), Entry = Make(), OtherEntry = Make(), Choice = Make(), Bytes = Make();

    /// <summary>How many choices the masked combo box has: a number that occurs nowhere else.</summary>
    public const int Choices = 7919;

    private static string Make() => "q" + RandomNumberGenerator.GetString(Alphabet, 23);

    /// <summary>
    /// Whether the text holds one of them, or a recognizable half of one: as it is, as the numbers of its bytes in hexadecimal or
    /// decimal with any separators, or in Base64.
    /// </summary>
    public bool AreIn(string text)
    {
        string hex = string.Concat(text.Where(char.IsAsciiHexDigit));
        string numbers = "," + string.Join(',', Digits.Matches(text).Select(m => m.Value)) + ",";
        foreach (string secret in new[] { Password, Entry, OtherEntry, Choice, Bytes })
            foreach (string half in new[] { secret[..12], secret[12..] })
            {
                byte[] bytes = Encoding.ASCII.GetBytes(half);
                if (text.Contains(half, StringComparison.OrdinalIgnoreCase)
                    || hex.Contains(Convert.ToHexString(bytes)[..16], StringComparison.OrdinalIgnoreCase)
                    || numbers.Contains("," + string.Join(',', bytes[..8]) + ",", StringComparison.Ordinal)
                    || text.Contains(Convert.ToBase64String(bytes), StringComparison.Ordinal)) return true;
            }
        return false;
    }

    [GeneratedRegex(@"\d+")]
    private static partial Regex Digits { get; }
}

/// <summary>
/// What happened, in a form two runs can be compared by. View numbers are replaced by the order of their appearance; nothing else
/// is changed. Every line is looked through for secrets before it is written.
/// </summary>
internal sealed partial class Transcript(Secrets secrets, TextWriter output)
{
    private readonly object _lock = new();
    private readonly List<string> _lines = new();
    private readonly Dictionary<string, string> _views = new();
    private long _progress = Stopwatch.GetTimestamp();

    public int Passed { get; private set; }
    public int Failed { get; private set; }
    public int Leaks { get; private set; }

    /// <summary>How long nothing has been written.</summary>
    public TimeSpan Quiet => Stopwatch.GetElapsedTime(Interlocked.Read(ref _progress));

    /// <summary>For a long step that has nothing to say.</summary>
    public void Progress() => Interlocked.Exchange(ref _progress, Stopwatch.GetTimestamp());

    [GeneratedRegex(@"\bv\d+\b")]
    private static partial Regex ViewNumber { get; }

    public void Section(string title) => Write("", "== " + title);

    public bool Check(string what, bool passed, string? detail = null)
    {
        lock (_lock)
        {
            if (passed) Passed++; else Failed++;
            Write("  ", (passed ? "ok    " : "FAIL  ") + what + (detail == null ? "" : ": " + detail));
        }
        return passed;
    }

    public bool Equal<T>(string what, T expected, T actual) =>
        EqualityComparer<T>.Default.Equals(expected, actual)
            ? Check(what, true, $"{actual}")
            : Check(what, false, $"expected {expected}, was {actual}");

    /// <summary>All that a snapshot tells.</summary>
    public void Snapshot(string title, AutomationSnapshot snapshot)
    {
        lock (_lock)
        {
            Write("  ", $"snapshot {title}: {snapshot.Count} nodes, truncated {snapshot.IsTruncated}, modal {snapshot.ModalView?.ToString() ?? "none"}, focused {snapshot.Focused?.Id.ToString() ?? "none"}");
            Dump(snapshot.Root, "    ");
        }
    }

    private void Dump(AutomationNode node, string indent)
    {
        Write(indent, Describe(node));
        foreach (AutomationNode child in node.Children) Dump(child, indent + "  ");
    }

    public static string Describe(AutomationNode n)
    {
        var s = new StringBuilder($"{n.Id} {n.Role} {n.TypeName}");
        if (n.AssignedName != null) s.Append(" #").Append(n.AssignedName);
        if (n.Name != null) s.Append(" name=\"").Append(n.Name).Append('"');
        if (n.Value != null) s.Append(" value=\"").Append(n.Value).Append('"');
        if (n.DataKey != null) s.Append(" key=").Append(n.DataKey);
        if (n.Id.Item != null) s.Append(" identity=").Append(n.ItemIdentity);
        if (n.ItemCount != null) s.Append(" items=").Append(n.ItemCount);
        if (n.HelpContext != 0) s.Append(" help=").Append(n.HelpContext);
        s.Append(" [").Append(n.States).Append("] (").Append(n.Actions).Append(')');
        if (n.Bounds is { } b) s.Append($" {b.a.x},{b.a.y}-{b.b.x},{b.b.y}");
        return s.ToString();
    }

    public void Write(string indent, string text)
    {
        lock (_lock)
        {
            Interlocked.Exchange(ref _progress, Stopwatch.GetTimestamp());
            if (secrets.AreIn(text))
            {
                Leaks++;
                Failed++;
                text = "FAIL  a line held a protected text and is withheld";
            }
            text = ViewNumber.Replace(text, m =>
            {
                if (!_views.TryGetValue(m.Value, out string? name)) _views.Add(m.Value, name = "v#" + (_views.Count + 1));
                return name;
            });
            foreach (string line in text.ReplaceLineEndings("\n").Split('\n'))
            {
                _lines.Add(indent + line);
                output.WriteLine(indent + line);
            }
            output.Flush();
        }
    }

    public void Save(string path)
    {
        lock (_lock) File.WriteAllText(path, string.Join("\n", _lines) + "\n");
    }
}

/// <summary>Takes what anybody else writes to the console, the framework or the runtime, through the same check.</summary>
internal sealed class CheckedWriter(Transcript transcript) : TextWriter
{
    private readonly StringBuilder _line = new();
    public override Encoding Encoding => Encoding.UTF8;

    public override void Write(char value)
    {
        lock (_line)
        {
            if (value != '\n') { if (value != '\r') _line.Append(value); return; }
            string line = _line.ToString();
            _line.Clear();
            transcript.Write("", "console: " + line);
        }
    }

    /// <summary>A last line that nobody ended.</summary>
    public void Finish()
    {
        lock (_line) if (_line.Length != 0) Write('\n');
    }
}
