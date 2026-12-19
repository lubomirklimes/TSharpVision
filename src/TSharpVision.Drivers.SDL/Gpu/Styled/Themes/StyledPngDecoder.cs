using System.Buffers.Binary;
using System.IO.Compression;

namespace TSharpVision.Drivers.SDL.Gpu.Styled;

/// <summary>
/// A small, bounded PNG decoder for theme images (no native image library, no new dependency). Supports
/// non-interlaced 8-bit greyscale, grey+alpha, RGB, RGBA and palette images (with <c>tRNS</c>), verifies every chunk CRC
/// and refuses anything larger than <see cref="MaxBytes"/> / <see cref="MaxDimension"/> before allocating pixels. The
/// inflated stream is read with an exact upper bound, so a compression bomb cannot allocate more than one image.
/// </summary>
internal static class StyledPngDecoder
{
    internal const int MaxBytes = 1024 * 1024;
    internal const int MaxDimension = 1024;

    private static ReadOnlySpan<byte> Signature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>Decodes <paramref name="png"/>; throws <see cref="InvalidDataException"/> with a short reason.</summary>
    public static StyledThemeImage Decode(byte[] png)
    {
        if (png.Length > MaxBytes) throw new InvalidDataException($"image larger than {MaxBytes / 1024} KiB");
        if (png.Length < 8 || !png.AsSpan(0, 8).SequenceEqual(Signature)) throw new InvalidDataException("not a PNG file");

        int width = 0, height = 0, colorType = -1;
        byte[]? palette = null, transparency = null;
        using var idat = new MemoryStream();
        bool header = false, end = false;
        int pos = 8;
        while (pos < png.Length && !end)
        {
            if (pos + 12 > png.Length) throw new InvalidDataException("truncated chunk");
            uint len = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(pos));
            if (len > (uint)(png.Length - pos - 12)) throw new InvalidDataException("truncated chunk");
            ReadOnlySpan<byte> type = png.AsSpan(pos + 4, 4);
            ReadOnlySpan<byte> data = png.AsSpan(pos + 8, (int)len);
            uint crc = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(pos + 8 + (int)len));
            if (Crc32(png.AsSpan(pos + 4, 4 + (int)len)) != crc) throw new InvalidDataException("chunk CRC mismatch (corrupt file)");
            pos += 12 + (int)len;

