using System;
using System.Text;

namespace TSharpVision;

// THelpTopic — a single help screen. Owns a linked list of paragraphs and
// an array of cross-refs. Knows how to wrap each paragraph at the current
// `width` (set by THelpViewer.Draw to its viewport width).
//
// Wire format (write order, see helpbase.cc:30):
//   writeParagraphs:
//     int   count
//     for each: ushort size; int wrap; byte[size] text
//   writeCrossRefs:
//     int   numRefs
//     for each: int ref; int offset; byte length
/// <summary>Serializable help text with linked paragraphs, cross-references, and width-dependent line wrapping.</summary>
public class THelpTopic : TStreamable
{
    /// <summary>Type name used to identify a serialized help topic.</summary>
    public const string TypeName = "THelpTopic";
    /// <inheritdoc />
    public override string streamableName => TypeName;
    internal const int FormatV1Latin1 = 1;
    internal const int FormatV2Utf16 = 2;

    /// Optional cross-ref serialiser hook. Upstream
    /// <c>TCrossRefHandler</c> defaults to <c>notAssigned</c>; when set to
    /// a custom handler, the help compiler can substitute a symbolic name
    /// for the numeric topic id at write time.
    public delegate void TCrossRefHandler(Opstream s, int value);
    /// <summary>Optional global writer hook for cross-reference target identifiers; NotAssigned leaves normal numeric serialization in effect.</summary>
    public static TCrossRefHandler crossRefHandler = NotAssigned;

    /// <summary>First paragraph owned by this topic, or null for an empty topic.</summary>
    public TParagraph? paragraphs;
    /// <summary>Number of active cross-reference slots in the topic.</summary>
    public int numRefs;
    /// <summary>Cross-reference array indexed from zero; null when no array has been allocated.</summary>
    public TCrossRef?[]? crossRefs;

    private int _width;
    private int _lastOffset;
    private int _lastLine;
    private TParagraph? _lastParagraph;

    // Reused by the walks that only measure, so that drawing a static topic allocates nothing.
    private char[]? _scratch;

    // The start of the line that held the last link GetCrossRef found. Links ascend, so drawing n links walks the topic
    // once. It is dropped by SetWidth, which every draw calls, and by an added paragraph.
    private TParagraph? _refParagraph;
    private int _refParaOffset, _refCurOffset, _refLine;

    // Used by `getLine` to skip the line-wrapping CRLF that upstream
    // injects via fixed 256-byte stack buffers; we mirror the limit.
    private const int LineBufLen = 256;

    /// <summary>Stream registry descriptor and factory for restoring this concrete type.</summary>
    public static readonly TStreamableClass StreamableClass =
        new TStreamableClass(TypeName, () => new THelpTopic(), 0);

    /// <summary>Creates an empty topic with no paragraphs, references, or wrapping width.</summary>
    public THelpTopic()
    {
        paragraphs = null;
        numRefs = 0;
        crossRefs = null;
        _width = 0;
        _lastOffset = 0;
        _lastLine = int.MaxValue;
        _lastParagraph = null;
    }

    /// <summary>Appends the supplied reference object and increases the reference count.</summary>
    public void AddCrossRef(TCrossRef r)
    {
        var p = new TCrossRef[numRefs + 1];
        if (numRefs > 0 && crossRefs != null)
            Array.Copy(crossRefs, p, numRefs);
        crossRefs = p;
        crossRefs[numRefs] = r;
        numRefs++;
    }

    /// <summary>Appends the supplied paragraph to the topic and clears its next link.</summary>
    public void AddParagraph(TParagraph p)
    {
        _refParagraph = null;
        if (paragraphs == null)
        {
            paragraphs = p;
        }
        else
        {
            var pp = paragraphs;
            while (pp.next != null) pp = pp.next;
            pp.next = p;
        }
        p.next = null;
    }

