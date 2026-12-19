using TSharpVision.Drivers.SDL.Rendering.Fonts;

namespace TSharpVision.Drivers.SDL.Tests;

/// <summary>
/// Font lookup where fonts lie in subfolders that differ between distributions. Folders and names are given by the test,
/// so that every system checks the same; nothing here looks at the fonts of the machine.
/// </summary>
public sealed class SdlFontFoldersTests
{
    // Folder -> entries. "name/" is a subfolder, "name@target" a link to a folder; what is not listed cannot be read.
    private static Func<string, FontFolderContent?> Tree(Dictionary<string, string[]> folders, Action? onRead = null) => folder =>
    {
        onRead?.Invoke();
        string key = folder;
        // The system follows a link anywhere in a path.
        for (bool again = true; again;)
        {
            again = false;
            foreach ((string parent, string[] entries) in folders)
                foreach (string entry in entries.Where(e => e.Contains('@')))
                {
                    string link = parent + "/" + entry[..entry.IndexOf('@')];
                    if (key != link && !key.StartsWith(link + "/", StringComparison.Ordinal)) continue;
                    key = entry[(entry.IndexOf('@') + 1)..] + key[link.Length..];
                    again = true;
                }
        }
        if (!folders.TryGetValue(key, out string[]? content)) return null;
        return new FontFolderContent(
            [.. content.Where(e => !e.EndsWith('/') && !e.Contains('@')).Select(e => folder + "/" + e)],
            [.. content.Where(e => e.EndsWith('/')).Select(e => (folder + "/" + e.TrimEnd('/'), (string?)null)),
                .. content.Where(e => e.Contains('@')).Select(e => (folder + "/" + e[..e.IndexOf('@')], (string?)e[(e.IndexOf('@') + 1)..]))]);
    };

    private static Func<string, string?> Environment(params (string Name, string Value)[] values) =>
        name => values.FirstOrDefault(v => v.Name == name).Value;

    [Fact]
    public void The_usual_system_and_user_folders_are_searched() =>
        Assert.Equal(["/usr/share/fonts", "/usr/local/share/fonts", "/home/u/.local/share/fonts", "/home/u/.fonts"],
            SdlFontFolders.LinuxRoots(Environment(), "/home/u"));

    [Fact]
    public void The_XDG_variables_add_folders_and_relative_or_repeated_ones_are_ignored() =>
        Assert.Equal(["/usr/share/fonts", "/usr/local/share/fonts", "/opt/data/fonts", "/data/u/fonts", "/home/u/.local/share/fonts", "/home/u/.fonts"],
            SdlFontFolders.LinuxRoots(Environment(("XDG_DATA_DIRS", "/usr/share/:relative::/opt/data"), ("XDG_DATA_HOME", "/data/u")), "/home/u"));

    [Fact]
    public void Without_a_home_folder_nothing_relative_is_searched() =>
        Assert.All(SdlFontFolders.LinuxRoots(Environment(), ""), root => Assert.StartsWith("/usr/", root));

    [Fact]
    public void Fonts_in_family_folders_are_found()
    {
        List<string> files = SdlFontFolders.Walk(SdlFontFolders.LinuxRoots(Environment(), "/home/u"), Tree(new()
        {
            ["/usr/share/fonts"] = ["dejavu-sans-mono-fonts/", "truetype/"],
            ["/usr/share/fonts/dejavu-sans-mono-fonts"] = ["DejaVuSansMono-Bold.ttf", "DejaVuSansMono.ttf"],
            ["/usr/share/fonts/truetype"] = ["liberation2/"],
            ["/usr/share/fonts/truetype/liberation2"] = ["LiberationSans-Regular.ttf"],
            ["/usr/local/share/fonts"] = ["Local.ttf"],
            ["/home/u/.fonts"] = ["Mine.otf"],
        }));
        Assert.Equal("/usr/share/fonts/dejavu-sans-mono-fonts/DejaVuSansMono.ttf", SdlFontFolders.DefaultMonospace(files));
        Assert.Equal("/usr/share/fonts/truetype/liberation2/LiberationSans-Regular.ttf", SdlFontFolders.Find(files, "LiberationSans-Regular.ttf"));
        Assert.Equal("/usr/local/share/fonts/Local.ttf", SdlFontFolders.Find(files, "Local.ttf"));
        Assert.Equal("/home/u/.fonts/Mine.otf", SdlFontFolders.Find(files, "Mine.otf"));
    }

