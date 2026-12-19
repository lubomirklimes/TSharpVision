using System.Globalization;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.FontDesigner.Import;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Formats;

/// <summary>
/// PNG glyph atlases (for machines: glyph pixels only, optionally with a metadata sidecar) and specimens (for people:
/// grid and labels, export only). See docs/font-designer-cli.md.
/// </summary>
internal static class AtlasCodec
{
    private const uint Opaque = 0xFF000000u, Transparent = 0x00000000u;

    /// <exception cref="ConversionRefusedException">The layout is invalid, the image too large, or the order cannot be resolved.</exception>
    public static ExportResult Export(TvfFont font, GlyphOrderSpec order, AtlasLayout layout, bool metadata)
    {
        if (layout.Problem() is { } problem) throw new ConversionRefusedException($"Atlas: {problem}.");
        if (layout.CellWidth != font.Width || layout.CellHeight != font.Height)
            throw new ConversionRefusedException($"Atlas: the cell {layout.CellWidth}x{layout.CellHeight} is not the font's {font.Width}x{font.Height}.");
        GlyphSlots slots = order.Resolve(font);
        long width = layout.ImageWidth, height = layout.ImageHeight(slots.Count);
        if (PngCodec.SizeProblem(width, height) is { } size)
            throw new ConversionRefusedException($"Atlas: {size}; use fewer columns, a smaller scale or less spacing.");

        uint paper = layout.Paper is int p ? Opaque | (uint)p : Transparent, ink = Opaque | (uint)layout.Ink;
        var pixels = new uint[width * height];
        Array.Fill(pixels, paper);
        int s = layout.Scale;
        for (int slot = 0; slot < slots.Count; slot++)
        {
            TvfGlyph glyph = slots.Glyph(font, slot);
            (long ox, long oy) = layout.Origin(slot);
            for (int y = 0; y < glyph.Height; y++)
                for (int x = 0; x < glyph.Width; x++)
                {
                    if (!glyph[x, y]) continue;
                    for (int dy = 0; dy < s; dy++)
                        Array.Fill(pixels, ink, (int)((oy + y * s + dy) * width + ox + x * s), s);
                }
        }
        byte[] png = PngCodec.Encode((int)width, (int)height, pixels, alpha: layout.Paper == null);

        var report = new ConversionReport("export", FontFormat.Atlas);
        slots.Report(font, report, order, metadata);
        report.Exact("atlas-layout", $"{layout.Columns} columns of {layout.CellWidth}x{layout.CellHeight} cells at scale {layout.Scale}, "
            + $"spacing {layout.Spacing}, margin {layout.Margin}, ink #{InterchangeMetadata.Color(layout.Ink)} on "
            + (layout.Paper is int paperRgb ? $"#{InterchangeMetadata.Color(paperRgb)}" : "transparent paper")
            + $": an image of {width}x{height} pixels.");
        byte[]? sidecar = metadata ? InterchangeMetadata.Of(font, slots, order, null, layout, png).ToBytes() : null;
        return new ExportResult(png, sidecar, report);
    }

    // ---- Specimen ---------------------------------------------------------------------------------------------------

    private const uint SpecimenPaper = 0xFFFFFFFFu, SpecimenGrid = 0xFF808080u, SpecimenCell = 0xFFE4E4E4u, SpecimenInk = 0xFF000000u,
        SpecimenText = 0xFF303030u;

    /// <summary>3x5 digits, one row per byte from the top, bit 2 leftmost.</summary>
    private static readonly Dictionary<char, byte[]> Digits = new()
    {
        ['0'] = [7, 5, 5, 5, 7], ['1'] = [2, 6, 2, 2, 7], ['2'] = [7, 1, 7, 4, 7], ['3'] = [7, 1, 3, 1, 7],
        ['4'] = [5, 5, 7, 1, 1], ['5'] = [7, 4, 7, 1, 7], ['6'] = [7, 4, 7, 5, 7], ['7'] = [7, 1, 1, 2, 2],
        ['8'] = [7, 5, 7, 5, 7], ['9'] = [7, 5, 7, 1, 7], ['A'] = [2, 5, 7, 5, 5], ['B'] = [6, 5, 6, 5, 6],
        ['C'] = [3, 4, 4, 4, 3], ['D'] = [6, 5, 5, 5, 6], ['E'] = [7, 4, 6, 4, 7], ['F'] = [7, 4, 6, 4, 4],
        ['U'] = [5, 5, 5, 5, 7], ['+'] = [0, 2, 7, 2, 0],
    };