    /// <summary>Resolves a zero-based reference index into its wrapped text position, link length, and destination context. Line positions are one-based for nonzero text offsets.</summary>
    public void GetCrossRef(int i, ref TPoint loc, out byte length, out int @ref)
    {
        int paraOffset = 0, curOffset = 0, oldOffset = 0;
        int line = 0;
        TCrossRef c = crossRefs?[i]
            ?? throw new InvalidOperationException("The requested help cross-reference is not initialized.");
        int offset = c.offset;
        var p = paragraphs;
        if (_refParagraph != null && offset >= _refParaOffset + _refCurOffset)
        {
            p = _refParagraph;
            paraOffset = _refParaOffset;
            curOffset = _refCurOffset;
            line = _refLine;
        }
        char[] lbuf = _scratch ??= new char[LineBufLen];
        // Up to and including the line that starts at the offset: a link may be a line's first text. The offsets are
        // zero-based (svhc, TCrossRef), so stopping before that line put such a link on the line before.
        while (p != null && paraOffset + curOffset <= offset)
        {
            oldOffset = paraOffset + curOffset;
            _refParagraph = p;
            _refParaOffset = paraOffset;
            _refCurOffset = curOffset;
            _refLine = line;
            WrapText(p.chars, p.size, ref curOffset, p.wrap, lbuf);
            line++;
            if (curOffset >= p.size)
            {
                paraOffset += p.size;
                p = p.next;
                curOffset = 0;
            }
        }
        loc.x = offset - oldOffset;
        loc.y = line;
        length = c.length;
        @ref = c.@ref;
    }

    /// <summary>Copies a one-based wrapped line into the supplied NUL-terminated byte buffer, replacing characters above U+00FF with question marks; returns that buffer.</summary>
    public byte[] GetLine(int line, byte[] buffer)
    {
        var charBuffer = new char[buffer.Length];
        GetLine(line, charBuffer);
        int len = CharLen(charBuffer);
        int copy = Math.Min(len, buffer.Length > 0 ? buffer.Length - 1 : 0);
        for (int i = 0; i < copy; i++)
            buffer[i] = charBuffer[i] <= 0xFF ? (byte)charBuffer[i] : (byte)'?';
        if (buffer.Length > 0) buffer[copy] = 0;
        return buffer;
    }

    /// <summary>Copies a one-based wrapped line into the supplied NUL-terminated UTF-16 buffer; truncates to capacity and returns the buffer, empty if the line is absent.</summary>
    public char[] GetLine(int line, char[] buffer)
    {
        int offset;
        TParagraph? p;

        if (_lastLine < line)
        {
            int i = line;
            line -= _lastLine;
            _lastLine = i;
            offset = _lastOffset;
            p = _lastParagraph;
        }
        else
        {
            p = paragraphs;
            offset = 0;
            _lastLine = line;
        }
        if (buffer.Length > 0) buffer[0] = '\0';
        while (p != null)
        {
            while (offset < p.size)
            {
                line--;
                int len = WrapText(p.chars, p.size, ref offset, p.wrap, buffer);
                if (line == 0)
                {
                    _lastOffset = offset;
                    _lastParagraph = p;
                    return buffer;
                }
                _ = len; // upstream truncates via strncpy; we already cap.
            }
            p = p.next;
            offset = 0;
        }
        if (buffer.Length > 0) buffer[0] = '\0';
        return buffer;
    }

    /// <summary>Returns the number of cross-reference slots available for navigation.</summary>
    public int GetNumCrossRefs() => numRefs;

    /// <summary>Counts displayed lines using each paragraph's wrapping flag and the current width.</summary>
    public int NumLines()
    {
        int lines = 0;
        var p = paragraphs;
        while (p != null)
        {
            int offset = 0;
            while (offset < p.size)
            {
                lines++;
                WrapText(p.chars, p.size, ref offset, p.wrap, _scratch ??= new char[LineBufLen]);
            }
            p = p.next;
        }
        return lines;
    }

    /// <summary>Replaces a reference at a nonnegative zero-based index; indices at or above the count are ignored.</summary>
    public void SetCrossRef(int i, TCrossRef r)
    {
        if (i >= 0 && i < numRefs && crossRefs != null) crossRefs[i] = r;
    }

    /// <summary>Resizes the reference array to a nonnegative count, preserving the common prefix and leaving new slots null.</summary>
    public void SetNumCrossRefs(int i)
    {
        if (numRefs == i) return;
        var p = new TCrossRef[i];
        if (numRefs > 0)
        {
            int copy = Math.Min(i, numRefs);
            if (crossRefs != null)
                Array.Copy(crossRefs, p, copy);
        }
        crossRefs = p;
        numRefs = i;
    }

    /// <summary>Sets the wrapping width in UTF-16 code units; nonpositive values disable width-based wrapping.</summary>
    public void SetWidth(int aWidth)
    {
        // Positions inside lines of another width are no places to go on from.
        if (aWidth != _width) _lastLine = int.MaxValue;
        _refParagraph = null;
        _width = aWidth;
    }

