namespace Marshal.Abstractions.Runs;

/// <summary>Counts and latency of the runs in a time range; no run content.</summary>
/// <param name="Count">Runs that started in the range.</param>
/// <param name="Failed">Of those, runs that ended with an error.</param>
/// <param name="MedianTimeToFirstDeltaMs">Median milliseconds to the first reply delta over runs that recorded one; null when none did.</param>
public sealed record RunStats(int Count, int Failed, int? MedianTimeToFirstDeltaMs);
