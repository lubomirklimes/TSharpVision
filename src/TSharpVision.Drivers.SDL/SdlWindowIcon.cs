using System.Reflection;
using System.Runtime.InteropServices;
using TSharpVision.Drivers.SDL.Gpu.Styled;

namespace TSharpVision.Drivers.SDL;

/// <summary>
/// The icon of the application's window, in one or more sizes. Give it to <see cref="Config.SdlDriverConfiguration.WindowIcon"/>.
/// </summary>
/// <remarks>
/// <para>Immutable: images are read completely when the icon is created, so no file or stream stays open, and one icon can serve
/// several runs. An image that is missing or cannot be used is an exception there, before the application starts.</para>
/// <para>Use PNG images with 8 bits per channel, not interlaced, square and with transparency, for example 16, 32, 48, 64 and 256
/// pixels. They are part of the application; do not load images of unknown origin here.</para>
/// <para>What it changes: on Windows the title bar, the taskbar and Alt+Tab; on Linux what the desktop shows for a window, if it does; on
/// macOS the Dock icon while the application runs. The icon of the executable file and of shortcuts to it is another one,
/// <c>&lt;ApplicationIcon&gt;</c> in the project; on Windows a window without an icon of its own shows that.</para>
/// </remarks>
public sealed class SdlWindowIcon
{
    /// <summary>The most images one icon can have.</summary>
    public const int MaxImages = 16;

    /// <summary>The largest width and height of an image.</summary>
    public const int MaxSize = 1024;

    private SdlWindowIcon(IEnumerable<PixelImage> images, string parameter)
    {
        PixelImage[] sorted = images.OrderBy(image => image.Width).ToArray();
        if (sorted.Length is 0 or > MaxImages) throw new ArgumentException($"An icon has 1 to {MaxImages} images.", parameter);
        for (int i = 0; i < sorted.Length; i++)
        {
            PixelImage image = sorted[i];
            if (image.Width != image.Height || image.Width > MaxSize)
                throw new ArgumentException($"An icon image is square and at most {MaxSize} pixels wide, not {image.Width} x {image.Height}.", parameter);
            if (i > 0 && sorted[i - 1].Width == image.Width)
                throw new ArgumentException($"There are two images with {image.Width} pixels.", parameter);
        }
        Images = Array.AsReadOnly(sorted);
    }

    /// <summary>The images, smallest first.</summary>
    public IReadOnlyList<PixelImage> Images { get; }

    /// <summary>Reads PNG files. A relative path starts at the application's folder (<see cref="AppContext.BaseDirectory"/>).</summary>
    /// <exception cref="ArgumentException">There is no path or too many, or the images do not make an icon.</exception>
    /// <exception cref="IOException">A file cannot be read.</exception>
    /// <exception cref="InvalidDataException">A file is not a PNG image this can read.</exception>
    public static SdlWindowIcon FromFiles(params string[] paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        return Decode(paths, nameof(paths), path =>
        {
            ArgumentException.ThrowIfNullOrEmpty(path, nameof(paths));
            return (new FileStream(Path.Combine(AppContext.BaseDirectory, path), FileMode.Open, FileAccess.Read, FileShare.Read), path);
        });
    }