    // Returns the number of chars consumed; writes the line into lineBuf
    // (NUL-terminated within Length, with any trailing newline stripped).
    private int WrapText(char[] text, int size, ref int offset, bool wrap, char[] lineBuf)
    {
        // Defensive: clamp size to actual array length so text[i] is always
        // within bounds. Handles the case where p.size > p.text.Length.
        if (text == null) text = Array.Empty<char>();
        if (size > text.Length) size = text.Length;
        // Guard against exhausted or empty input (callers use while(offset<p.size)
        // but protect defensively to avoid zero-advance infinite loops).
        if (size <= 0 || offset >= size)
        {
            if (lineBuf.Length > 0) lineBuf[0] = '\0';
            return 0;
        }

        int i = ScanForNewline(text, offset);
        if (i + offset > size) i = size - offset;
        // Widths are cells (one per UTF-16 unit under the legacy profile): reach is the units of the cells that fit
        // the width, and a line never breaks inside a cluster.
        if (wrap && _width > 0 && LineCells(text, offset, i) >= _width)
        {
            int reach = WrapReach(text, offset, size, out bool all);
            i = offset + reach;
            if (all)
            {
                i = size;
            }
            else
            {
                // Crash fix: when i == size, text[i] is out of
                // bounds (text.Length == size). Clamp to the last valid index
                // before the backward word-boundary scan.
                if (i >= size) i = size - 1;
                while (i > offset && !IsBlank(text[i])) i--;
                if (i == offset)
                {
                    i = offset + reach;
                    while (i < size && !IsBlank(text[i])) i++;
                    if (i < size) i++;
                }
                else
                {
                    i++;
                }
            }
            if (i == offset) i = offset + Math.Max(reach, CellText.ClusterLength(text.AsSpan(0, size), offset));
            i -= offset;
        }
        TextToLine(text, offset, Math.Min(i, lineBuf.Length - 1), lineBuf);
        // Strip the trailing newline if present (mirrors upstream's CRLF
        // strip on the way out of wrapText).
        int len = CharLen(lineBuf);
        if (len > 0 && lineBuf[len - 1] == (byte)'\n')
            lineBuf[len - 1] = '\0';
        offset += Math.Min(i, lineBuf.Length - 1);
        return i;
    }

    // Cells of the units [offset, offset + count), a final line feed counting as one cell as it did in 1.2.
    private static int LineCells(char[] text, int offset, int count)
    {
        if (CellText.Legacy || count <= 0) return count;
        bool lf = text[offset + count - 1] == '\n';
        return CellText.Measure(text.AsSpan(offset, lf ? count - 1 : count)) + (lf ? 1 : 0);
    }

    // Units from offset that fit the width; all is set when the rest of the paragraph fits with room to spare
    // (the 1.2 case offset + width > size).
    private int WrapReach(char[] text, int offset, int size, out bool all)
    {
        if (CellText.Legacy)
        {
            all = offset + _width > size;
            return _width;
        }
        int reach = CellText.Fit(text.AsSpan(offset, size - offset), _width, out int used);
        all = reach == size - offset && used < _width;
        return reach;
    }

    private static int ScanForNewline(char[] p, int offset)
    {
        int limit = Math.Min(256, p.Length - offset);
        for (int j = 0; j < limit; j++)
            if (p[offset + j] == '\n') return j + 1;
        return 256;
    }

    private static void TextToLine(char[] text, int offset, int length, char[] line)
    {
        if (length < 0) length = 0;
        if (length > line.Length - 1) length = line.Length - 1;
        Array.Copy(text, offset, line, 0, length);
        line[length] = '\0';
    }

    private static bool IsBlank(char ch)
        => ch == ' ' || ch == '\t' || ch == '\n' || ch == '\r'
        || ch == '\v' || ch == '\f';

    private static int ByteLen(byte[] b)
    {
        for (int i = 0; i < b.Length; i++)
            if (b[i] == 0) return i;
        return b.Length;
    }

    private static int CharLen(char[] b)
    {
        for (int i = 0; i < b.Length; i++)
            if (b[i] == '\0') return i;
        return b.Length;
    }

    /// <inheritdoc />
    public override void Write(Opstream os)
    {
        WriteParagraphs(os);
        WriteCrossRefs(os);
    }

    /// <inheritdoc />
    public override object Read(Ipstream s)
    {
        ReadParagraphs(s);
        ReadCrossRefs(s);
        _width = 0;
        _lastLine = int.MaxValue;
        _refParagraph = null;
        return this;
    }

