using Marshal.Abstractions;
using Marshal.Abstractions.Identity;
using Marshal.Abstractions.Notifications;
using Microsoft.Extensions.Logging;

namespace Marshal.Plugins.Catalog;

/// <summary>
/// Tells the instance owner that a plugin waits for approval. Names only the folder: every other text comes from the
/// plugin, which nobody has reviewed yet.
/// </summary>
public sealed partial class PluginAnnouncer(IInstanceOwner owner, INotificationSender notifications, IUserProfileProvider profiles, ILogger<PluginAnnouncer> logger)
{
    /// <summary>Sends the message for <paramref name="pluginId"/>; a failure is only logged.</summary>
    public async Task AnnounceAsync(string pluginId, CancellationToken cancellationToken)
    {
        try
        {
            OwnerId instanceOwner = await owner.GetAsync(cancellationToken);
            Result<UserProfile> profile = await profiles.GetAsync(instanceOwner, cancellationToken);
            Result<Guid> sent = await notifications.SendAsync(new NotificationRequest
            {
                Owner = instanceOwner,
                Source = $"{NotificationRequest.SystemPrefix}plugins",
                Priority = NotificationPriority.Normal,
                Text = profile is { IsSuccess: true, Value.Language: "de" } ? $"Das Plugin {pluginId} wartet auf Freigabe." : $"The plugin {pluginId} waits for approval.",
                Link = "system/config",
                Tag = $"plugin-{pluginId}",
            }, cancellationToken);
            if (sent.IsFailure)
                LogFailed(logger, pluginId, sent.Error.Message);
        }
#pragma warning disable CA1031 // The health warning shows the waiting plugin as well.
        catch (Exception exception) when (exception is not OperationCanceledException)
#pragma warning restore CA1031
        {
            LogFailed(logger, pluginId, exception.Message);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Notifying about the waiting plugin {Plugin} failed: {Reason}")]
    private static partial void LogFailed(ILogger logger, string plugin, string reason);
}
