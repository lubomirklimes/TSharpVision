using System.Buffers.Binary;
using System.IO.Compression;
using System.Text.Json;
using TSharpVision.Constants;
using TSharpVision.ThemeDesigner.Dialogs;
using TSharpVision.ThemeDesigner.Editing;

namespace TSharpVision.ThemeDesigner.Tests;

/// <summary>TV20e-8b-3: the logo's properties and Import into theme through real events, the file dialog included.</summary>
public sealed class DesignerLogoTests
{
    private const string Button = "Import into theme";
    private const string Picker = "Import logo into theme";
    private const string PathKey = ThemeProperties.LogoPathKey;

    private static string Source(Workspace work, string name, byte red = 0x33)
    {
        string folder = Directory.CreateDirectory(Path.Combine(work.Root, "dl")).FullName;
        string file = Path.Combine(folder, name);
        File.WriteAllBytes(file, TinyPng(red));
        return file;
    }

    // A 2 x 2 RGB PNG.
    private static byte[] TinyPng(byte red)
    {
        using var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        Chunk("IHDR", [0, 0, 0, 2, 0, 0, 0, 2, 8, 2, 0, 0, 0]);
        using var pixels = new MemoryStream();
        using (var z = new ZLibStream(pixels, CompressionLevel.Optimal, leaveOpen: true))
            z.Write([0, red, 0, 0, red, 0, 0, 0, red, 0, 0, red, 0, 0]);
        Chunk("IDAT", pixels.ToArray());
        Chunk("IEND", []);
        return png.ToArray();

        void Chunk(string type, byte[] data)
        {
            byte[] body = [.. System.Text.Encoding.ASCII.GetBytes(type), .. data];
            Span<byte> number = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
            png.Write(number);
            png.Write(body);
            uint crc = 0xFFFFFFFF;
            foreach (byte b in body)
            {
                crc ^= b;
                for (int k = 0; k < 8; k++) crc = (crc & 1) != 0 ? 0xEDB88320 ^ crc >> 1 : crc >> 1;
            }
            BinaryPrimitives.WriteUInt32BigEndian(number, ~crc);
            png.Write(number);
        }
    }

    private static DesignerHarness Select(DesignerHarness h, string key) =>
        h.Key(Keys.kbCtrlF).Type(key).Key(Keys.kbEnter).Key(Keys.kbCtrlPgUp)
            .Do(() => Assert.Equal(key, h.Editor.Current!.Key), $"select {key}");

    private static DesignerHarness Import(DesignerHarness h, string file) =>
        h.ClickButton(Button).Do(() => Assert.Equal(Picker, h.ModalTitle()), "the file dialog").Type(file).Key(Keys.kbEnter);

    private static DesignerHarness OpenLogo(DesignerHarness h)
    {
        Select(h, PathKey).Key(Keys.kbEnter).Do(() => Assert.IsType<LogoDialog>(h.Modal()), "the logo dialog");
        return h;
    }

    private static JsonElement Logo(string file)
    {
        using JsonDocument json = JsonDocument.Parse(File.ReadAllBytes(file));
        return json.RootElement.GetProperty("assets").GetProperty("logo").Clone();
    }

    [Theory]
    [InlineData(80, 25)]
    [InlineData(120, 37)]
    public void Import_every_option_save_reset(int columns, int rows)
    {
        using var work = new Workspace();
        string source = Source(work, "Mark.png");
        string file = work.Theme("brand");
        string folder = Path.GetDirectoryName(file)!;
        using var h = new DesignerHarness(work.Root, openPath: file, columns: (ushort)columns, rows: (ushort)rows);
        OpenLogo(h).Do(() =>
        {
            TRect bounds = h.Modal()!.GetBounds();
            Assert.True(bounds.a.x >= 0 && bounds.a.y >= 0 && bounds.b.x <= h.App.DeskTop!.size.x && bounds.b.y <= h.App.DeskTop.size.y);
            foreach (string word in new[] { "Path", Button, "OK", "Cancel", "1024 x 1024", "in use." })
                Assert.Contains(word, h.Screen());
        });
        Import(h, source)
            .Do(() => Assert.Equal("Mark.png", ((LogoDialog)h.Modal()!).PathInput.Data))
            .Do(() => Assert.False(h.Editor.Session.IsDirty))
            .Key(Keys.kbEnter)
            .Do(() =>
            {
                Assert.True(h.Editor.Session.IsDirty);
                Assert.Equal([file], Directory.GetFiles(folder)); // nothing before Save
            });
        Select(h, "assets.logo.placement").Key(Keys.kbEnter)
            .Do(() => Assert.IsType<ChoiceDialog>(h.Modal()))
            .Key(Keys.kbDown, 4).Key(Keys.kbEnter);
        Select(h, "assets.logo.maxWidthCells").Key(Keys.kbEnter).Type("40").Key(Keys.kbEnter);
        Select(h, "assets.logo.maxHeightCells").Key(Keys.kbEnter).Type("5").Key(Keys.kbEnter);
        Select(h, "assets.logo.opacity").Key(Keys.kbEnter).Type("0.05").Key(Keys.kbEnter)
            .Do(() => Assert.Equal("*•", SelectedRow.Status(h)))
            .Key(Keys.kbF2).ClickButton("OK")
            .Do(() =>
            {
                Assert.False(h.Editor.Session.IsDirty);
                JsonElement logo = Logo(file);
                Assert.Equal(("Mark.png", "center", 40, 5, 0.05), (logo.GetProperty("path").GetString(),
                    logo.GetProperty("placement").GetString(), logo.GetProperty("maxWidthCells").GetInt32(),
                    logo.GetProperty("maxHeightCells").GetInt32(), logo.GetProperty("opacity").GetDouble()));
                Assert.Equal(File.ReadAllBytes(source), File.ReadAllBytes(Path.Combine(folder, "Mark.png")));
            })
            .Key(Keys.kbF4)
            .Do(() =>
            {
                Assert.Contains("default", h.Editor.StatusText);
                Assert.Equal("1", h.Editor.Value.Data);
            });
        Select(h, PathKey).Key(Keys.kbF4)
            .Do(() => Assert.False(h.Editor.Session.HasOwnLogo))
            .Key(Keys.kbF2).Alt('X');
        h.Run();
        Assert.DoesNotContain("assets", File.ReadAllText(file));
        Assert.True(File.Exists(source));
    }

