using System.Globalization;
using TSharpVision.Drivers.SDL.Themes;
using TSharpVision.ThemeDesigner.Editing;

namespace TSharpVision.ThemeDesigner.Tests;

/// <summary>TV20e-8b-1: the designer's wording and session over the driver's typed keys.</summary>
public sealed class DesignerPropertyModelTests
{
    private static EditSession NewSession() =>
        new(StyledThemeDocument.Create("x", "X", "", "modern-light", null), overwriteConfirmed: false);

    private static ThemeProperty Row(string key) => ThemeProperties.Rows.Single(r => r.Key == key);

    [Fact]
    public void The_wording_covers_exactly_the_drivers_keys_and_values()
    {
        Assert.Equal(StyledThemeDocument.PropertyKeys, PropertyHelp.All.Select(h => h.Key));
        Assert.Equal(StyledThemeDocument.PropertyKeys, ThemeProperties.Rows.Where(r => r.IsTyped).Select(r => r.Key));
        Assert.DoesNotContain(ThemeProperties.Rows, r => r.Group == ThemeProperties.Other);

        var document = NewSession().Document;
        foreach (PropertyHelp help in PropertyHelp.All)
        {
            StyledThemeProperty property = document.GetProperty(help.Key);
            Assert.Equal(property.Choices, help.Values.Select(v => v.Name));
            Assert.All(help.Values, v => Assert.InRange(v.Meaning.Length, 1, 45));
            Assert.InRange(help.WhenUnset.Length, 1, 14);
            Assert.True(help.Summary.Length > 0 && help.Detail.Length > 0, help.Key);
            if (property.Kind == StyledThemePropertyKind.Number) Assert.NotEqual("", help.Unit);
            if (property.Value == null) Assert.NotEqual("-", help.WhenUnset); // a null always has a name
        }
        Assert.Equal(ThemeProperties.Rows.Count, ThemeProperties.Rows.Select(r => r.Label).Distinct().Count());
    }

    [Fact]
    public void Every_section_is_a_group_and_the_decoration_subgroups_partition_it()
    {
        ThemeProperty[] typed = ThemeProperties.Rows.Where(r => r.IsTyped).ToArray();
        foreach ((string group, int count) in new[] { ("Metrics", 11), ("Decoration", 23), ("Typography", 15) })
        {
            Assert.Contains(group, ThemeProperties.Groups);
            Assert.Equal(count, typed.Count(r => r.IsIn(group)));
        }
        foreach (ThemeProperty row in typed) Assert.Contains(row.Group, ThemeProperties.Groups);
        Assert.All(ThemeProperties.Groups, g => Assert.InRange(g.Length, 1, 15));
    }

    [Fact]
    public void A_decimal_comma_is_not_a_number_whatever_the_os_culture()
    {
        CultureInfo culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("cs-CZ");
            EditSession session = NewSession();
            ThemeProperty gap = Row("metrics.focusRingGap");
            Assert.Equal("2.5", session.Text(gap));
            session.Edit(gap, "1,5");
            Assert.True(session.IsInvalid(gap.Key));
            Assert.Contains("from 0 to 6", session.Problems.First(p => p.IsError).Text);
            session.Edit(gap, "1.5");
            Assert.Equal(1.5, session.Document.GetProperty(gap.Key).Value!.Number);
            Assert.False(session.HasErrors);
        }
        finally { CultureInfo.CurrentCulture = culture; }
    }

    [Fact]
    public void Text_is_never_taken_for_a_choice_or_a_font()
    {
        EditSession session = NewSession();
        foreach (string key in new[] { "decoration.corners", ThemeProperties.UiFontKey })
        {
            session.Edit(Row(key), "anything");
            Assert.False(session.IsEdited(Row(key))); // a new document is dirty by itself
            Assert.DoesNotContain(session.Problems, p => !p.IsNote); // TV20e-8b-3: Modern Light itself has notes
        }
        Assert.NotNull(session.Choose(Row("decoration.corners"), "wavy"));
        Assert.False(session.IsEdited(Row("decoration.corners")));
    }

    [Fact]
    public void A_list_is_shown_as_its_first_font_and_how_many_follow()
    {
        EditSession session = NewSession();
        ThemeProperty font = Row(ThemeProperties.UiFontKey);
        Assert.Equal("System UI font", session.Shown(font));
        Assert.Null(session.SetFonts(font, ["system:tsv-none.ttf", "system:tsv-none-2.ttf", "system:tsv-none-3.ttf"]));
        Assert.Equal("system:tsv-none.ttf +2", session.Shown(font));
        Assert.Contains(session.Problems, p => !p.IsError && p.Key == ThemeProperties.UiFontKey); // not installed
    }
}
