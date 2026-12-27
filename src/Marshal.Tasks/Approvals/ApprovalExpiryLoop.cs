using Marshal.Tasks.InputRequests;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Marshal.Tasks.Approvals;

/// <summary>
/// Expires overdue background approvals and input requests and resumes their tasks with a rejection. At the start it
/// resumes the tasks whose decided approval or input request never did.
/// </summary>
public sealed partial class ApprovalExpiryLoop(ApprovalQueue approvals, InputRequestQueue inputs, TimeProvider time, ILogger<ApprovalExpiryLoop> logger) : BackgroundService
{
    /// <summary>How often overdue approvals are looked for.</summary>
    public static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            try
            {
                await approvals.ResumeInterruptedAsync(stoppingToken);
                await inputs.ResumeInterruptedAsync(stoppingToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogResumeInterruptedFailed(exception);
            }

            while (!stoppingToken.IsCancellationRequested)
            {
                await Task.Delay(CheckInterval, time, stoppingToken);
                try
                {
                    await approvals.ExpireDueAsync(stoppingToken);
                    await inputs.ExpireDueAsync(stoppingToken);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    LogExpiryFailed(exception);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down.
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Resuming the tasks of interrupted decisions failed")]
    private partial void LogResumeInterruptedFailed(Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Expiring overdue approvals failed")]
    private partial void LogExpiryFailed(Exception exception);
}
