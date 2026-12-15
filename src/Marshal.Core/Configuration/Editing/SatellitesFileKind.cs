using Marshal.Core.Satellites;

namespace Marshal.Core.Configuration.Editing;

/// <summary><c>satellites.yaml</c>: checked and reloaded through its <see cref="YamlConfigFile{T}"/>.</summary>
public sealed class SatellitesFileKind(YamlConfigFile<SatellitesFile> file) : YamlConfigFileKind<SatellitesFile>("satellites", "satellites.yaml", file);
