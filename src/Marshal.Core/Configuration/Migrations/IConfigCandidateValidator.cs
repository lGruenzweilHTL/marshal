using Marshal.Core.Configuration.Editing;

namespace Marshal.Core.Configuration.Migrations;

/// <summary>Checks a complete config directory (given as files) with the rules Marshal applies at startup.</summary>
public interface IConfigCandidateValidator
{
    /// <summary>Every problem of the directory made of <paramref name="files"/>; empty when it is valid. Never carries a secret value.</summary>
    IReadOnlyList<ConfigValidationError> Validate(IReadOnlyDictionary<string, string> files);
}