    [Fact]
    public void The_order_does_not_depend_on_the_order_of_the_file_system()
    {
        var one = new Dictionary<string, string[]> { ["/f"] = ["b/", "a/", "z.ttf", "y.ttf"], ["/f/a"] = ["2.ttf", "1.ttf"], ["/f/b"] = ["3.ttf"] };
        var other = one.ToDictionary(f => f.Key, f => f.Value.Reverse().ToArray());
        string[] expected = ["/f/y.ttf", "/f/z.ttf", "/f/a/1.ttf", "/f/a/2.ttf", "/f/b/3.ttf"];
        Assert.Equal(expected, SdlFontFolders.Walk(["/f"], Tree(one)));
        Assert.Equal(expected, SdlFontFolders.Walk(["/f"], Tree(other)));
    }

    [Fact]
    public void A_cycle_of_links_ends_and_a_linked_folder_is_read_once()
    {
        int reads = 0;
        List<string> files = SdlFontFolders.Walk(["/f"], Tree(new()
        {
            ["/f"] = ["a/", "up@/f", "same@/f/a"],
            ["/f/a"] = ["1.ttf", "back@/f"],
        }, () => Assert.True(++reads < 100, "the walk does not end")));
        Assert.Equal(["/f/a/1.ttf"], files);
        Assert.Equal(2, reads);
    }

    [Fact]
    public void A_font_root_inside_a_root_that_is_too_large_is_still_read_completely()
    {
        // The inner root is one of the last folders that the outer one reaches; its subfolder would be beyond the limit.
        FontFolderContent? Home(string folder) => folder switch
        {
            "/home" => new([], [.. Enumerable.Range(0, SdlFontFolders.MaxFolders - 2).Select(i => ($"/home/a{i:0000}", (string?)null)), ("/home/fonts", null)]),
            "/home/fonts" => new([], [("/home/fonts/family", null)]),
            "/home/fonts/family" => new(["/home/fonts/family/x.ttf"], []),
            _ => new([], []),
        };
        Assert.Equal(["/home/fonts/family/x.ttf"], SdlFontFolders.Walk(["/home", "/home/fonts"], Home));
    }

    [Fact]
    public void A_deep_or_wide_tree_is_left_after_a_limit_and_the_next_root_is_still_searched()
    {
        int reads = 0;
        // Every folder has two new ones: without a limit this never ends.
        FontFolderContent? Endless(string folder)
        {
            Assert.True(++reads < 10_000, "the walk does not end");
            return folder.StartsWith("/fonts", StringComparison.Ordinal)
                ? new FontFolderContent([folder + "/x.ttf"], [])
                : new FontFolderContent([], [.. Enumerable.Range(0, 20).Select(i => ($"{folder}/{i}", (string?)null))]);
        }
        Assert.Equal(["/fonts/x.ttf"], SdlFontFolders.Walk(["/home", "/fonts"], Endless));

        reads = 0;
        FontFolderContent? Deep(string folder)
        {
            Assert.True(++reads < 10_000, "the walk does not end");
            return new FontFolderContent([], [(folder + "/d", null)]);
        }
        Assert.Empty(SdlFontFolders.Walk(["/deep"], Deep));
        Assert.True(reads < 20);
    }

    [Fact]
    public void A_folder_that_cannot_be_read_is_left_out() =>
        Assert.Equal(["/f/ok/1.ttf"], SdlFontFolders.Walk(["/missing", "/f"], Tree(new()
        {
            ["/f"] = ["closed/", "ok/"],
            ["/f/ok"] = ["1.ttf"],
        })));

