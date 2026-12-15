using Marshal.Abstractions;

namespace Marshal.Core.Configuration.Editing;

/// <summary>
/// Outcome of checking the text of one config file: the parsed value when the text is valid, otherwise every error.
/// </summary>
/// <typeparam name="T">What the text parses to.</typeparam>
/// <param name="Value">The parsed value; <c>null</c> when the text is invalid.</param>
/// <param name="Errors">Every problem found; empty when the text is valid.</param>
/// <param name="Failure">The error a reload of this text reports (code and message, with the file name); <c>null</c> when valid.</param>
public sealed record ConfigTextValidation<T>(T? Value, IReadOnlyList<ConfigValidationError> Errors, Error? Failure)
    where T : class
{
    /// <summary>True when the text has no errors.</summary>
    public bool IsValid => Errors.Count == 0;
}

/// <summary>Creates <see cref="ConfigTextValidation{T}"/> results.</summary>
public static class ConfigTextValidation
{
    /// <summary>A valid text.</summary>
    public static ConfigTextValidation<T> Valid<T>(T value)
        where T : class => new(value, [], null);

    /// <summary>An invalid text; <paramref name="failure"/> is what a reload reports.</summary>
    public static ConfigTextValidation<T> Invalid<T>(Error failure, IReadOnlyList<ConfigValidationError> errors)
        where T : class => new(null, errors, failure);

    /// <summary>An invalid text with a single error; the reload message is <c>"{file}: {message}"</c>.</summary>
    public static ConfigTextValidation<T> Invalid<T>(string code, string file, ConfigValidationError error)
        where T : class => Invalid<T>(new Error(code, $"{file}: {error.Message}", ErrorType.Validation), [error]);
}
