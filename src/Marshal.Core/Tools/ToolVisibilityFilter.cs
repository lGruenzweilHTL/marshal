using Marshal.Abstractions.Execution;
using Marshal.Abstractions.Guard;
using Marshal.Abstractions.Satellites;
using Marshal.Abstractions.Templates;
using Marshal.Abstractions.Tools;
using Marshal.Core.Guard;

namespace Marshal.Core.Tools;

/// <summary>
/// The model can't use it → the model can't see it. Hides tools outside the run template's allowlist and the task's
/// tool policy, MCP tools waiting for pin approval (or
/// rejected), forbidden tools, tools denied for the satellite,
/// confirm-only tools inside subagents and on satellites that deny confirmation (taint escalation included), and tools whose own
/// visibility condition fails. Tools whose tier depends on arguments stay visible; the guard decides per call.
/// </summary>
public sealed class ToolVisibilityFilter(IToolRegistry registry, IRiskEngine riskEngine, ISatelliteContextProvider satellites, ITemplateCatalog templates) : IToolVisibilityFilter
{
    internal IToolRegistry Registry => registry;

    public async Task<IReadOnlyList<RegisteredTool>> GetVisibleToolsAsync(MarshalExecutionContext context, CancellationToken cancellationToken)
    {
        var visible = new List<RegisteredTool>();
        foreach (RegisteredTool tool in (context.Tools ?? registry.Current).Tools)
        {
            if ((await CheckAsync(tool, context, cancellationToken)).IsVisible)
                visible.Add(tool);
        }

        return visible;
    }

    public async Task<VisibilityVerdict> CheckAsync(RegisteredTool tool, MarshalExecutionContext context, CancellationToken cancellationToken)
    {
        if (!templates.For(context).Allows(tool.Id))
            return VisibilityVerdict.Hidden("template_denied");

        if (!TaskToolPolicies.Allows(context.ToolPolicy, tool.Id))
            return VisibilityVerdict.Hidden("outside_policy");

        if (tool.Tool.PinState != ToolPinState.Approved)
            return VisibilityVerdict.Hidden("pin_pending");

        HashSet<RiskTier> tiers = [.. riskEngine.GetProfile(tool).PossibleTiers];
        if (TaintEscalation.Applies(tool.Descriptor, context.Taint) && tiers.Remove(RiskTier.Safe))
            tiers.Add(RiskTier.Confirm);

        if (tiers.All(tier => tier == RiskTier.Forbidden))
            return VisibilityVerdict.Hidden("forbidden");

        SatelliteProfile profile = satellites.GetProfile(context.SatelliteId);
        if (profile.DenyTools.Any(pattern => ToolGlob.Matches(pattern, tool.Id)))
            return VisibilityVerdict.Hidden("satellite_denied");

        // A subagent has no user to ask, so tools that always need confirmation are useless to it.
        if (!tiers.Contains(RiskTier.Safe) && context.IsSubagent)
            return VisibilityVerdict.Hidden("subagent_confirm");

        if (!tiers.Contains(RiskTier.Safe) && profile.DenyConfirm.Any(pattern => ToolGlob.Matches(pattern, tool.Id)))
            return VisibilityVerdict.Hidden("satellite_denies_confirm");

        if (!await tool.Tool.IsAvailableAsync(context, cancellationToken))
            return VisibilityVerdict.Hidden("unavailable");

        return VisibilityVerdict.Visible;
    }
}
