using Marshal.Abstractions;

namespace Marshal.Plugins.Scripting;

/// <summary>
/// Ends a running script. It is no JavaScript error, so <c>try</c>, <c>catch</c> and <c>finally</c> of the script never
/// see it.
/// </summary>
#pragma warning disable CA1032 // Always carries the error that ends the call.
internal sealed class PluginAbortException(Error error) : Exception(error.Message)
#pragma warning restore CA1032
{
    public Error Error { get; } = error;
}
