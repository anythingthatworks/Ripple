namespace Ripple.Tests;

/// <summary>
/// Tests that measure time against a budget. They run on their own, after the parallel tests, so CPU-heavy tests running
/// alongside them do not decide whether they pass.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class TimingCollection
{
    public const string Name = "Timing";
}
