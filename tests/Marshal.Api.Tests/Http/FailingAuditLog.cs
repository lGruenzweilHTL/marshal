using Marshal.Abstractions.Audit;
using Microsoft.Extensions.DependencyInjection;

namespace Marshal.Api.Tests.Http;

/// <summary>Wraps the registered audit log and fails every write while its switch is on.</summary>
internal sealed class FailingAuditLog(IAuditLog inner, FailingAuditLog.Switch gate) : IAuditLog
{
    public Task RecordAsync(AuditEntry entry, CancellationToken cancellationToken) =>
        gate.Fail ? throw new IOException("The audit store is not writable.") : inner.RecordAsync(entry, cancellationToken);

    /// <summary>Replaces the registered <see cref="IAuditLog"/> with one that fails while the switch is on.</summary>
    public static void Decorate(IServiceCollection services, Switch gate)
    {
        ServiceDescriptor original = services.Last(descriptor => descriptor.ServiceType == typeof(IAuditLog));
        services.Remove(original);
        services.Add(new ServiceDescriptor(typeof(IAuditLog), provider => new FailingAuditLog(Create(provider, original), gate), original.Lifetime));
    }

    private static IAuditLog Create(IServiceProvider provider, ServiceDescriptor original) =>
        original.ImplementationInstance as IAuditLog
        ?? original.ImplementationFactory?.Invoke(provider) as IAuditLog
        ?? (IAuditLog)ActivatorUtilities.CreateInstance(provider, original.ImplementationType!);

    internal sealed class Switch
    {
        public bool Fail { get; set; }
    }
}
