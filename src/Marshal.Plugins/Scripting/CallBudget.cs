using System.Runtime.CompilerServices;
using Jint;
using Marshal.Abstractions;

namespace Marshal.Plugins.Scripting;

/// <summary>
/// Time, memory and statements of one call, checked before every statement. Jint resets its own limits each time the host
/// enters the engine; this budget never starts again, and once a call was ended it stays ended.
/// </summary>
internal sealed class CallBudget(PluginLimits limits, CancellationToken cancellationToken) : Constraint
{
    private readonly long _allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
    private readonly nuint _stackBefore = StackPointer();
    private int _statements;
    private Error? _ended;

    public Error? Ended => _ended;

    /// <summary>What running out of memory means from now on; null for the limit itself.</summary>
    public Error? OutOfMemory { get; set; }

    public override void Check()
    {
        if (_ended is not null)
        {
            throw new PluginAbortException(_ended);
        }

        if (++_statements > limits.Statements)
        {
            End(PluginErrors.Limit("ran too many steps"));
        }

        if (cancellationToken.IsCancellationRequested)
        {
            End(PluginErrors.Time);
        }

        if (GC.GetAllocatedBytesForCurrentThread() - _allocatedBefore > limits.Memory)
        {
            End(OutOfMemory ?? PluginErrors.Limit("used too much memory"));
        }

        // Jint's call depth misses functions called by built-ins such as iterators, and a stack overflow would end Marshal.
        // Far below the size of the stack, because ending a deeply nested script needs stack as well.
        if (_stackBefore - StackPointer() > (nuint)limits.StackBytes)
        {
            End(PluginErrors.Limit("nested too many calls"));
        }
    }

    /// <summary>Ends the call with <paramref name="error"/>; the first error wins.</summary>
    [System.Diagnostics.CodeAnalysis.DoesNotReturn]
    public void End(Error error)
    {
        _ended ??= error;
        throw new PluginAbortException(_ended);
    }

    public override void Reset()
    {
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static unsafe nuint StackPointer()
    {
        byte local;
        return (nuint)(&local);
    }
}
