using Marshal.Core.Guard;

namespace Marshal.Core.Configuration.Editing;

/// <summary><c>risk.yaml</c>: checked and reloaded through its <see cref="YamlConfigFile{T}"/>.</summary>
public sealed class RiskFileKind(YamlConfigFile<RiskRulesFile> file) : YamlConfigFileKind<RiskRulesFile>("risk", "risk.yaml", file);
