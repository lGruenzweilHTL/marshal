namespace Marshal.Api.Cli.Setup;

/// <summary>What <c>marshal init</c> takes from the image it runs in.</summary>
/// <param name="ExampleDirectory">The example configuration (<c>/app/config.example</c>).</param>
/// <param name="UpdateScriptPath"><c>update.sh</c> of this release, or null when the build has none.</param>
/// <param name="Version">The version of this release.</param>
/// <param name="Chown">Sets the owner of a path (uid, gid); false when not allowed.</param>
/// <param name="Image">The user Marshal runs as in the image.</param>
/// <param name="TemplatesDirectory">The templates embedded in the image (the plugin quickstart); empty when there are none.</param>
internal sealed record InitEnvironment(string ExampleDirectory, string? UpdateScriptPath, string Version, Func<string, int, int, bool> Chown, ImageUser Image, string TemplatesDirectory = "")
{
    /// <summary>The environment of the running image: files next to the app, the passwd entry of <c>app</c>.</summary>
    public static InitEnvironment Current()
    {
        string baseDirectory = AppContext.BaseDirectory;
        string script = Path.Combine(baseDirectory, "update.sh");
        string version = typeof(InitEnvironment).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            is [System.Reflection.AssemblyInformationalVersionAttribute { InformationalVersion: { } informational }, ..]
            ? informational
            : "0.0.0-dev";
        return new InitEnvironment(
            Path.Combine(baseDirectory, "config.example"),
            File.Exists(script) ? script : null,
            version,
            SystemOwnership.TryChown,
            ImageUser.Read("/etc/passwd", ImageUser.Name) ?? ImageUser.Fallback,
            Path.Combine(baseDirectory, "templates", "plugins"));
    }
}
