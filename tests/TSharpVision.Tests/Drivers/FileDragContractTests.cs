using Xunit;
using TSharpVision.Drivers;

namespace TSharpVision.Tests.Drivers;

/// <summary>TV-DND-1: the values of the file drag and drop capabilities, and who does not have them.</summary>
public sealed class FileDragContractTests
{
    [Fact]
    public void The_paths_of_a_drop_are_a_copy_nobody_can_change()
    {
        var source = new List<string> { "b", "a", "b" };
        var dropped = new FilesDroppedEventArgs(source, new TPoint(3, 4));
        source.Clear();
        Assert.Equal(["b", "a", "b"], dropped.Paths);
        Assert.Throws<NotSupportedException>(() => ((IList<string>)dropped.Paths)[0] = "x");
        Assert.Equal(new TPoint(3, 4), dropped.Position);
        Assert.Null(new FilesDroppedEventArgs([], null).Position);
        Assert.Throws<ArgumentNullException>(() => new FilesDroppedEventArgs(null!, null));
        Assert.Throws<ArgumentNullException>(() => new FilesDroppedEventArgs([null!], null));
    }

    [Fact]
    public void Moving_cannot_be_expressed_and_a_default_result_is_no_success()
    {
        Assert.Equal(["None", "Copy", "Link"], Enum.GetNames<FileDragEffects>());
        FileDragResult nothing = default;
        Assert.Equal(FileDragStatus.Unavailable, nothing.Status);
        Assert.Equal(FileDragEffects.None, nothing.Effect);
        Assert.Equal("Dropped (Copy)", new FileDragResult(FileDragStatus.Dropped, FileDragEffects.Copy).ToString());
        Assert.Equal("Unavailable (RequiresSta)",
            new FileDragResult(FileDragStatus.Unavailable, availability: FileDragAvailability.RequiresSta).ToString());
    }

    [Fact]
    public void The_null_driver_has_neither_capability()
    {
        object driver = new NullDriver(80, 25);
        Assert.False(driver is IFileDragDriver);
        Assert.False(driver is IFileDropDriver);
    }
}