            string name = System.Text.Encoding.ASCII.GetString(type);
            if (!header && name != "IHDR") throw new InvalidDataException("IHDR is not the first chunk");
            switch (name)
            {
                case "IHDR":
                    if (header || data.Length != 13) throw new InvalidDataException("bad IHDR");
                    header = true;
                    long w = BinaryPrimitives.ReadUInt32BigEndian(data), h = BinaryPrimitives.ReadUInt32BigEndian(data[4..]);
                    if (w < 1 || h < 1 || w > MaxDimension || h > MaxDimension)
                        throw new InvalidDataException($"image is {w}x{h}; at most {MaxDimension}x{MaxDimension} is supported");
                    width = (int)w; height = (int)h;
                    if (data[8] != 8) throw new InvalidDataException("only 8-bit PNG images are supported");
                    colorType = data[9];
                    if (colorType is not (0 or 2 or 3 or 4 or 6)) throw new InvalidDataException("unsupported PNG color type");
                    if (data[10] != 0 || data[11] != 0) throw new InvalidDataException("unsupported PNG compression or filter method");
                    if (data[12] != 0) throw new InvalidDataException("interlaced PNG images are not supported");
                    break;
                case "PLTE":
                    if (data.Length % 3 != 0 || data.Length == 0 || data.Length > 768) throw new InvalidDataException("bad palette");
                    palette = data.ToArray();
                    break;
                case "tRNS":
                    transparency = data.ToArray();
                    break;
                case "IDAT":
                    idat.Write(data);
                    break;
                case "IEND":
                    end = true;
                    break;
                default:
                    // Ancillary chunks (lower-case first letter) are skipped; an unknown critical chunk is refused.
                    if ((type[0] & 0x20) == 0) throw new InvalidDataException($"unsupported critical chunk '{name}'");
                    break;
            }
        }
        if (!header || !end) throw new InvalidDataException("missing IHDR or IEND");
        if (colorType == 3 && palette == null) throw new InvalidDataException("palette image without PLTE");

        int channels = colorType switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, _ => 4 };
        int stride = width * channels;
        int expected = height * (stride + 1);
        byte[] raw = new byte[expected];
        idat.Position = 0;
        using (var z = new ZLibStream(idat, CompressionMode.Decompress))
        {
            int read = 0;
            try
            {
                while (read < expected)
                {
                    int n = z.Read(raw, read, expected - read);
                    if (n == 0) break;
                    read += n;
                }
                if (read != expected) throw new InvalidDataException("image data is truncated");
                if (z.ReadByte() >= 0) throw new InvalidDataException("image data is longer than the image");
            }
            catch (InvalidDataException) { throw; }
            catch (Exception ex) { throw new InvalidDataException($"corrupt image data ({ex.GetType().Name})"); }
        }

        Unfilter(raw, height, stride, channels);

        byte[] rgba = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            ReadOnlySpan<byte> row = raw.AsSpan(y * (stride + 1) + 1, stride);
            Span<byte> dst = rgba.AsSpan(y * width * 4, width * 4);
            for (int x = 0; x < width; x++)
            {
                byte r, g, b, a = 255;
                switch (colorType)
                {
                    case 0: r = g = b = row[x]; if (transparency is { Length: >= 2 } && transparency[1] == row[x] && transparency[0] == 0) a = 0; break;
                    case 2:
                        r = row[3 * x]; g = row[3 * x + 1]; b = row[3 * x + 2];
                        if (transparency is { Length: >= 6 } && transparency[1] == r && transparency[3] == g && transparency[5] == b) a = 0;
                        break;
                    case 3:
                    {
                        int i = row[x];
                        if (3 * i + 2 >= palette!.Length) throw new InvalidDataException("palette index out of range");
                        r = palette[3 * i]; g = palette[3 * i + 1]; b = palette[3 * i + 2];
                        if (transparency != null && i < transparency.Length) a = transparency[i];
                        break;
                    }
                    case 4: r = g = b = row[2 * x]; a = row[2 * x + 1]; break;
                    default: r = row[4 * x]; g = row[4 * x + 1]; b = row[4 * x + 2]; a = row[4 * x + 3]; break;
                }
                dst[4 * x] = r; dst[4 * x + 1] = g; dst[4 * x + 2] = b; dst[4 * x + 3] = a;
            }
        }
        return new StyledThemeImage(width, height, rgba);
    }

    private static void Unfilter(byte[] raw, int height, int stride, int bpp)
    {
        for (int y = 0; y < height; y++)
        {
            int o = y * (stride + 1);
            byte filter = raw[o];
            Span<byte> cur = raw.AsSpan(o + 1, stride);
            ReadOnlySpan<byte> prev = y > 0 ? raw.AsSpan(o - stride, stride) : default;
            switch (filter)
            {
                case 0: break;
                case 1: for (int i = bpp; i < stride; i++) cur[i] += cur[i - bpp]; break;
                case 2: if (y > 0) for (int i = 0; i < stride; i++) cur[i] += prev[i]; break;
                case 3:
                    for (int i = 0; i < stride; i++)
                    {
                        int left = i >= bpp ? cur[i - bpp] : 0, up = y > 0 ? prev[i] : 0;
                        cur[i] += (byte)((left + up) >> 1);
                    }
                    break;
                case 4:
                    for (int i = 0; i < stride; i++)
                    {
                        int a = i >= bpp ? cur[i - bpp] : 0, b = y > 0 ? prev[i] : 0, c = i >= bpp && y > 0 ? prev[i - bpp] : 0;
                        int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
                        cur[i] += (byte)(pa <= pb && pa <= pc ? a : pb <= pc ? b : c);
                    }
                    break;
                default: throw new InvalidDataException("bad PNG row filter");
            }
        }
    }

    private static readonly uint[] s_crcTable = BuildCrcTable();

    private static uint[] BuildCrcTable()
    {
        var t = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            t[n] = c;
        }
        return t;
    }

    internal static uint Crc32(ReadOnlySpan<byte> data)
    {
        uint c = 0xFFFFFFFFu;
        foreach (byte b in data) c = s_crcTable[(c ^ b) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFFu;
    }
}
