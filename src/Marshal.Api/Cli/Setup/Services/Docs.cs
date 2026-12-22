namespace Marshal.Api.Cli.Setup.Services;

/// <summary>Where the documentation of a service lives.</summary>
internal static class Docs
{
    private const string Base = "https://lgruenzweilhtl.github.io/marshal/";

    public static string Page(string path) => $"{Base}{path}/";
}
