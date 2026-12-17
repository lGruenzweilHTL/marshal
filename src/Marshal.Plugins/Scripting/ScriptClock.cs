using System.Globalization;
using Jint.Runtime;

namespace Marshal.Plugins.Scripting;

/// <summary><c>Date</c> of a script: Marshal's clock in the user's time zone.</summary>
internal sealed class ScriptClock(TimeProvider time, TimeZoneInfo timeZone) : ITimeSystem
{
    private readonly DefaultTimeSystem _dates = new(timeZone, CultureInfo.InvariantCulture);

    public TimeZoneInfo DefaultTimeZone => timeZone;

    public DateTimeOffset GetUtcNow() => time.GetUtcNow();

    public bool TryParse(string date, out long epochMilliseconds) => _dates.TryParse(date, out epochMilliseconds);

    public TimeSpan GetUtcOffset(long epochMilliseconds) => _dates.GetUtcOffset(epochMilliseconds);
}
