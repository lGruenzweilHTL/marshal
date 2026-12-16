namespace Marshal.Abstractions.Tokens;

/// <summary>A named set of scopes.</summary>
/// <param name="Name">Name accepted wherever a scope is chosen (token form, <c>marshal tokens create --scope</c>).</param>
/// <param name="Scopes">The individual scopes the name stands for.</param>
public sealed record ScopeSet(string Name, IReadOnlyList<string> Scopes);

/// <summary>
/// The scopes a token can be created with: standalone scopes, groups (a partition of the rest) and presets
/// (a selection across groups). Names expand to individual scopes when a token is created; a token stores only
/// the individual scopes, so a group that grows later never widens an existing token.
/// </summary>
public static class ScopeCatalog
{
    /// <summary>Name of the preset with everything the Home Assistant integration uses.</summary>
    public const string HomeAssistantPreset = "home-assistant";

    /// <summary>Scopes that belong to no group.</summary>
    public static IReadOnlyList<string> Standalone { get; } = [ApiScopes.ConversationWrite, ApiScopes.AiTasksWrite, ApiScopes.Admin];

    /// <summary>Groups; each scope is in at most one, and none contains <c>admin</c>.</summary>
    public static IReadOnlyList<ScopeSet> Groups { get; } =
    [
        new("stats", [ApiScopes.StatsCost, ApiScopes.StatsAttention, ApiScopes.StatsTasks, ApiScopes.StatsSchedule]),
        new("tasks", [ApiScopes.TasksRead, ApiScopes.TasksWrite]),
        new("mcp", [ApiScopes.McpRead, ApiScopes.McpWrite]),
        new("hooks", [ApiScopes.HooksUptimeKuma, ApiScopes.HooksProxmox, ApiScopes.HooksSeerr]),
    ];

    /// <summary>Presets; none contains <c>admin</c>.</summary>
    public static IReadOnlyList<ScopeSet> Presets { get; } =
    [
        new(HomeAssistantPreset, [ApiScopes.ConversationWrite, ApiScopes.AiTasksWrite, ApiScopes.StatsCost, ApiScopes.StatsAttention, ApiScopes.StatsTasks, ApiScopes.StatsSchedule]),
    ];

    /// <summary>
    /// Replaces group and preset names with their scopes, keeping the order and dropping duplicates. Other names
    /// (scopes, and unknown names) stay as they are; the token service rejects unknown ones.
    /// </summary>
    public static IReadOnlyList<string> Expand(IEnumerable<string> names)
    {
        var expanded = new List<string>();
        foreach (string name in names)
        {
            ScopeSet? set = Groups.Concat(Presets).FirstOrDefault(candidate => candidate.Name == name);
            foreach (string scope in set?.Scopes ?? [name])
            {
                if (!expanded.Contains(scope, StringComparer.Ordinal))
                    expanded.Add(scope);
            }
        }

        return expanded;
    }
}
