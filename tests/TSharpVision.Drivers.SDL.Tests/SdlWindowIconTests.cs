using TSharpVision.Config;
using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Config;

namespace TSharpVision.Drivers.SDL.Tests;

/// <summary>TV-ICON-1: the public icon and its option, without a window.</summary>
[Collection("SDL initialization")]
public sealed class SdlWindowIconTests
{
    internal static PixelImage Image(int size, int height = 0) => PixelImage.Create(size, height == 0 ? size : height, rgba =>
    {
        for (int i = 0; i < rgba.Length; i += 4) (rgba[i], rgba[i + 1], rgba[i + 2], rgba[i + 3]) = (200, 40, 10, (byte)(i / 4 % 256));
    });

    /// <summary>A PNG with stored, unfiltered rows: what the decoder under test must read, not written by it.</summary>
    internal static byte[] Png(PixelImage image)
    {
        using var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        byte[] head = [0, 0, 0, 0, 0, 0, 0, 0, 8, 6, 0, 0, 0];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(head, image.Width);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(head.AsSpan(4), image.Height);
        Chunk("IHDR", head);
        using var packed = new MemoryStream();
        using (var z = new System.IO.Compression.ZLibStream(packed, System.IO.Compression.CompressionLevel.Fastest, leaveOpen: true))
            for (int y = 0; y < image.Height; y++) { z.WriteByte(0); z.Write(image.Pixels.Slice(y * image.Stride, image.Stride)); }
        Chunk("IDAT", packed.ToArray());
        Chunk("IEND", []);
        return png.ToArray();

        void Chunk(string type, byte[] data)
        {
            byte[] body = [.. System.Text.Encoding.ASCII.GetBytes(type), .. data];
            Span<byte> number = stackalloc byte[4];
            System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
            png.Write(number);
            png.Write(body);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(number, global::TSharpVision.Drivers.SDL.Gpu.Styled.StyledPngDecoder.Crc32(body));
            png.Write(number);
        }
    }

    [Fact]
    public void Images_are_sorted_and_the_source_is_not_needed_any_more()
    {
        byte[] large = Png(Image(64)), small = Png(Image(16));
        SdlWindowIcon icon = SdlWindowIcon.FromPng(large, small);
        Array.Clear(large);
        Assert.Equal([16, 64], icon.Images.Select(i => i.Width));
        Assert.Equal(Image(64).Pixels.ToArray(), icon.Images[1].Pixels.ToArray()); // colors and alpha
        Assert.Throws<NotSupportedException>(() => ((IList<PixelImage>)icon.Images).Clear());
        Assert.Equal([16, 32], SdlWindowIcon.FromImages(Image(32), Image(16)).Images.Select(i => i.Width));
    }

    [Fact]
    public void The_window_gets_the_smallest_image_that_is_large_enough()
    {
        SdlWindowIcon icon = SdlWindowIcon.FromImages(Image(16), Image(32), Image(48), Image(256));
        Assert.Equal([32, 48, 48, 256, 256], new[] { 32, 40, 48, 49, 500 }.Select(size => icon.Best(size).Width));
    }

    [Fact]
    public void Files_are_found_beside_the_application_and_left_closed()
    {
        string name = $"icon-{Guid.NewGuid():N}.png", full = Path.Combine(AppContext.BaseDirectory, name);
        string folder = Environment.CurrentDirectory;
        File.WriteAllBytes(full, Png(Image(32)));
        try
        {
            Environment.CurrentDirectory = Path.GetTempPath();
            Assert.Equal(32, SdlWindowIcon.FromFiles(name).Images[0].Width);
            Assert.Equal(32, SdlWindowIcon.FromFiles(full).Images[0].Width);
            Assert.Throws<ArgumentException>(() => SdlWindowIcon.FromFiles(name, full)); // the same size twice
        }
        finally
        {
            Environment.CurrentDirectory = folder;
            File.Delete(full);
        }
        Assert.Throws<FileNotFoundException>(() => SdlWindowIcon.FromFiles(name));
    }

    [Fact]
    public void What_cannot_be_an_icon_is_refused_at_once()
    {
        byte[] good = Png(Image(16)), damaged = [.. good];
        damaged[^20] ^= 0xFF;
        Assert.Throws<InvalidDataException>(() => SdlWindowIcon.FromPng(damaged));
        Assert.Throws<InvalidDataException>(() => SdlWindowIcon.FromPng(good[..40]));
        Assert.Throws<InvalidDataException>(() => SdlWindowIcon.FromPng([]  , good));
        Assert.Throws<InvalidDataException>(() => SdlWindowIcon.FromPng(new byte[3 * 1024 * 1024]));
        Assert.Contains("image 2", Assert.Throws<InvalidDataException>(() => SdlWindowIcon.FromPng(good, damaged)).Message);
        Assert.Throws<ArgumentNullException>(() => SdlWindowIcon.FromPng(null!));
        Assert.Throws<ArgumentNullException>(() => SdlWindowIcon.FromPng([null!]));
        Assert.Throws<ArgumentException>(() => SdlWindowIcon.FromImages());
        Assert.Throws<ArgumentException>(() => SdlWindowIcon.FromImages(Image(16, 32)));
        Assert.Throws<ArgumentException>(() => SdlWindowIcon.FromImages(Image(16), Image(16)));
        Assert.Throws<ArgumentException>(() => SdlWindowIcon.FromImages(Image(2048)));
        Assert.Throws<ArgumentException>(() => SdlWindowIcon.FromImages(Enumerable.Range(1, 17).Select(n => Image(n)).ToArray()));
        Assert.Throws<ArgumentException>(() => SdlWindowIcon.FromFiles(""));
        Assert.Throws<FileNotFoundException>(() => SdlWindowIcon.FromResources(typeof(SdlWindowIconTests).Assembly, "no such resource"));
    }

    [Fact]
    public void A_configuration_file_neither_sets_nor_removes_the_icon()
    {
        TSharpVisionConfiguration? saved = ScreenDriverFactory.Configuration;
        try
        {
            ScreenDriverFactory.Configuration = null;
            var section = ScreenDriverFactory.RegisterConfigSection<SdlDriverConfiguration>();
            Assert.Null(section.WindowIcon);
            SdlWindowIcon icon = SdlWindowIcon.FromImages(Image(16));
            section.WindowIcon = icon;
            section.Bind(new Dictionary<string, string> { ["windowIcon"] = "x.png", ["style"] = "classic" });
            Assert.Same(icon, ScreenDriverFactory.RegisterConfigSection<SdlDriverConfiguration>().WindowIcon);
            ScreenDriverFactory.Configuration = null; // the next application starts without it
            Assert.Null(ScreenDriverFactory.RegisterConfigSection<SdlDriverConfiguration>().WindowIcon);
        }
        finally { ScreenDriverFactory.Configuration = saved; }
    }
}
