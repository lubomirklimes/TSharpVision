using System.Buffers.Binary;
using System.IO.Compression;

namespace TSharpVision.FontDesigner.Formats;

/// <summary>A decoded PNG: <see cref="Argb"/> holds one 0xAARRGGBB value per pixel, row by row from the top.</summary>
internal sealed record PngImage(int Width, int Height, uint[] Argb);

/// <summary>
/// A small, bounded PNG encoder and decoder for atlases and specimens, with the BCL only. The encoder writes 8-bit RGB
/// or RGBA, filter 0 on every row and no ancillary chunks, so the same pixels always give the same bytes. The decoder
/// reads every non-interlaced PNG (bit depths 1-16, every color type, PLTE and tRNS), verifies every CRC, checks the
/// size before allocating and inflates exactly the expected number of bytes.
/// </summary>
/// <remarks>
/// Resource limits of the decoder, all checked before anything of the image's size is allocated: the file is at most
/// <see cref="MaxFileBytes"/> (64 MiB, and so is the compressed data, copied once); a side is at most
/// <see cref="MaxSide"/> and the image at most <see cref="MaxPixels"/> (64 Mi pixels, the pixels then take 256 MiB);
/// the inflated data is at most <see cref="MaxInflatedBytes"/> (256 MiB and a filter byte a row, so 16-bit RGBA is
/// limited to half the pixels) and never more than deflate's maximum ratio of the compressed size. The data is
/// inflated a row at a time, never past one byte more than expected, first to prove it is complete and valid and only
/// then into the pixels, so a damaged, truncated or overlong stream costs two row buffers, not the image.
/// </remarks>
internal static class PngCodec
{
    public const int MaxFileBytes = 64 * 1024 * 1024;
    public const int MaxSide = 16384;
    public const long MaxPixels = 64L * 1024 * 1024;
    private const int IdatChunk = 1024 * 1024;

    private static ReadOnlySpan<byte> Signature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static readonly uint[] CrcTable = MakeCrcTable();

    /// <summary>Why an image of this size cannot be written or read, or null.</summary>
    public static string? SizeProblem(long width, long height)
    {
        if (width < 1 || height < 1) return $"an image of {width}x{height} pixels is empty";
        if (width > MaxSide || height > MaxSide) return $"an image of {width}x{height} pixels is larger than {MaxSide}x{MaxSide}";
        if (width * height > MaxPixels) return $"an image of {width}x{height} pixels has more than {MaxPixels / (1024 * 1024)} Mi pixels";
        return null;
    }

    /// <summary>An 8-bit RGB (or RGBA when <paramref name="alpha"/>) PNG of 0xAARRGGBB pixels.</summary>
    /// <exception cref="ConversionRefusedException">The size is outside the limits.</exception>
    public static byte[] Encode(int width, int height, ReadOnlySpan<uint> argb, bool alpha)
    {
        if (SizeProblem(width, height) is { } problem) throw new ConversionRefusedException($"PNG: {problem}.");
        if (argb.Length != width * height) throw new ArgumentException($"{width}x{height} pixels are {width * height} values, not {argb.Length}.", nameof(argb));
        int channels = alpha ? 4 : 3, rowBytes = width * channels;
        byte[] raw = new byte[(long)(rowBytes + 1) * height]; // at most 64 Mi pixels of 4 bytes
        int at = 0;
        for (int y = 0; y < height; y++)
        {
            raw[at++] = 0; // filter: none
            for (int x = 0; x < width; x++)
            {
                uint p = argb[y * width + x];
                raw[at++] = (byte)(p >> 16);
                raw[at++] = (byte)(p >> 8);
                raw[at++] = (byte)p;
                if (alpha) raw[at++] = (byte)(p >> 24);
            }
        }
        byte[] compressed;
        using (var packed = new MemoryStream())
        {
            using (var zlib = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true)) zlib.Write(raw);
            compressed = packed.ToArray();
        }

