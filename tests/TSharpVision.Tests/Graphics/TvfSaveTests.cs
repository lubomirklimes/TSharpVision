using TSharpVision.Tests.Infrastructure;
using TSharpVision.Tvf;
using Xunit;

namespace TSharpVision.Tests.Graphics;

/// <summary><see cref="TvfFont.Save(string)"/>: the name leads to the old or to the whole new file, and to nothing between.</summary>
public sealed class TvfSaveTests : IDisposable
{
    private readonly TempDirectory _folder = new();
    private string At(string name) => Path.Combine(_folder.Path, name);
    public void Dispose() => _folder.Dispose();

    private static TvfFont Font(string family)
    {
        var builder = new TvfFontBuilder(8, 8, 7, new TvfMetadata(family));
        builder.MapUnicode('A', builder.AddGlyph(TvfGlyph.Create(8, 8, (x, y) => x == y)));
        return builder.Build();
    }

    private void AssertOnly(params string[] names) =>
        Assert.Equal(names.Order(), Directory.GetFiles(_folder.Path).Select(p => Path.GetFileName(p)).Order());

    [Fact]
    public void A_new_and_an_existing_file_get_the_bytes_of_the_font()
    {
        string path = At("font.tvf");
        Font("One").Save(path);
        Assert.Equal(Font("One").ToArray(), File.ReadAllBytes(path));
        File.WriteAllBytes(path, new byte[100_000]);
        Font("Two").Save(path);
        Assert.Equal(Font("Two").ToArray(), File.ReadAllBytes(path));
        AssertOnly("font.tvf");
    }

    [Fact]
    public void A_relative_path_starts_at_the_working_directory()
    {
        string relative = Path.GetRelativePath(Environment.CurrentDirectory, At("font.tvf"));
        Font("One").Save(relative);
        AssertOnly("font.tvf");
    }

    [Fact]
    public void After_an_error_the_file_is_as_it_was_and_nothing_is_left_over()
    {
        string path = At("font.tvf");
        Font("One").Save(path);
        byte[] before = File.ReadAllBytes(path);
        var error = Assert.Throws<IOException>(() => TvfFile.Write(path, Font("Two").ToArray(), (temporary, final) =>
        {
            Assert.Equal(Font("Two").ToArray(), File.ReadAllBytes(temporary));   // whole before it takes the name
            Assert.Equal(before, File.ReadAllBytes(final));
            throw new IOException("no");
        }));
        Assert.Equal("no", error.Message);
        Assert.Equal(before, File.ReadAllBytes(path));
        AssertOnly("font.tvf");

        Assert.Throws<IOException>(() => TvfFile.Write(At("new.tvf"), [1], (_, _) => throw new IOException("no")));
        AssertOnly("font.tvf");
    }

    [Fact]
    public void When_the_old_file_is_lost_in_the_last_step_the_new_one_takes_its_place()
    {
        string path = At("font.tvf");
        Font("One").Save(path);
        Assert.Throws<IOException>(() => TvfFile.Write(path, Font("Two").ToArray(), (_, final) =>
        {
            File.Delete(final);
            throw new IOException("half done");
        }));
        Assert.Equal(Font("Two").ToArray(), File.ReadAllBytes(path));
        AssertOnly("font.tvf");
    }

    [Fact]
    public void A_file_that_may_not_be_written_is_refused()
    {
        string path = At("font.tvf");
        Font("One").Save(path);
        File.SetAttributes(path, FileAttributes.ReadOnly);
        try
        {
            Assert.Throws<UnauthorizedAccessException>(() => Font("Two").Save(path));
            Assert.Equal(Font("One").ToArray(), File.ReadAllBytes(path));
            AssertOnly("font.tvf");
        }
        finally { File.SetAttributes(path, FileAttributes.Normal); }
        Assert.Throws<UnauthorizedAccessException>(() => Font("One").Save(_folder.Path));
        Assert.Throws<DirectoryNotFoundException>(() => Font("One").Save(At("missing/font.tvf")));
        Assert.Throws<ArgumentException>(() => Font("One").Save(""));
        Assert.Throws<ArgumentNullException>(() => Font("One").Save((string)null!));
    }

    [Fact]
    public void A_file_in_use_stays()
    {
        if (!OperatingSystem.IsWindows()) return;   // Unix renames over an open file; its reader keeps the old one
        string path = At("font.tvf");
        Font("One").Save(path);
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Exception error = Assert.ThrowsAny<Exception>(() => Font("Two").Save(path));
            Assert.True(error is IOException or UnauthorizedAccessException, error.ToString());
        }
        Assert.Equal(Font("One").ToArray(), File.ReadAllBytes(path));
        AssertOnly("font.tvf");
    }

    [Fact]
    public void A_link_stays_a_link_and_permissions_stay()
    {
        string path = At("font.tvf"), link = At("link.tvf");
        Font("One").Save(path);
        if (OperatingSystem.IsWindows()) File.SetAttributes(path, FileAttributes.Hidden);
        else File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        Font("Two").Save(path);
        if (OperatingSystem.IsWindows()) Assert.True((File.GetAttributes(path) & FileAttributes.Hidden) != 0);
        else Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));

        try { File.CreateSymbolicLink(link, path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; }   // Windows without the right to make links
        Font("Three").Save(link);
        Assert.NotNull(new FileInfo(link).LinkTarget);
        Assert.Equal(Font("Three").ToArray(), File.ReadAllBytes(path));
    }

    [Fact]
    public void The_builder_shows_the_size_that_it_records()
    {
        TvfFontBuilder builder = Font("One").ToBuilder();
        Assert.Equal((0, 0), (builder.SourceWidth, builder.SourceHeight));
        builder.SetSourceSize(9, 14);
        Assert.Equal((9, 14), (builder.SourceWidth, builder.SourceHeight));
        Assert.Throws<TvfException>(() => builder.SetSourceSize(9, 65536));
        Assert.Equal((9, 14), (builder.SourceWidth, builder.SourceHeight));
        TvfFontBuilder again = builder.Build().ToBuilder();
        Assert.Equal((9, 14), (again.SourceWidth, again.SourceHeight));
    }
}
