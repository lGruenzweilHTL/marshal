using Marshal.Abstractions;
using Marshal.Abstractions.Mail;
using Marshal.Integrations.Mail.Imap;
using MailFolder = Marshal.Abstractions.Mail.MailFolder;

namespace Marshal.Integrations.Mail.Tests.Imap;

/// <summary>Failure mapping of the IMAP provider against a scripted server (no container needed).</summary>
public sealed class ImapMailProviderFailureTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ListFolders_DisconnectThrowsAfterSuccess_ReturnsSuccess()
    {
        // LOGOUT is never answered: the server drops the connection, so MailKit's disconnect throws.
        await using var server = ScriptedImapServer.Start(command => command.StartsWith("LOGOUT", StringComparison.Ordinal) ? null : ["{tag} OK done"]);

        Result<IReadOnlyList<MailFolder>> result = await Provider().ListFoldersAsync(Account(server.Port), Ct);

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Message : "");
        Assert.Equal("INBOX", Assert.Single(result.Value).Name);
    }

    [Fact]
    public async Task Search_TokenExpiresMidSession_ReturnsAuthFailed()
    {
        await using var server = ScriptedImapServer.Start(command => command.StartsWith("EXAMINE", StringComparison.Ordinal) || command.StartsWith("SELECT", StringComparison.Ordinal)
            ? ["{tag} NO [AUTHENTICATIONFAILED] Access token expired"]
            : ["{tag} OK done"]);

        Result<IReadOnlyList<MailSummary>> result = await Provider().SearchAsync(Account(server.Port), new MailQuery(), Ct);

        Assert.Equal("mail.auth_failed", result.Error.Code);
    }

    [Fact]
    public async Task Search_ServerRefusesTheCommand_IsNotUnreachable()
    {
        await using var server = ScriptedImapServer.Start(command => command.StartsWith("EXAMINE", StringComparison.Ordinal) || command.StartsWith("SELECT", StringComparison.Ordinal)
            ? ["{tag} NO [SERVERBUG] Mailbox is busy"]
            : ["{tag} OK done"]);

        Result<IReadOnlyList<MailSummary>> result = await Provider().SearchAsync(Account(server.Port), new MailQuery(), Ct);

        Assert.True(result.IsFailure);
        Assert.NotEqual("mail.unreachable", result.Error.Code);
        Assert.Contains("Mailbox is busy", result.Error.Message, StringComparison.Ordinal);
    }

    private static ImapMailProvider Provider() =>
        new([new FixedCredentials()]);

    private static MailAccount Account(int port) => new(
        MailAccountId.New(), Marshal.Testing.TestExecutionContext.OwnerA, "gmail", MailProviderKind.Imap, MailCredentialStrategy.OAuthGoogle, "mail_gmail_refresh",
        new MailAccountSettings("127.0.0.1", port, MailSecurity.None, "lukas@gmail.com"), DateTimeOffset.UnixEpoch);

    private sealed class FixedCredentials : ICredentialSource
    {
        public MailCredentialStrategy Strategy => MailCredentialStrategy.OAuthGoogle;

        public Task<Result<MailCredential>> GetAsync(MailAccount account, CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success(new MailCredential("lukas@gmail.com", "ya29.token", IsAccessToken: true)));
    }
}
