using TSharpVision.Drivers.SDL.Gpu;

namespace TSharpVision.Drivers.SDL.Tests.Gpu;

/// <summary>The one end of a presented frame's command buffer, for every way it can go. The native calls are recorded, not made.</summary>
public sealed class GpuCommandBufferTests
{
    private readonly List<string> _calls = [];
    private bool _acquireAnswer = true, _submitAnswer = true;
    private IntPtr _buffer = new(1), _image = new(2);

    private GpuCommandBuffer New() => new(new GpuFrameCalls
    {
        AcquireCommandBuffer = _ => { _calls.Add("acquire"); return _buffer; },
        AcquireImage = (IntPtr b, IntPtr w, out IntPtr t, out uint x, out uint y) =>
        {
            _calls.Add("image");
            (t, x, y) = (_image, 10, 20);
            return _acquireAnswer;
        },
        Submit = _ => { _calls.Add("submit"); return _submitAnswer; },
        Cancel = _ => { _calls.Add("cancel"); return true; },
        Error = () => "simulated",
    });

    [Fact]
    public void A_frame_with_an_image_is_submitted_once()
    {
        GpuCommandBuffer b = New();
        Assert.True(b.Acquire(IntPtr.Zero));
        Assert.True(b.AcquireImage(IntPtr.Zero, out IntPtr image, out uint w, out uint h));
        Assert.Equal((_image, 10u, 20u), (image, w, h));
        Assert.True(b.Submit());
        b.Abandon();
        Assert.Equal(["acquire", "image", "submit"], _calls);
    }

    [Theory]
    [InlineData(true)]  // no image now
    [InlineData(false)] // an error
    public void Without_an_image_the_buffer_is_cancelled_once(bool answer)
    {
        (_acquireAnswer, _image) = (answer, IntPtr.Zero);
        GpuCommandBuffer b = New();
        b.Acquire(IntPtr.Zero);
        Assert.Equal(answer, b.AcquireImage(IntPtr.Zero, out _, out _, out _));
        b.Abandon();
        b.Abandon();
        Assert.Equal(["acquire", "image", "cancel"], _calls);
    }

    [Fact]
    public void An_abandoned_buffer_that_holds_an_image_is_submitted_because_SDL_forbids_to_cancel_it()
    {
        GpuCommandBuffer b = New();
        b.Acquire(IntPtr.Zero);
        b.AcquireImage(IntPtr.Zero, out _, out _, out _);
        b.Abandon();
        b.Abandon();
        Assert.Equal(["acquire", "image", "submit"], _calls);
    }

    [Fact]
    public void A_failed_submission_ends_the_buffer_and_it_is_not_touched_again()
    {
        _submitAnswer = false;
        GpuCommandBuffer b = New();
        b.Acquire(IntPtr.Zero);
        b.AcquireImage(IntPtr.Zero, out _, out _, out _);
        Assert.False(b.Submit());
        b.Abandon();
        bool refused = false;
        try { b.Submit(); } catch (InvalidOperationException) { refused = true; }
        Assert.True(refused);
        Assert.Equal(["acquire", "image", "submit"], _calls);
    }

    [Fact]
    public void A_buffer_that_could_not_be_acquired_has_nothing_to_end()
    {
        _buffer = IntPtr.Zero;
        GpuCommandBuffer b = New();
        Assert.False(b.Acquire(IntPtr.Zero));
        b.Abandon();
        Assert.Equal(["acquire"], _calls);
    }

    [Theory]
    [InlineData("Failed to create texture! Error Code: text (0x887A0005)", true)]
    [InlineData("(0x887a0006)", true)]
    [InlineData("(0x887A0007)", true)]
    [InlineData("(0x887A0020)", true)]
    [InlineData("vkQueuePresentKHR VK_ERROR_DEVICE_LOST", true)]
    [InlineData("vkQueuePresentKHR VK_ERROR_OUT_OF_DATE_KHR", false)]
    [InlineData("Out of memory (0x8007000E)", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void A_lost_device_is_recognized_by_the_error_text(string? error, bool lost) => Assert.Equal(lost, GpuDeviceLoss.In(error));
}