    [Theory]
    [InlineData("assets.logo.maxWidthCells", "2.5")]
    [InlineData("assets.logo.maxWidthCells", "0")]
    [InlineData("assets.logo.maxHeightCells", "101")]
    [InlineData("assets.logo.opacity", "0.04")]
    public void An_option_outside_its_rule_is_kept_as_typed_and_blocks(string key, string text)
    {
        using var work = new Workspace();
        string file = work.Theme("brand", """ "assets": { "logo": { "path": "logo.png" } } """);
        File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(file)!, "logo.png"), TinyPng(0x10));
        using var h = new DesignerHarness(work.Root, openPath: file);
        Select(h, key).Key(Keys.kbEnter).Type(text)
            .Do(() =>
            {
                Assert.True(h.Editor.Session.IsInvalid(key));
                Assert.Contains(key, h.Editor.Session.Problems.First(p => p.IsError).Text);
            })
            .Key(Keys.kbEsc)
            .Do(() => Assert.False(h.Editor.Session.HasErrors));
        h.Key(Keys.kbCtrlW);
        h.Alt('X').Run();
    }

    [Fact]
    public void A_new_theme_imports_before_it_has_a_folder()
    {
        using var work = new Workspace();
        string source = Source(work, "early.png");
        using var h = new DesignerHarness(work.Root);
        h.Key(Keys.kbEnter).Type("fresh").Key(Keys.kbTab).Type("Fresh").Key(Keys.kbEnter);
        OpenLogo(h);
        Import(h, source).Key(Keys.kbEnter)
            .Do(() => Assert.Empty(Directory.GetDirectories(h.Themes)))
            .Key(Keys.kbF2).Key(Keys.kbEnter) // Save As
            .Alt('X').Run();
        string folder = Path.Combine(work.Themes, "fresh");
        Assert.Equal("early.png", Logo(Path.Combine(folder, "theme.json")).GetProperty("path").GetString());
        Assert.True(File.Exists(Path.Combine(folder, "early.png")));
    }

    [Fact]
    public void Cancel_in_either_dialog_imports_nothing()
    {
        using var work = new Workspace();
        string source = Source(work, "no.png");
        string file = work.Theme("brand");
        string before = File.ReadAllText(file);
        using var h = new DesignerHarness(work.Root, openPath: file);
        OpenLogo(h).ClickButton(Button).Do(() => Assert.Equal(Picker, h.ModalTitle())).Key(Keys.kbEsc);
        Import(h, source).Key(Keys.kbEsc)
            .Do(() =>
            {
                Assert.False(h.Editor.Session.IsDirty);
                Assert.False(h.Editor.Session.CanUndo);
                Assert.False(h.Editor.Session.HasOwnLogo);
            })
            .Alt('X').Run();
        Assert.Equal([file], Directory.GetFiles(Path.GetDirectoryName(file)!));
        Assert.Equal(before, File.ReadAllText(file));
    }

    [Fact]
    public void A_file_that_is_not_an_image_is_reported_and_changes_nothing()
    {
        using var work = new Workspace();
        string source = Source(work, "not.png");
        File.WriteAllText(source, "plain text");
        string file = work.Theme("brand");
        using var h = new DesignerHarness(work.Root, openPath: file);
        OpenLogo(h);
        Import(h, source)
            .Do(() => Assert.Equal("Error", h.ModalTitle()))
            .Key(Keys.kbEsc)
            .Do(() => Assert.Equal("", ((LogoDialog)h.Modal()!).PathInput.Data))
            .Key(Keys.kbEsc).Alt('X').Run();
    }

    [Fact]
    public void An_import_is_one_step_that_redo_brings_back_whole()
    {
        using var work = new Workspace();
        string source = Source(work, "step.png");
        string file = work.Theme("brand");
        using var h = new DesignerHarness(work.Root, openPath: file);
        OpenLogo(h);
        Import(h, source).Key(Keys.kbEnter)
            .Key(Keys.kbCtrlZ)
            .Do(() => Assert.False(h.Editor.Session.IsDirty))
            .Key(Keys.kbCtrlY).Key(Keys.kbF2).ClickButton("OK")
            .Alt('X').Run();
        Assert.True(File.Exists(Path.Combine(Path.GetDirectoryName(file)!, "step.png")));
    }

    [Fact]
    public void An_inherited_logo_is_explained_and_replacing_it_keeps_its_options()
    {
        using var work = new Workspace();
        string parent = work.Theme("parent",
            """ "assets": { "logo": { "path": "base.png", "placement": "top-left", "maxWidthCells": 30 } } """);
        File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(parent)!, "base.png"), TinyPng(0x80));
        string source = Source(work, "own.png");
        string file = work.Theme("child", baseTheme: "parent");
        using var h = new DesignerHarness(work.Root, openPath: file);
        Select(h, "assets.logo.maxWidthCells")
            .Do(() =>
            {
                Assert.Equal("30", h.Editor.Value.Data);
                Assert.Contains("Set Logo file first", h.Screen());
            })
            .Key(Keys.kbEnter)
            .Do(() => Assert.Contains("own logo", h.Editor.StatusText));
        Select(h, "assets.logo.placement").Key(Keys.kbEnter)
            .Do(() =>
            {
                Assert.Null(h.Modal());
                Assert.Contains("own logo", h.Editor.StatusText);
            })
            .Alt('E').Type("l")
            .Do(() =>
            {
                Assert.IsType<LogoDialog>(h.Modal());
                Assert.Contains("Inherited from parent", h.Screen());
            });
        Import(h, source).Key(Keys.kbEnter)
            .Do(() => Assert.Equal("top-left", h.Editor.Session.Document.GetProperty("assets.logo.placement").Value!.Choice))
            .Key(Keys.kbCtrlZ)
            .Do(() => Assert.False(h.Editor.Session.IsDirty)) // path and options: one step
            .Key(Keys.kbCtrlY).Key(Keys.kbF2).ClickButton("OK")
            .Alt('X').Run();

        JsonElement logo = Logo(file);
        Assert.Equal(("own.png", "top-left", 30), (logo.GetProperty("path").GetString(),
            logo.GetProperty("placement").GetString(), logo.GetProperty("maxWidthCells").GetInt32()));
        Assert.False(logo.TryGetProperty("opacity", out _));
        Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(file)!, "base.png"))); // never copied silently
    }

    [Fact]
    public void The_assets_group_lists_the_five_keys()
    {
        using var work = new Workspace();
        using var h = new DesignerHarness(work.Root, openPath: work.Theme("brand"));
        h.Alt('G').Key(Keys.kbCtrlPgUp).Key(Keys.kbDown, ThemeProperties.Groups.ToList().IndexOf(PropertyHelp.AssetsGroup))
            .Do(() =>
            {
                Assert.Equal(5, h.Editor.Rows.Count);
                Assert.All(h.Editor.Rows, r => Assert.StartsWith(ThemeProperties.LogoPrefix, r.Key, StringComparison.Ordinal));
            })
            .Alt('X').Run();
    }

    [Fact]
    public void The_preview_makes_room_for_a_logo_only_when_the_theme_has_one()
    {
        using var work = new Workspace();
        string source = Source(work, "seen.png");
        var service = new RecordingService(Path.Combine(work.Root, "staging"));
        using var h = new DesignerHarness(work.Root, () => service, work.Theme("brand"));
        h.Key(Keys.kbShiftF9).Do(() => Assert.False(h.App.PreviewWindow!.HasLogo)).Key(Keys.kbF8);
        OpenLogo(h);
        Import(h, source).Key(Keys.kbEnter).Key(Keys.kbF2).ClickButton("OK").Key(Keys.kbShiftF9)
            .Do(() =>
            {
                Assert.True(h.App.PreviewWindow!.HasLogo);
                Assert.Contains(DesignerHarness.Find<TBackground>(h.App.PreviewWindow), b => b.size.y >= 3);
            })
            .Key(Keys.kbF8).Alt('X').Run();
    }
}
