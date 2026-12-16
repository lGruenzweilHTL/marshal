using System.Reflection;

namespace Marshal.Api.Health;

/// <summary>Marshal's version as built (the informational version, including the commit when built from source).</summary>
internal static class AppVersion
{
    public static string Current { get; } =
        typeof(AppVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";
}