        using var file = new MemoryStream();
        file.Write(Signature);
        Span<byte> header = stackalloc byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(header, (uint)width);
        BinaryPrimitives.WriteUInt32BigEndian(header[4..], (uint)height);
        header[8] = 8;
        header[9] = (byte)(alpha ? 6 : 2);
        header[10] = header[11] = header[12] = 0;
        WriteChunk(file, "IHDR"u8, header);
        for (int start = 0; start < compressed.Length; start += IdatChunk)
            WriteChunk(file, "IDAT"u8, compressed.AsSpan(start, Math.Min(IdatChunk, compressed.Length - start)));
        WriteChunk(file, "IEND"u8, []);
        return file.ToArray();
    }

    private static void WriteChunk(Stream file, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(number, (uint)data.Length);
        file.Write(number);
        file.Write(type);
        file.Write(data);
        BinaryPrimitives.WriteUInt32BigEndian(number, Crc32(type, data));
        file.Write(number);
    }

    /// <exception cref="ConversionRefusedException">Not a PNG this decoder reads, damaged, or over the limits.</exception>
    public static PngImage Decode(ReadOnlySpan<byte> png)
    {
        if (png.Length > MaxFileBytes) throw Bad($"the file is larger than {MaxFileBytes / (1024 * 1024)} MiB");
        if (png.Length < 8 || !png[..8].SequenceEqual(Signature)) throw Bad("not a PNG file (wrong signature)");

        int width = 0, height = 0, depth = 0, colorType = -1;
        byte[]? palette = null, transparency = null;
        using var idat = new MemoryStream();
        bool header = false, end = false, idatSeen = false;
        int pos = 8;
        while (!end)
        {
            if (pos == png.Length) throw Bad("the file ends before IEND (truncated)");
            if (pos + 12 > png.Length) throw Bad("a chunk is cut off (truncated)");
            uint length = BinaryPrimitives.ReadUInt32BigEndian(png[pos..]);
            if (length > (uint)(png.Length - pos - 12)) throw Bad("a chunk is cut off (truncated)");
            ReadOnlySpan<byte> type = png.Slice(pos + 4, 4);
            ReadOnlySpan<byte> data = png.Slice(pos + 8, (int)length);
            uint crc = BinaryPrimitives.ReadUInt32BigEndian(png[(pos + 8 + (int)length)..]);
            foreach (byte b in type)
                if (!char.IsAsciiLetter((char)b)) throw Bad("a chunk type is not four letters (damaged file)");
            string name = System.Text.Encoding.ASCII.GetString(type);
            if (Crc32(type, data) != crc) throw Bad($"the CRC of chunk {name} does not match (damaged file)");
            pos += 12 + (int)length;

            if (!header && name != "IHDR") throw Bad("IHDR is not the first chunk");
            switch (name)
            {
                case "IHDR":
                {
                    if (header || data.Length != 13) throw Bad("IHDR is invalid");
                    header = true;
                    long w = BinaryPrimitives.ReadUInt32BigEndian(data), h = BinaryPrimitives.ReadUInt32BigEndian(data[4..]);
                    if (SizeProblem(w, h) is { } problem) throw Bad(problem);
                    width = (int)w;
                    height = (int)h;
                    depth = data[8];
                    colorType = data[9];
                    bool valid = colorType switch
                    {
                        0 => depth is 1 or 2 or 4 or 8 or 16,
                        3 => depth is 1 or 2 or 4 or 8,
                        2 or 4 or 6 => depth is 8 or 16,
                        _ => false,
                    };
                    if (!valid) throw Bad($"color type {colorType} with bit depth {depth} is not a valid combination");
                    if (data[10] != 0 || data[11] != 0) throw Bad("unknown compression or filter method");
                    if (data[12] != 0) throw Bad("interlaced images are not supported; save it without interlacing");
                    break;
                }
                case "PLTE":
                    if (idatSeen || palette != null) throw Bad("PLTE is misplaced or repeated");
                    if (data.Length == 0 || data.Length % 3 != 0 || data.Length > 768) throw Bad("PLTE is invalid");
                    palette = data.ToArray();
                    break;
                case "tRNS":
                    if (idatSeen) throw Bad("tRNS comes after the image data");
                    transparency = data.ToArray();
                    break;
                case "IDAT":
                    idatSeen = true;
                    if (idat.Length + data.Length > MaxFileBytes) throw Bad("too much image data");
                    idat.Write(data);
                    break;
                case "IEND":
                    end = true;
                    break;
                default:
                    if ((type[0] & 0x20) == 0) throw Bad($"unknown critical chunk {name}");
                    break; // ancillary: skipped
            }
        }
        if (!idatSeen) throw Bad("there is no image data (IDAT)");
        if (colorType == 3 && palette == null) throw Bad("a palette image has no PLTE");

        int channels = colorType switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, _ => 4 };
        int bitsPerPixel = channels * depth;
        long rowBytesLong = ((long)width * bitsPerPixel + 7) / 8;
        long expected = (rowBytesLong + 1) * height;
        // Every check below comes before the decoder allocates anything of the image's size.
        if (expected > MaxInflatedBytes)
            throw Bad($"an image of {width}x{height} pixels at {bitsPerPixel} bits per pixel is {expected} bytes of image data; "
                + $"the limit is {MaxInflatedBytes / (1024 * 1024)} MiB. Save it with 8 bits per channel or make it smaller");
        if (expected > idat.Length * MaxDeflateRatio + 1024)
            throw Bad($"the image data is {idat.Length} compressed bytes, which cannot hold the {expected} bytes "
                + $"{width}x{height} pixels need (truncated)");
        int rowBytes = (int)rowBytesLong, bpp = Math.Max(1, bitsPerPixel / 8);

        // Two passes over the compressed data, one row at a time: the first only proves that it inflates to exactly
        // the expected size with valid filters, so the pixels are allocated only for data that really holds them.
        var row = new byte[rowBytes + 1];
        var prior = new byte[rowBytes + 1];
        Inflate(idat, row, height, expected, width, (y, line) =>
        {
            if (line[0] > 4) throw Bad($"row {y} has an unknown filter type {line[0]}");
        });
        var argb = new uint[(long)width * height];
        Inflate(idat, row, height, expected, width, (y, line) =>
        {
            Unfilter(y, line, prior, bpp);
            Convert(line.AsSpan(1), argb.AsSpan(y * width, width), colorType, depth, palette, transparency);
            line.CopyTo(prior, 0);
        });
        return new PngImage(width, height, argb);
    }

    /// <summary>The most image data (filter bytes and samples) the decoder inflates: 4 bytes per pixel at the pixel limit.</summary>
    public const long MaxInflatedBytes = 4 * MaxPixels + MaxSide;

    /// <summary>Deflate cannot expand data by more than about 1032:1; more expected than that is truncated data.</summary>
    private const long MaxDeflateRatio = 1032;

    private delegate void RowAction(int y, byte[] row);

    /// <summary>
    /// Inflates the image data one row (filter byte and samples) at a time into <paramref name="row"/>; never more
    /// than one byte beyond <paramref name="expected"/> is inflated.
    /// </summary>
    private static void Inflate(MemoryStream idat, byte[] row, int height, long expected, int width, RowAction each)
    {
        idat.Position = 0;
        long total = 0;
        try
        {
            using var zlib = new ZLibStream(idat, CompressionMode.Decompress, leaveOpen: true);
            for (int y = 0; y < height; y++)
            {
                int read = 0;
                while (read < row.Length)
                {
                    int n = zlib.Read(row, read, row.Length - read);
                    if (n == 0) throw Bad($"the image data is {total + read} bytes; {width}x{height} pixels need {expected} (truncated)");
                    read += n;
                }
                total += read;
                each(y, row);
            }
            Span<byte> extra = stackalloc byte[1];
            if (zlib.Read(extra) != 0) throw Bad($"the image data is longer than the {expected} bytes {width}x{height} pixels need");
        }
        catch (InvalidDataException) { throw Bad("the compressed image data is damaged"); }
    }

    /// <summary>Undoes the filter of one row: its filter byte, then its samples; <paramref name="prior"/> is the row above, zeros for the first.</summary>
    private static void Unfilter(int y, byte[] row, byte[] prior, int bpp)
    {
        int end = row.Length;
        byte filter = row[0];
        switch (filter)
        {
            case 0: break;
            case 1:
                for (int i = 1 + bpp; i < end; i++) row[i] += row[i - bpp];
                break;
            case 2:
                for (int i = 1; i < end; i++) row[i] += prior[i];
                break;
            case 3:
                for (int i = 1; i < end; i++)
                {
                    int left = i > bpp ? row[i - bpp] : 0;
                    row[i] += (byte)((left + prior[i]) / 2);
                }
                break;
            case 4:
                for (int i = 1; i < end; i++)
                {
                    int a = i > bpp ? row[i - bpp] : 0, b = prior[i], c = i > bpp ? prior[i - bpp] : 0;
                    int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
                    row[i] += (byte)(pa <= pb && pa <= pc ? a : pb <= pc ? b : c);
                }
                break;
            default:
                throw Bad($"row {y} has an unknown filter type {filter}");
        }
    }

    private static void Convert(ReadOnlySpan<byte> row, Span<uint> output, int colorType, int depth, byte[]? palette, byte[]? trns)
    {
        int width = output.Length;
        switch (colorType)
        {
            case 0:
            {
                int max = (1 << depth) - 1;
                int? key = trns is { Length: >= 2 } ? BinaryPrimitives.ReadUInt16BigEndian(trns) : null;
                for (int x = 0; x < width; x++)
                {
                    int sample = Sample(row, x, depth);
                    uint grey = depth == 16 ? (uint)(sample >> 8) : (uint)(sample * 255 / max);
                    uint alpha = key == sample ? 0u : 0xFFu;
                    output[x] = alpha << 24 | grey << 16 | grey << 8 | grey;
                }
                break;
            }
            case 3:
                for (int x = 0; x < width; x++)
                {
                    int index = Sample(row, x, depth);
                    if (index * 3 + 2 >= palette!.Length) throw Bad($"a pixel uses palette entry {index}, beyond the {palette.Length / 3} entries");
                    uint alpha = trns != null && index < trns.Length ? trns[index] : 0xFFu;
                    output[x] = alpha << 24 | (uint)palette[index * 3] << 16 | (uint)palette[index * 3 + 1] << 8 | palette[index * 3 + 2];
                }
                break;
            case 2:
            {
                bool wide = depth == 16;
                int each = wide ? 6 : 3;
                for (int x = 0; x < width; x++)
                {
                    ReadOnlySpan<byte> p = row.Slice(x * each, each);
                    uint r = p[0], g = p[wide ? 2 : 1], b = p[wide ? 4 : 2];
                    uint alpha = 0xFF;
                    if (trns is { Length: >= 6 })
                    {
                        bool same = wide
                            ? p.SequenceEqual(trns.AsSpan(0, 6))
                            : r == BinaryPrimitives.ReadUInt16BigEndian(trns) && g == BinaryPrimitives.ReadUInt16BigEndian(trns.AsSpan(2))
                                && b == BinaryPrimitives.ReadUInt16BigEndian(trns.AsSpan(4));
                        if (same) alpha = 0;
                    }
                    output[x] = alpha << 24 | r << 16 | g << 8 | b;
                }
                break;
            }
            case 4:
            {
                int each = depth == 16 ? 4 : 2, step = each / 2;
                for (int x = 0; x < width; x++)
                {
                    uint grey = row[x * each], alpha = row[x * each + step];
                    output[x] = alpha << 24 | grey << 16 | grey << 8 | grey;
                }
                break;
            }
            default:
            {
                int each = depth == 16 ? 8 : 4, step = each / 4;
                for (int x = 0; x < width; x++)
                {
                    int at = x * each;
                    output[x] = (uint)row[at + 3 * step] << 24 | (uint)row[at] << 16 | (uint)row[at + step] << 8 | row[at + 2 * step];
                }
                break;
            }
        }
    }

    /// <summary>The x-th sample of a row of one-channel samples of <paramref name="depth"/> bits.</summary>
    private static int Sample(ReadOnlySpan<byte> row, int x, int depth) => depth switch
    {
        16 => BinaryPrimitives.ReadUInt16BigEndian(row[(x * 2)..]),
        8 => row[x],
        _ => (row[x * depth / 8] >> (8 - depth - x * depth % 8)) & ((1 << depth) - 1),
    };

    private static ConversionRefusedException Bad(string problem) => new($"PNG: {problem}.");

    /// <summary>The PNG CRC-32 of a chunk's type and data.</summary>
    internal static uint Crc32(ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        uint crc = 0xFFFFFFFFu;
        foreach (byte b in type) crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        foreach (byte b in data) crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc ^ 0xFFFFFFFFu;
    }

    private static uint[] MakeCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        return table;
    }
}
