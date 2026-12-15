using Marshal.Abstractions;
using Marshal.Abstractions.Configuration;

namespace Marshal.Core.Configuration.Editing;

internal static class ConfigReload
{
    public static Result Of(IEnumerable<ConfigFileError> errors)
    {
        string[] messages = [.. errors.Select(error => error.Message)];
        return messages.Length == 0 ? Result.Success() : new Error("config.invalid", string.Join(" ", messages), ErrorType.Validation);
    }
}