    /// <summary>A picture of the glyphs for people: a grid, a gray background per cell and hexadecimal labels. It cannot be imported.</summary>
    /// <exception cref="ConversionRefusedException">Invalid columns or scale, the image too large, or the order cannot be resolved.</exception>
    public static ExportResult Specimen(TvfFont font, GlyphOrderSpec order, int columns, int scale)
    {
        if (columns is < 1 or > AtlasLayout.MaxColumns) throw new ConversionRefusedException($"Specimen: the column count must be 1-{AtlasLayout.MaxColumns}.");
        if (scale is < 1 or > AtlasLayout.MaxScale) throw new ConversionRefusedException($"Specimen: the scale must be 1-{AtlasLayout.MaxScale}.");
        GlyphSlots slots = order.Resolve(font);
        int rows = (slots.Count + columns - 1) / columns;
        string[] labels = [.. Enumerable.Range(0, rows).Select(row => Label(font, order, slots, row * columns))];

        int d = 1 + scale / 4; // label pixel size
        int labelWidth = (labels.Max(l => l.Length) * 4 + 3) * d, headerHeight = 8 * d;
        int cellWidth = font.Width * scale, cellHeight = font.Height * scale;
        long width = labelWidth + 1 + (long)columns * (cellWidth + 1), height = headerHeight + 1 + (long)rows * (cellHeight + 1);
        if (PngCodec.SizeProblem(width, height) is { } size)
            throw new ConversionRefusedException($"Specimen: {size}; use fewer columns or a smaller scale.");

        var canvas = new Canvas((int)width, (int)height);
        canvas.Fill(0, 0, canvas.Width, canvas.Height, SpecimenPaper);
        int gridLeft = labelWidth, gridTop = headerHeight;
        int usedColumns = Math.Min(columns, slots.Count);
        for (int slot = 0; slot < slots.Count; slot++)
        {
            int col = slot % columns, row = slot / columns;
            int left = gridLeft + col * (cellWidth + 1), top = gridTop + row * (cellHeight + 1);
            // The grid lines around the cell; neighbors share them.
            canvas.Fill(left, top, cellWidth + 2, 1, SpecimenGrid);
            canvas.Fill(left, top + cellHeight + 1, cellWidth + 2, 1, SpecimenGrid);
            canvas.Fill(left, top, 1, cellHeight + 2, SpecimenGrid);
            canvas.Fill(left + cellWidth + 1, top, 1, cellHeight + 2, SpecimenGrid);
            canvas.Fill(left + 1, top + 1, cellWidth, cellHeight, SpecimenCell);
            TvfGlyph glyph = slots.Glyph(font, slot);
            for (int y = 0; y < glyph.Height; y++)
                for (int x = 0; x < glyph.Width; x++)
                    if (glyph[x, y]) canvas.Fill(left + 1 + x * scale, top + 1 + y * scale, scale, scale, SpecimenInk);
        }
        for (int col = 0; col < usedColumns; col++)
        {
            string text = col.ToString("X", CultureInfo.InvariantCulture);
            int textWidth = (text.Length * 4 - 1) * d;
            canvas.Text(gridLeft + 1 + col * (cellWidth + 1) + (cellWidth - textWidth) / 2, d * 2, text, d);
        }
        for (int row = 0; row < rows; row++)
            canvas.Text(d, gridTop + 1 + row * (cellHeight + 1) + Math.Max(0, (cellHeight - 5 * d) / 2), labels[row], d);

        byte[] png = PngCodec.Encode(canvas.Width, canvas.Height, canvas.Pixels, alpha: false);
        var report = new ConversionReport("export", FontFormat.Specimen);
        report.Exact("bitmaps", $"{slots.Count} glyph bitmaps of {font.Width}x{font.Height} drawn at scale {scale}, {columns} to a row, "
            + $"in {order.Describe()} order: an image of {width}x{height} pixels.");
        if (slots.Filled > 0) report.Transformed("blank-fillers", $"{slots.Filled} slots without a glyph are drawn blank.");
        IReadOnlyList<int> omitted = slots.Omitted(font);
        if (omitted.Count > 0)
            report.Lost("omitted-glyphs", $"{omitted.Count} glyphs are in no slot of the order {order.Describe()} and are not drawn.");
        report.Unsupported("specimen", "A specimen is a picture for people, with a grid and labels; it cannot be imported. "
            + "Export an atlas to read the glyphs back.");
        return new ExportResult(png, null, report);
    }

