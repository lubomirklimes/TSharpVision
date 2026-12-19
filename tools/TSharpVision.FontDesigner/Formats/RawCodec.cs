using TSharpVision.FontDesigner.Import;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Formats;

/// <summary>
/// Glyph bitmaps without a header: glyph by glyph (what the <c>rows</c> import profile reads) or scanline by scanline
/// (the GEM form layout), bit 7 or bit 0 leftmost, optionally with a metadata sidecar. See docs/font-designer-cli.md.
/// </summary>
internal static class RawCodec
{
    /// <exception cref="ConversionRefusedException">An offset, word padding without scanlines, or an order that cannot be resolved.</exception>
    public static ExportResult Export(TvfFont font, GlyphOrderSpec order, RawLayout layout, bool metadata)
    {
        if (layout.Offset != 0) throw new ConversionRefusedException("RAW: an export starts at offset 0; an offset only applies to imports.");
        if (layout.WordPadded && !layout.Scanline)
            throw new ConversionRefusedException("RAW: padding to 16 bits applies to the scanline layout only.");
        GlyphSlots slots = order.Resolve(font);
        byte[] data = layout.Scanline ? Scanlines(font, slots, layout.WordPadded) : GlyphRows(font, slots);
        if (layout.LeastSignificantFirst)
            for (int i = 0; i < data.Length; i++) data[i] = Reversed(data[i]);

        var report = new ConversionReport("export", FontFormat.Raw);
        slots.Report(font, report, order, metadata);
        report.Exact("raw-layout", $"{layout.Describe()}: {data.Length} bytes.");
        if (!layout.Scanline && !layout.LeastSignificantFirst && order.Kind == GlyphOrderKind.GlyphIds && slots.IsIdentity && !metadata)
            report.Exact("import-hint", $"--import rows <file> <output.tvf> --shape {font.Width}x{font.Height}x{slots.Count} "
                + $"--baseline {font.Baseline} reads it back.");
        byte[]? sidecar = metadata ? InterchangeMetadata.Of(font, slots, order, layout, null, data).ToBytes() : null;
        return new ExportResult(data, sidecar, report);
    }

    private static byte[] GlyphRows(TvfFont font, GlyphSlots slots)
    {
        int each = TvfGlyph.GetRowBytes(font.Width) * font.Height;
        var data = new byte[(long)each * slots.Count];
        for (int slot = 0; slot < slots.Count; slot++)
            slots.Glyph(font, slot).Rows.CopyTo(data.AsSpan(slot * each, each));
        return data;
    }

    private static long LineBytes(int width, int count, bool wordPadded)
    {
        long bits = (long)width * count;
        return wordPadded ? (bits + 15) / 16 * 2 : (bits + 7) / 8;
    }

    private static byte[] Scanlines(TvfFont font, GlyphSlots slots, bool wordPadded)
    {
        int width = font.Width;
        long line = LineBytes(width, slots.Count, wordPadded);
        var data = new byte[line * font.Height];
        for (int slot = 0; slot < slots.Count; slot++)
        {
            TvfGlyph glyph = slots.Glyph(font, slot);
            long left = (long)slot * width;
            for (int y = 0; y < font.Height; y++)
                for (int x = 0; x < width; x++)
                    if (glyph[x, y])
                    {
                        long bit = left + x;
                        data[y * line + bit / 8] |= (byte)(0x80 >> (int)(bit % 8));
                    }
        }
        return data;
    }

    private static byte Reversed(int value)
    {
        value = ((value & 0xF0) >> 4) | ((value & 0x0F) << 4);
        value = ((value & 0xCC) >> 2) | ((value & 0x33) << 2);
        return (byte)(((value & 0xAA) >> 1) | ((value & 0x55) << 1));
    }

    /// <exception cref="ConversionRefusedException">A sidecar that does not fit, missing measures, or bytes that do not fit the layout.</exception>
    public static InterchangeResult Import(ReadOnlySpan<byte> data, string sourceName, InterchangeRequest request)
    {
        if (data.Length > TvfFormat.MaxFileBytes)
            throw new ConversionRefusedException($"RAW: the file is larger than {TvfFormat.MaxFileBytes / (1024 * 1024)} MiB.");
        return request.Metadata is { } sidecar ? WithSidecar(data, sidecar, request) : WithoutSidecar(data, sourceName, request);
    }

