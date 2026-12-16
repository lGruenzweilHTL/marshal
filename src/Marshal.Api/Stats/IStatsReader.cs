namespace Marshal.Api.Stats;

/// <summary>The sections of <see cref="StatsResponse"/>.</summary>
[Flags]
internal enum StatsSections
{
    None = 0,
    Cost = 1,
    Attention = 2,
    Tasks = 4,
}

/// <summary>
/// Assembles counts and states of the current owner from existing interfaces. Reads only the requested sections.
/// </summary>
internal interface IStatsReader
{
    Task<StatsResponse> ReadAsync(StatsSections sections, CancellationToken cancellationToken);
}