    /// <summary>The label of a specimen row: the glyph ID, the legacy code or the scalar of its first slot.</summary>
    private static string Label(TvfFont font, GlyphOrderSpec order, GlyphSlots slots, int slot)
    {
        switch (order.Kind)
        {
            case GlyphOrderKind.GlyphIds:
                return (slots.Ids[slot] ?? slot).ToString("X", CultureInfo.InvariantCulture);
            case GlyphOrderKind.LegacyMap:
                return slot.ToString("X2", CultureInfo.InvariantCulture);
            default:
            {
                IReadOnlyList<int> scalars = order.Scalars ?? [.. font.Unicode.Keys];
                return "U+" + scalars[slot].ToString("X4", CultureInfo.InvariantCulture);
            }
        }
    }

    private sealed class Canvas(int width, int height)
    {
        public int Width { get; } = width;

        public int Height { get; } = height;

        public uint[] Pixels { get; } = new uint[(long)width * height];

        public void Fill(int left, int top, int w, int h, uint color)
        {
            int x0 = Math.Max(0, left), y0 = Math.Max(0, top), x1 = Math.Min(Width, left + w), y1 = Math.Min(Height, top + h);
            for (int y = y0; y < y1; y++)
                if (x1 > x0) Array.Fill(Pixels, color, y * Width + x0, x1 - x0);
        }

        public void Text(int left, int top, string text, int d)
        {
            foreach (char c in text)
            {
                if (Digits.TryGetValue(c, out byte[]? rows))
                    for (int y = 0; y < 5; y++)
                        for (int x = 0; x < 3; x++)
                            if ((rows[y] & (4 >> x)) != 0) Fill(left + x * d, top + y * d, d, d, SpecimenText);
                left += 4 * d;
            }
        }
    }

    // ---- Import -----------------------------------------------------------------------------------------------------

    /// <exception cref="ConversionRefusedException">Not a PNG, a sidecar that does not fit, missing measures, or pixels that are not two-color.</exception>
    public static InterchangeResult Import(ReadOnlySpan<byte> data, string sourceName, InterchangeRequest request)
    {
        if (request.Threshold is < 0 or > 255) throw new ConversionRefusedException("Atlas: the threshold must be 0-255.");
        return request.Metadata is { } sidecar
            ? WithSidecar(data, sidecar, request)
            : WithoutSidecar(data, sourceName, request);
    }