    private static InterchangeResult WithSidecar(ReadOnlySpan<byte> data, byte[] sidecar, InterchangeRequest request)
    {
        InterchangeMetadata metadata = InterchangeMetadata.Parse(sidecar, request.MetadataName);
        RawLayout layout = metadata.Raw
            ?? throw new ConversionRefusedException($"{request.MetadataName}: this sidecar describes an atlas, not a raw file.");
        if (InterchangeMetadata.Sha256(data) != metadata.DataSha256)
            throw new ConversionRefusedException($"{request.MetadataName}: the SHA-256 of the RAW file does not match; "
                + "the file and the sidecar do not belong together.");
        if (layout.WordPadded && !layout.Scanline)
            throw new ConversionRefusedException($"{request.MetadataName}: padding to 16 bits applies to the scanline layout only.");
        int width = metadata.Font.Width, height = metadata.Font.Height, count = metadata.Slots.Length;
        if (layout.Offset > data.Length)
            throw new ConversionRefusedException($"RAW: the offset {layout.Offset} is beyond the {data.Length} bytes of the file.");
        byte[] body = data[layout.Offset..].ToArray();
        if (layout.LeastSignificantFirst)
            for (int i = 0; i < body.Length; i++) body[i] = Reversed(body[i]);

        var glyphs = new TvfGlyph[count];
        if (!layout.Scanline)
        {
            int each = TvfGlyph.GetRowBytes(width) * height;
            long wanted = (long)each * count;
            if (body.Length != wanted)
                throw new ConversionRefusedException($"RAW: {count} glyphs of {width}x{height} are {wanted} bytes; after offset {layout.Offset} there are {body.Length}.");
            for (int slot = 0; slot < count; slot++)
            {
                try { glyphs[slot] = TvfGlyph.FromRows(width, height, body.AsSpan(slot * each, each)); }
                catch (ArgumentException) { throw new ConversionRefusedException($"RAW: slot {slot} has ink beyond {width} pixels."); }
            }
        }
        else
        {
            long line = LineBytes(width, count, layout.WordPadded), bits = (long)width * count;
            if (body.Length != line * height)
                throw new ConversionRefusedException($"RAW: {height} scanlines of {line} bytes are {line * height} bytes; after offset {layout.Offset} there are {body.Length}.");
            for (int y = 0; y < height; y++)
                for (long bit = bits; bit < line * 8; bit++)
                    if ((body[y * line + bit / 8] & (0x80 >> (int)(bit % 8))) != 0)
                        throw new ConversionRefusedException($"RAW: scanline {y} has ink after the last glyph.");
            for (int slot = 0; slot < count; slot++)
            {
                long left = (long)slot * width;
                glyphs[slot] = TvfGlyph.Create(width, height, (x, y) =>
                {
                    long bit = left + x;
                    return (body[y * line + bit / 8] & (0x80 >> (int)(bit % 8))) != 0;
                });
            }
        }
        TvfFont font = metadata.Rebuild(slot => glyphs[slot], count);

        var report = new ConversionReport("import", FontFormat.Raw);
        report.Exact("bitmaps", $"{count} slots of {width}x{height}, {layout.Describe()}, read as the sidecar describes.");
        report.Exact("glyph-ids", $"{font.Glyphs.Count} glyph IDs from the sidecar.");
        report.Exact("baseline", $"The baseline ({font.Baseline}) from the sidecar.");
        report.Exact("unicode", $"{font.Unicode.Count} Unicode entries from the sidecar.");
        report.Exact("legacy-maps", $"{font.LegacyMaps.Count} legacy maps from the sidecar.");
        report.Exact("font-metadata", "Family, description, source and attribution from the sidecar.");
        return new InterchangeResult(font, report);
    }

    private static InterchangeResult WithoutSidecar(ReadOnlySpan<byte> data, string sourceName, InterchangeRequest request)
    {
        if (request.Width is not int width || request.Height is not int height)
            throw new ConversionRefusedException("RAW: the file does not store the glyph cell; give its width and height "
                + "(--cell WxH), or the metadata sidecar.");
        if (request.Baseline is not int baseline) throw new ConversionRefusedException("RAW: the file does not store the baseline; give --baseline.");
        if (request.Count < 0) throw new ConversionRefusedException("RAW: the glyph count cannot be negative.");
        RawLayout layout = request.Raw;
        // Scanline padding can leave room for one more glyph than there is: the count is not to be guessed.
        if (layout.Scanline && request.Count == 0)
            throw new ConversionRefusedException("RAW: a scanline file does not show how many glyphs its lines hold; give --count.");
        TvfFont font;
        long tail;
        try
        {
            (font, tail) = BitmapImport.ImportRaw(data, new ImportShape(width, height, request.Count, baseline),
                layout.Scanline ? ImportLayout.GemForm : ImportLayout.Rows, layout.Offset,
                layout.LeastSignificantFirst ? BitOrder.LeastSignificantFirst : BitOrder.MostSignificantFirst, sourceName);
        }
        catch (FontImportException ex) { throw new ConversionRefusedException($"RAW: {ex.Message}"); }

        int count = font.Glyphs.Count;
        var report = new ConversionReport("import", FontFormat.Raw);
        report.Exact("bitmaps", $"{count} glyph bitmaps of {width}x{height}, "
            + $"{(layout.Scanline ? "scanline" : "glyph by glyph")}, bit {(layout.LeastSignificantFirst ? 0 : 7)} left, offset {layout.Offset}.");
        report.Defaulted("glyph-ids", $"The file has no glyph IDs; glyphs are numbered 0-{count - 1} by position.");
        report.Defaulted("baseline", $"The file has no baseline; {baseline} as given.");
        report.Unresolved("unicode", "The file has no Unicode; apply a mapping profile.");
        report.Normalized("legacy-map-raw", $"Positions 0-{Math.Min(count, 256) - 1} become the legacy map '{BitmapImport.RawMap}'.");
        if (tail > 0) report.Lost("unread-bytes", $"{tail} bytes after the last glyph are not read.");
        return new InterchangeResult(font, report);
    }
}
