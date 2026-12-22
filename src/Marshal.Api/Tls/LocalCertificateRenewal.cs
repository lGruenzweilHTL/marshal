using Marshal.Api.Hosting;
using Marshal.Abstractions.Configuration;

namespace Marshal.Api.Tls;

/// <summary>
/// Creates the certificate when the host starts (a folder Marshal cannot write stops the start with a clear message) and checks
/// once a day whether it is due for renewal; the new certificate is served to new connections without a restart.
/// </summary>
internal sealed partial class LocalCertificateRenewal(LocalCertificateStore store, TimeProvider time, ILogger<LocalCertificateRenewal> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromDays(1);

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            store.Ensure();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new StartupFailedException(
                [new StartupError("marshal.yaml", "http.localCertificate", $"The certificate folder under /data/tls cannot be written: {exception.Message}")],
                includeStackTrace: false,
                exception);
        }

        return base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval, time);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    store.Ensure();
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
                {
                    LogRenewalFailed(exception);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Stopping.
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Renewing the local HTTPS certificate failed; the current one stays in use and the next try is in a day")]
    private partial void LogRenewalFailed(Exception exception);
}