    private static InterchangeResult WithSidecar(ReadOnlySpan<byte> data, byte[] sidecar, InterchangeRequest request)
    {
        InterchangeMetadata metadata = InterchangeMetadata.Parse(sidecar, request.MetadataName);
        AtlasLayout layout = metadata.Atlas
            ?? throw new ConversionRefusedException($"{request.MetadataName}: this sidecar describes a raw file, not an atlas.");
        if (InterchangeMetadata.Sha256(data) != metadata.DataSha256)
            throw new ConversionRefusedException($"{request.MetadataName}: the SHA-256 of the atlas does not match; "
                + "the atlas and the sidecar do not belong together (was the image edited or saved again?).");
        PngImage image = PngCodec.Decode(data);
        int slotCount = metadata.Slots.Length;
        long wantWidth = layout.ImageWidth, wantHeight = layout.ImageHeight(slotCount);
        if (image.Width != wantWidth || image.Height != wantHeight)
            throw new ConversionRefusedException($"Atlas: the image is {image.Width}x{image.Height} pixels; its sidecar describes {wantWidth}x{wantHeight}.");

        uint ink = Opaque | (uint)layout.Ink;
        uint? paper = layout.Paper is int p ? Opaque | (uint)p : null;
        int? threshold = request.Threshold;
        bool inkDarker = paper is uint pp && Luma(ink) < Luma(pp);
        int converted = 0;
        Func<uint, bool> classify = pixel =>
        {
            if (pixel == ink) return true;
            if (paper is uint opaquePaper ? pixel == opaquePaper : pixel >> 24 == 0) return false;
            if (threshold is not int t)
                throw new ConversionRefusedException($"Atlas: a pixel is #{pixel:X8}, neither the ink nor the paper of the sidecar. "
                    + "Give a threshold to convert it.");
            converted++;
            if (paper == null) return pixel >> 24 >= t;
            return inkDarker ? Level(pixel) < t : Level(pixel) >= t;
        };
        TvfGlyph[] glyphs = ReadCells(image, slotCount, layout.Columns, layout.Margin, layout.Margin, layout.Spacing, layout.Scale,
            layout.CellWidth, layout.CellHeight, classify);
        TvfFont font = metadata.Rebuild(slot => glyphs[slot], slotCount);

        var report = new ConversionReport("import", FontFormat.Atlas);
        report.Exact("bitmaps", $"{slotCount} slots of {font.Width}x{font.Height}, read as the sidecar describes.");
        if (converted > 0)
            report.Transformed("threshold", $"{converted} pixels that were neither ink nor paper were thresholded at {threshold}.");
        report.Exact("glyph-ids", $"{font.Glyphs.Count} glyph IDs from the sidecar.");
        report.Exact("baseline", $"The baseline ({font.Baseline}) from the sidecar.");
        report.Exact("unicode", $"{font.Unicode.Count} Unicode entries from the sidecar.");
        report.Exact("legacy-maps", $"{font.LegacyMaps.Count} legacy maps from the sidecar.");
        report.Exact("font-metadata", "Family, description, source and attribution from the sidecar.");
        return new InterchangeResult(font, report);
    }