    /// <summary>Reads PNG images that are embedded in <paramref name="assembly"/>, usually the application's.</summary>
    /// <param name="assembly">Where the resources are.</param>
    /// <param name="names">Their full names, as <c>LogicalName</c> sets them or <see cref="Assembly.GetManifestResourceNames"/> lists them.</param>
    /// <exception cref="ArgumentException">There is no name or too many, or the images do not make an icon.</exception>
    /// <exception cref="FileNotFoundException">The assembly has no such resource.</exception>
    /// <exception cref="InvalidDataException">A resource is not a PNG image this can read.</exception>
    public static SdlWindowIcon FromResources(Assembly assembly, params string[] names)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        ArgumentNullException.ThrowIfNull(names);
        return Decode(names, nameof(names), name =>
        {
            ArgumentException.ThrowIfNullOrEmpty(name, nameof(names));
            return (assembly.GetManifestResourceStream(name) ?? throw new FileNotFoundException(
                $"{assembly.GetName().Name} has no embedded resource '{name}'.", name), name);
        });
    }

    /// <summary>Reads PNG images from memory; the arrays can be reused afterwards.</summary>
    /// <exception cref="ArgumentException">There is no image or too many, or they do not make an icon.</exception>
    /// <exception cref="InvalidDataException">One is not a PNG image this can read.</exception>
    public static SdlWindowIcon FromPng(params byte[][] images)
    {
        ArgumentNullException.ThrowIfNull(images);
        int number = 0;
        return Decode(images, nameof(images), image =>
        {
            ArgumentNullException.ThrowIfNull(image, nameof(images));
            return (new MemoryStream(image, writable: false), $"image {++number}");
        });
    }

    /// <summary>Takes images the application has decoded or drawn itself.</summary>
    /// <exception cref="ArgumentException">There is no image or too many, or they do not make an icon.</exception>
    public static SdlWindowIcon FromImages(params PixelImage[] images)
    {
        ArgumentNullException.ThrowIfNull(images);
        foreach (PixelImage image in images) ArgumentNullException.ThrowIfNull(image, nameof(images));
        return new SdlWindowIcon(images, nameof(images));
    }

    private static SdlWindowIcon Decode<T>(T[] sources, string parameter, Func<T, (Stream Stream, string Name)> open)
    {
        if (sources.Length is 0 or > MaxImages) throw new ArgumentException($"An icon has 1 to {MaxImages} images.", parameter);
        var images = new PixelImage[sources.Length];
        for (int i = 0; i < sources.Length; i++)
        {
            (Stream stream, string name) = open(sources[i]);
            using (stream)
            {
                try
                {
                    // One byte more than the decoder takes: then it says itself that the image is too large.
                    var png = new byte[(int)Math.Min(stream.Length, StyledPngDecoder.MaxBytes + 1)];
                    stream.ReadExactly(png);
                    StyledThemeImage decoded = StyledPngDecoder.Decode(png);
                    images[i] = new PixelImage(decoded.Width, decoded.Height, decoded.Rgba);
                }
                catch (InvalidDataException ex)
                {
                    throw new InvalidDataException($"The icon '{name}' cannot be used: {ex.Message}.", ex);
                }
            }
        }
        return new SdlWindowIcon(images, parameter);
    }

    // ── the window ──────────────────────────────────────────────────────────

    /// <summary>
    /// Gives <paramref name="window"/> this icon. A desktop without window icons (Wayland without the protocol for them) refuses; the
    /// application runs all the same.
    /// </summary>
    internal bool Apply(IntPtr window)
    {
        var surfaces = new List<IntPtr>(Images.Count);
        try
        {
            // SDL scales nothing: Windows and X11 get the first image only, for every place. So that is the one of the size the
            // desktop shows largest; Wayland and macOS choose among all of them.
            float scale = SDL3.SDL.GetWindowDisplayScale(window);
            PixelImage first = Best((int)MathF.Ceiling((OperatingSystem.IsWindows() ? 32 : 64) * (scale > 0 ? scale : 1)));
            IntPtr main = CreateSurface(first);
            if (main == IntPtr.Zero) return Refused();
            surfaces.Add(main);
            foreach (PixelImage image in Images)
            {
                if (ReferenceEquals(image, first)) continue;
                IntPtr other = CreateSurface(image);
                if (other == IntPtr.Zero) return Refused();
                surfaces.Add(other);
                if (!SDL3.SDL.AddSurfaceAlternateImage(main, other)) return Refused();
            }
            SdlNativeCalls.Record("SDL_SetWindowIcon");
            return SDL3.SDL.SetWindowIcon(window, main) || Refused();
        }
        finally
        {
            // SDL has converted the first image and counts its own references to the others.
            foreach (IntPtr surface in surfaces) SDL3.SDL.DestroySurface(surface);
        }
    }

    private static bool Refused()
    {
        InputTrace.Log("Window icon", $"not set: {SDL3.SDL.GetError()}");
        return false;
    }

    /// <summary>The smallest image that has <paramref name="size"/> pixels, else the largest.</summary>
    internal PixelImage Best(int size) => Images.FirstOrDefault(image => image.Width >= size) ?? Images[^1];

    // With memory of SDL's own: a window keeps references to the images for as long as it lives.
    private static unsafe IntPtr CreateSurface(PixelImage image)
    {
        // R, G, B, A in memory is ABGR8888 on the little-endian machines .NET runs on here.
        IntPtr handle = SDL3.SDL.CreateSurface(image.Width, image.Height, SDL3.SDL.PixelFormat.ABGR8888);
        if (handle == IntPtr.Zero) return handle;
        var surface = Marshal.PtrToStructure<SDL3.SDL.Surface>(handle);
        for (int y = 0; y < image.Height; y++)
            image.Pixels.Slice(y * image.Stride, image.Stride).CopyTo(new Span<byte>((byte*)surface.Pixels + (long)y * surface.Pitch, image.Stride));
        return handle;
    }
}
