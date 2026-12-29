using System.IO.Compression;
using System.Text;

namespace TSharpVision.StyledFrameProbe;

/// <summary>The smallest PNG writer for an RGBA8 picture.</summary>
internal static class Png
{
    public static void Save(string path, int width, int height, byte[] rgba)
    {
        using var file = File.Create(path);
        file.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var header = new byte[13];
        BigEndian(header, 0, (uint)width);
        BigEndian(header, 4, (uint)height);
        header[8] = 8;
        header[9] = 6;
        Chunk(file, "IHDR", header);
        using var raw = new MemoryStream();
        using (var z = new ZLibStream(raw, CompressionLevel.Optimal, leaveOpen: true))
            for (int y = 0; y < height; y++)
            {
                z.WriteByte(0);
                z.Write(rgba, y * width * 4, width * 4);
            }
        Chunk(file, "IDAT", raw.ToArray());
        Chunk(file, "IEND", []);
    }

    private static void Chunk(Stream s, string type, byte[] data)
    {
        var number = new byte[4];
        BigEndian(number, 0, (uint)data.Length);
        s.Write(number);
        byte[] name = Encoding.ASCII.GetBytes(type);
        s.Write(name);
        s.Write(data);
        BigEndian(number, 0, Crc(data, Crc(name, 0xFFFFFFFF)) ^ 0xFFFFFFFF);
        s.Write(number);
    }

    private static uint Crc(byte[] data, uint crc)
    {
        foreach (byte b in data)
        {
            crc ^= b;
            for (int k = 0; k < 8; k++) crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
        }
        return crc;
    }

    private static void BigEndian(byte[] to, int at, uint v)
    {
        for (int i = 0; i < 4; i++) to[at + i] = (byte)(v >> (24 - 8 * i));
    }
}