    private static InterchangeResult WithoutSidecar(ReadOnlySpan<byte> data, string sourceName, InterchangeRequest request)
    {
        if (request.Width is not int cellWidth || request.Height is not int cellHeight)
            throw new ConversionRefusedException("Atlas: the atlas does not store the glyph cell; give its width and height, "
                + "or the metadata sidecar.");
        if (cellWidth is < 1 or > TvfFormat.MaxSide || cellHeight is < 1 or > TvfFormat.MaxSide)
            throw new ConversionRefusedException($"Atlas: the cell must be 1-{TvfFormat.MaxSide} pixels across and down.");
        if (request.Baseline is not int baseline) throw new ConversionRefusedException("Atlas: the atlas does not store the baseline; give --baseline.");
        if (baseline < 1 || baseline > cellHeight) throw new ConversionRefusedException($"Atlas: the baseline must be 1-{cellHeight}.");
        int scale = request.Scale, spacing = request.Spacing;
        if (scale is < 1 or > AtlasLayout.MaxScale) throw new ConversionRefusedException($"Atlas: the scale must be 1-{AtlasLayout.MaxScale}.");
        if (spacing < 0 || request.OffsetX < 0 || request.OffsetY < 0 || request.Columns < 0 || request.Count < 0)
            throw new ConversionRefusedException("Atlas: spacing, offsets, columns and count cannot be negative.");

        PngImage image = PngCodec.Decode(data);
        long stepX = (long)cellWidth * scale + spacing, stepY = (long)cellHeight * scale + spacing;
        long columns = request.Columns > 0 ? request.Columns : Math.Max(0, (image.Width - request.OffsetX + spacing) / stepX);
        long rowsFit = Math.Max(0, (image.Height - request.OffsetY + spacing) / stepY);
        long count = request.Count > 0 ? request.Count : columns * rowsFit;
        if (columns == 0 || count == 0)
            throw new ConversionRefusedException($"Atlas: not one cell of {cellWidth}x{cellHeight} at scale {scale} fits in the image of {image.Width}x{image.Height} pixels.");
        if (count > TvfFormat.MaxGlyphs) throw new ConversionRefusedException($"Atlas: {count} cells are more than the {TvfFormat.MaxGlyphs} glyphs of a TVF.");
        if (columns > AtlasLayout.MaxColumns) throw new ConversionRefusedException($"Atlas: the column count must be 1-{AtlasLayout.MaxColumns}.");
        int n = (int)count, cols = (int)columns;
        for (int slot = 0; slot < n; slot++)
        {
            long x = request.OffsetX + slot % cols * stepX, y = request.OffsetY + slot / cols * stepY;
            if (x + (long)cellWidth * scale > image.Width || y + (long)cellHeight * scale > image.Height)
                throw new ConversionRefusedException($"Atlas: cell {slot} (column {slot % cols}, row {slot / cols}) goes beyond the image of "
                    + $"{image.Width}x{image.Height} pixels. Check the cell, scale, spacing, offset, columns and count.");
        }

        // Every value inside the cells; fully transparent pixels count as one.
        var values = new SortedSet<uint>();
        bool anyTransparency = false;
        for (int slot = 0; slot < n; slot++)
        {
            long ox = request.OffsetX + slot % cols * stepX, oy = request.OffsetY + slot / cols * stepY;
            for (long y = oy; y < oy + (long)cellHeight * scale; y++)
                for (long x = ox; x < ox + (long)cellWidth * scale; x++)
                {
                    uint pixel = Normal(image.Argb[y * image.Width + x]);
                    if (pixel >> 24 != 0xFF) anyTransparency = true;
                    if (values.Count <= 256) values.Add(pixel);
                }
        }

        var report = new ConversionReport("import", FontFormat.Atlas);
        Func<uint, bool> classify;
        AtlasInk mode = request.Ink;
        if (request.Threshold is int t)
        {
            bool byAlpha = mode == AtlasInk.Alpha || mode == AtlasInk.Auto && anyTransparency;
            classify = byAlpha ? pixel => pixel >> 24 >= t
                : mode == AtlasInk.Light ? pixel => Level(pixel) >= t
                : pixel => Level(pixel) < t;
            report.Transformed("threshold", $"Pixels were thresholded at {t}: "
                + (byAlpha ? $"alpha {t} or more is ink." : mode == AtlasInk.Light ? $"a level of {t} or more is ink." : $"a level below {t} is ink."));
        }
        else
        {
            if (values.Count > 2)
                throw new ConversionRefusedException($"Atlas: the cells hold {(values.Count > 256 ? "more than 256" : values.Count.ToString(CultureInfo.InvariantCulture))} "
                    + "colors; the atlas is not two-color. Give a threshold (0-255) to convert it.");
            uint[] two = [.. values];
            if (mode == AtlasInk.Alpha)
            {
                foreach (uint v in two)
                    if (v >> 24 is not (0 or 0xFF))
                        throw new ConversionRefusedException($"Atlas: a pixel has alpha {v >> 24}; with ink by alpha only opaque and fully "
                            + "transparent pixels are allowed. Give a threshold to convert it.");
                classify = pixel => pixel >> 24 == 0xFF;
                report.Defaulted("ink", "Opaque pixels are ink, transparent ones paper.");
            }
            else if (two.Length == 1)
            {
                classify = _ => false;
                report.Defaulted("ink", $"The cells hold one color only (#{two[0]:X8}); every glyph is read as paper (blank).");
            }
            else
            {
                uint inkValue;
                if (mode == AtlasInk.Auto && Array.IndexOf(two, Transparent) >= 0) inkValue = two[0] == Transparent ? two[1] : two[0];
                else
                {
                    int a = Level1000(two[0]), b = Level1000(two[1]);
                    if (a == b)
                        throw new ConversionRefusedException($"Atlas: the colors #{two[0]:X8} and #{two[1]:X8} are equally light; "
                            + "ink cannot be told from paper. Give a threshold.");
                    bool firstDarker = a < b;
                    inkValue = (mode == AtlasInk.Light) == firstDarker ? two[1] : two[0];
                }
                classify = pixel => pixel == inkValue;
                uint paperValue = two[0] == inkValue ? two[1] : two[0];
                report.Defaulted("ink", $"#{inkValue:X8} is ink and #{paperValue:X8} paper "
                    + $"({(mode == AtlasInk.Auto && paperValue == Transparent ? "transparent paper" : mode == AtlasInk.Light ? "the lighter color" : "the darker color")} is ink).");
            }
        }
        TvfGlyph[] glyphs = ReadCells(image, n, cols, request.OffsetX, request.OffsetY, spacing, scale, cellWidth, cellHeight,
            pixel => classify(Normal(pixel)));

        string name = BitmapImport.Printable(sourceName);
        TvfFont font = FontBuilding.Create(cellWidth, cellHeight, baseline,
            new TvfMetadata(FontInterchange.FamilyFrom(sourceName), Source: $"Imported from {name} as a PNG atlas"),
            glyphs.Take(n).Select((glyph, i) => KeyValuePair.Create(i, glyph)), sourceWidth: cellWidth, sourceHeight: cellHeight);
        report.Exact("bitmaps", $"{n} glyph bitmaps of {cellWidth}x{cellHeight}, {cols} to a row at scale {scale}, spacing {spacing}, "
            + $"from ({request.OffsetX}, {request.OffsetY}).");
        report.Defaulted("glyph-ids", $"The atlas has no glyph IDs; glyphs are numbered 0-{n - 1} by cell.");
        report.Defaulted("baseline", $"The atlas has no baseline; {baseline} as given.");
        report.Unresolved("unicode", "The atlas has no Unicode; apply a mapping profile.");
        return new InterchangeResult(font, report);
    }

