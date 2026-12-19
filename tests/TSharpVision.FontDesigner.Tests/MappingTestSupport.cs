using TSharpVision.FontDesigner.Import;
using TSharpVision.FontDesigner.Mapping;
using TSharpVision.Tvf;

namespace TSharpVision.FontDesigner.Tests;

/// <summary>TV20e-8d-4d: the fonts and profiles of the mapping tests.</summary>
internal static class MappingTest
{
    public static string Folder => Path.Combine(AppContext.BaseDirectory, MappingCatalog.FolderName);

    public static MappingProfile BuiltIn(string id) =>
        MappingProfileReader.ReadFile(Path.Combine(Folder, id + MappingProfileReader.Extension), Folder);

    public static TvfFont Sample => TvfReader.ReadFile(Synthetic.Sample);

    /// <summary>The screen-layout bytes through the importer's own raw path.</summary>
    public static TvfFont ScreenImport() => BitmapImport.ImportRaw(ScreenLayoutFont.Bytes(Sample), new ImportShape(8, 8, 128, 7),
        ImportLayout.Rows, 0, BitOrder.MostSignificantFirst, "screen.bin").Font;

    public static MappingProposal Propose(TvfFont font, MappingProfile profile) =>
        new(font, profile, MappingAddress.For(font, profile));

    /// <summary>A profile by glyph IDs around the entries given.</summary>
    public static string Json(string entries, string extra = "", string source = """{ "space": "glyphId" }""") => $$"""
        {
          "schemaVersion": 1,
          "id": "test",
          "name": "Test",
          "description": "A profile of a test.",
          "source": {{source}},{{extra}}
          "entries": [{{entries}}]
        }
        """;

    public static MappingProfile Read(string json) =>
        MappingProfileReader.Read(System.Text.Encoding.UTF8.GetBytes(json), "test.tvmap.json");
}