    private void ReadParagraphs(Ipstream s)
    {
        int i = (int)s.ReadInt();
        // Each paragraph needs at least its size and wrap fields: a damaged count fails here instead of reading on
        // past the end of the file for minutes.
        if (i < 0 || i > Remaining(s) / 6)
            throw new InvalidDataException("The help topic's paragraph count does not fit the file.");
        TParagraph? head = null;
        TParagraph? tail = null;
        while (i > 0)
        {
            ushort sz = s.ReadShort();
            int wrapInt = (int)s.ReadInt();
            if ((s.HelpFormatVersion == FormatV1Latin1 ? sz : sz * 2L) > Remaining(s))
                throw new InvalidDataException("A help paragraph does not fit the file.");
            var p = new TParagraph
            {
                size = sz,
                wrap = wrapInt != 0,
                chars = new char[sz],
            };
            if (s.HelpFormatVersion == FormatV1Latin1)
            {
                var bytes = new byte[sz];
                s.ReadBytes(bytes, sz);
                string text = s.HelpLegacyEncoding.Decode(bytes);
                p.chars = text.ToCharArray();
                p.size = checked((ushort)p.chars.Length);
            }
            else
            {
                for (int j = 0; j < sz; j++)
                    p.chars[j] = (char)s.Read16();
            }
            if (head == null)
                head = p;
            else if (tail != null)
                tail.next = p;
            tail = p;
            i--;
        }
        if (tail != null) tail.next = null;
        paragraphs = head;
    }

    private void ReadCrossRefs(Ipstream s)
    {
        numRefs = (int)s.ReadInt();
        // Each cross-reference takes nine bytes.
        if (numRefs < 0 || numRefs > Remaining(s) / 9)
            throw new InvalidDataException("The help topic's cross-reference count does not fit the file.");
        crossRefs = new TCrossRef[numRefs];
        for (int i = 0; i < numRefs; i++)
        {
            crossRefs[i] = new TCrossRef
            {
                @ref = (int)s.ReadInt(),
                offset = (int)s.ReadInt(),
                length = s.ReadByte(),
            };
        }
    }

    private static long Remaining(Ipstream s)
        => s.Buffer.CanSeek ? s.Buffer.Length - s.Buffer.Position : long.MaxValue;

    private void WriteParagraphs(Opstream s)
    {
        int count = 0;
        for (var p = paragraphs; p != null; p = p.next) count++;
        s.WriteInt((uint)count);
        for (var p = paragraphs; p != null; p = p.next)
        {
            int size = p.size;
            char[] chars = p.chars ?? Array.Empty<char>();
            if (size > chars.Length)
                size = chars.Length;
            if (s.HelpFormatVersion == FormatV1Latin1)
            {
                string text = new string(chars, 0, size);
                for (int i = 0; i < text.Length; i++)
                {
                    if (!s.HelpLegacyEncoding.TryEncodeChar(text[i], out _))
                    {
                        throw new InvalidOperationException(
                            $"Help v1 text contains character U+{(int)text[i]:X4} " +
                            $"that cannot be encoded as '{s.HelpLegacyEncoding.Name}'.");
                    }
                }

                byte[] bytes;
                try
                {
                    bytes = s.HelpLegacyEncoding.Encode(text);
                }
                catch (EncoderFallbackException ex)
                {
                    throw new InvalidOperationException(
                        $"Help v1 text contains a character that cannot be encoded as '{s.HelpLegacyEncoding.Name}'. {ex.Message}",
                        ex);
                }
                if (bytes.Length > ushort.MaxValue)
                    throw new InvalidOperationException("Help v1 paragraph is too long after legacy encoding.");

                s.WriteShort((ushort)bytes.Length);
                s.WriteInt((uint)(p.wrap ? 1 : 0));
                s.WriteBytes(bytes, bytes.Length);
            }
            else
            {
                s.WriteShort((ushort)size);
                s.WriteInt((uint)(p.wrap ? 1 : 0));
                for (int i = 0; i < size; i++)
                    s.Write16(chars[i]);
            }
        }
    }

    private void WriteCrossRefs(Opstream s)
    {
        s.WriteInt((uint)numRefs);
        if (crossRefHandler == NotAssigned)
        {
            for (int i = 0; i < numRefs; i++)
            {
                TCrossRef c = crossRefs?[i]
                    ?? throw new InvalidOperationException("A help cross-reference is not initialized.");
                s.WriteInt((uint)c.@ref);
                s.WriteInt((uint)c.offset);
                s.WriteByte(c.length);
            }
        }
        else
        {
            for (int i = 0; i < numRefs; i++)
            {
                TCrossRef c = crossRefs?[i]
                    ?? throw new InvalidOperationException("A help cross-reference is not initialized.");
                crossRefHandler(s, c.@ref);
                s.WriteInt((uint)c.offset);
                s.WriteByte(c.length);
            }
        }
    }

    /// <summary>No-op sentinel indicating that cross-reference targets use the default numeric writer.</summary>
    public static void NotAssigned(Opstream _, int __) { }
}
