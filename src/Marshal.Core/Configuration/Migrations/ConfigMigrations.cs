namespace Marshal.Core.Configuration.Migrations;

/// <summary>The migrations of this release, one class per breaking config change. None are needed yet.</summary>
public static class ConfigMigrations
{
    /// <summary>All migrations; add a class and list it here when a release changes the config format.</summary>
    public static IReadOnlyList<IConfigMigration> All { get; } = [new ExposedOnlyHomeAssistantMcpMigration()];
}