    /// <summary>Fully transparent pixels are one value, whatever their color.</summary>
    private static uint Normal(uint pixel) => pixel >> 24 == 0 ? Transparent : pixel;

    private static int Luma(uint pixel) => 299 * (int)((pixel >> 16) & 0xFF) + 587 * (int)((pixel >> 8) & 0xFF) + 114 * (int)(pixel & 0xFF);

    /// <summary>The lightness over white, 0-255000.</summary>
    private static int Level1000(uint pixel)
    {
        long a = pixel >> 24;
        return (int)((Luma(pixel) * a + 255000L * (255 - a)) / 255);
    }

    /// <summary>The lightness over white, 0-255.</summary>
    private static int Level(uint pixel) => Level1000(pixel) / 1000;

    /// <summary>The glyphs of the cells; every scale block has to be one value.</summary>
    private static TvfGlyph[] ReadCells(PngImage image, int count, int columns, int left, int top, int spacing, int scale,
        int cellWidth, int cellHeight, Func<uint, bool> isInk)
    {
        var glyphs = new TvfGlyph[count];
        long stepX = (long)cellWidth * scale + spacing, stepY = (long)cellHeight * scale + spacing;
        for (int slot = 0; slot < count; slot++)
        {
            long ox = left + slot % columns * stepX, oy = top + slot / columns * stepY;
            var ink = new bool[cellWidth * cellHeight];
            for (int y = 0; y < cellHeight; y++)
                for (int x = 0; x < cellWidth; x++)
                {
                    bool? block = null;
                    for (int dy = 0; dy < scale; dy++)
                        for (int dx = 0; dx < scale; dx++)
                        {
                            bool pixel = isInk(image.Argb[(oy + y * scale + dy) * image.Width + ox + x * scale + dx]);
                            if (block is bool first && first != pixel)
                                throw new ConversionRefusedException($"Atlas: cell {slot} has a {scale}x{scale} block at pixel ({x}, {y}) that is "
                                    + "part ink and part paper. The scale or the offset is wrong, or the image was resampled.");
                            block = pixel;
                        }
                    ink[y * cellWidth + x] = block == true;
                }
            glyphs[slot] = TvfGlyph.Create(cellWidth, cellHeight, (x, y) => ink[y * cellWidth + x]);
        }
        return glyphs;
    }
}
