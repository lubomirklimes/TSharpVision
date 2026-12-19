using Xunit;

// The designer tests share global Turbo Vision state (display driver, event queue,
// stream registry), so they run one at a time.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