    [Fact]
    public void Real_folders_are_read_and_a_link_back_up_ends()
    {
        string root = Directory.CreateTempSubdirectory("tsv-fonts-").FullName;
        try
        {
            string family = Directory.CreateDirectory(Path.Combine(root, "family")).FullName;
            File.WriteAllText(Path.Combine(family, "One.TTF"), "");
            File.WriteAllText(Path.Combine(family, "readme.txt"), "");
            try
            {
                Directory.CreateSymbolicLink(Path.Combine(family, "up"), root);
                File.CreateSymbolicLink(Path.Combine(family, "Gone.ttf"), Path.Combine(root, "nothing.ttf"));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // Windows without the right to create links
            Assert.Equal([Path.Combine(family, "One.TTF")], SdlFontFolders.Walk([root, Path.Combine(root, "missing")], SdlFontFolders.Read));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void A_file_name_is_found_in_another_case_but_the_exact_one_comes_first()
    {
        Assert.Equal("/a/Arial.ttf", SdlFontFolders.Find(["/a/Arial.ttf", "/a/Other.ttf"], "arial.ttf"));
        Assert.Equal("/b/arial.ttf", SdlFontFolders.Find(["/a/Arial.ttf", "/b/arial.ttf"], "arial.ttf"));
        Assert.Null(SdlFontFolders.Find(["/a/Arial.ttf"], "arialbd.ttf"));
    }

    [Theory]
    [InlineData("JetBrains Mono", "JetBrainsMono-Regular.ttf", "JetBrainsMono-Bold.ttf JetBrainsMono-Italic.ttf JetBrainsMono-Medium.ttf JetBrainsMono-Regular.ttf")]
    [InlineData("DejaVu Sans Mono", "DejaVuSansMono.ttf", "DejaVuSans-Bold.ttf DejaVuSans.ttf DejaVuSansMono-Bold.ttf DejaVuSansMono.ttf")]
    [InlineData("DejaVu Sans Mono Bold", "DejaVuSansMono-Bold.ttf", "DejaVuSans.ttf DejaVuSansMono.ttf DejaVuSansMono-Bold.ttf")]
    [InlineData("DejaVu Sans Mono Bold", "DejaVuSansMono.ttf", "DejaVuSans.ttf DejaVuSansMono.ttf")]
    [InlineData("Ubuntu Mono", "UbuntuMono-R.ttf", "UbuntuMono-B.ttf UbuntuMono-BI.ttf UbuntuMono-R.ttf UbuntuMono-RI.ttf")]
    [InlineData("Ubuntu", "Ubuntu-R.ttf", "Ubuntu-B.ttf Ubuntu-Th.ttf UbuntuMono-B.ttf UbuntuMono-R.ttf Ubuntu-R.ttf")]
    [InlineData("free mono", "FreeMono.ttf", "FreeMonoBold.ttf FreeMonoBoldOblique.ttf FreeMono.ttf")]
    [InlineData("Fira Code", "FiraCodeNerdFont-Retina.ttf", "FiraCodeNerdFont-Bold.ttf FiraCodeNerdFont-Retina.ttf")]
    [InlineData("liberationmono-regular.ttf", "LiberationMono-Regular.ttf", "LiberationMono-Bold.ttf LiberationMono-Regular.ttf")]
    [InlineData("Only Bold", "OnlyBold-Italic.ttf", "OnlyBold-Italic.ttf")]
    [InlineData("Nothing", null, "DejaVuSans.ttf")]
    public void The_regular_face_of_a_named_font_wins(string name, string? expected, string files) =>
        Assert.Equal(expected, SdlFontFolders.BestNameMatch(name, files.Split(' ')));

    [Fact]
    public void Interface_and_fallback_fonts_are_found_in_family_folders()
    {
        string[] files = ["/s/cjk/NotoSansCJK-Regular.ttc", "/s/dv/DejaVuSans-Bold.ttf", "/s/dv/DejaVuSans.ttf", "/s/emoji/NotoColorEmoji.ttf"];
        Assert.Equal(("/s/dv/DejaVuSans.ttf", "/s/dv/DejaVuSans-Bold.ttf"), SdlFontFolders.UiFont(files));

        SdlFallbackFont[] candidates = [new(SdlFallbackFontRole.Emoji, "/fixed/e.ttf"), new(SdlFallbackFontRole.Cjk, "/fixed/c.ttc"), new(SdlFallbackFontRole.Symbol, "/fixed/s.ttf")];
        var chain = SdlFallbackFontChain.Resolve(null, SdlFontFolders.WithInstalled(candidates, _ => false, () => files), p => p.StartsWith("/s/", StringComparison.Ordinal));
        Assert.Equal([new(SdlFallbackFontRole.Emoji, files[3]), new(SdlFallbackFontRole.Cjk, files[0]), new(SdlFallbackFontRole.Symbol, files[2])], chain);

        // A font at its known place is used as before, and nothing is searched.
        Assert.Equal(candidates, SdlFontFolders.WithInstalled(candidates, _ => true, () => throw new InvalidOperationException("searched")));
    }
}
