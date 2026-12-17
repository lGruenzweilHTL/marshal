namespace Marshal.Plugins.Tests.Scripting;

/// <summary>Tests that measure allocations of the whole process, so nothing may run next to them.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class MeasuredTests
{
    public const string Name = "Measured";
}
