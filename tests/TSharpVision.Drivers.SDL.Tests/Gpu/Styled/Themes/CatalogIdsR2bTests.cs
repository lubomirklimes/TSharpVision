using TSharpVision.Drivers.SDL.Gpu.Styled;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>TV20-R2b (R2A-N07): every catalog entry id names exactly one entry.</summary>
public sealed class CatalogIdsR2bTests
{
    [Fact]
    public void A_duplicate_id_is_listed_under_its_folder_and_selecting_it_never_applies_the_winner()
    {
        using var files = new ThemeTestFiles();
        files.Theme("a-first", ThemeTestFiles.Json("same"));
        files.Theme("b-second", """{ "schemaVersion": 1, "id": "same", "name": "Second", "baseTheme": "modern-dark" }""");

        StyledThemeCatalog catalog = StyledThemeCatalog.Discover(files.Root);

        Assert.Equal(catalog.Entries.Count, catalog.Entries.Select(e => e.Id).Distinct(StringComparer.Ordinal).Count());
        StyledThemeEntry winner = catalog.Find("same")!;
        Assert.True(winner.IsValid);
        Assert.Equal("a-first", winner.FolderName);
        StyledThemeEntry duplicate = catalog.Find("invalid:b-second")!;
        Assert.False(duplicate.IsValid);
        Assert.Equal("Second", duplicate.Name);
        Assert.Contains("duplicate id 'same' (already defined in folder 'a-first')", Assert.Single(duplicate.Errors));

        var target = new ThemeTestFiles.Target();
        var manager = new StyledThemeManager(target, files.Root);
        Assert.False(manager.Apply("invalid:b-second").Success);
        Assert.Empty(target.Applied);
        Assert.True(manager.Apply("same").Success);
        Assert.Equal("a-first", manager.Catalog.Find(manager.ActiveId)!.FolderName);
    }
}
