namespace Marshal.Integrations.Notes.Tests.Source;

public sealed class GitCliTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Run_GitMissing_SaysNotInstalled()
    {
        var cli = new GitCli(null, TimeSpan.FromSeconds(5), "marshal-no-such-git-binary");

        (bool success, _, string error) = await cli.RunAsync(null, ["status"], Ct);

        Assert.False(success);
        Assert.Contains("git is not installed", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Run_StderrWithCredentialUrl_IsRedacted()
    {
        var cli = new GitCli(null, TimeSpan.FromSeconds(5), "sh");

        (bool success, _, string error) = await cli.RunAsync(null, ["-c", "echo \"fatal: unable to access 'https://user:s3cret@git.example.org/n.git/': 403\" >&2; exit 1"], Ct);

        Assert.False(success);
        Assert.DoesNotContain("s3cret", error, StringComparison.Ordinal);
        Assert.DoesNotContain("user:", error, StringComparison.Ordinal);
        Assert.Contains("https://git.example.org/n.git/", error, StringComparison.Ordinal);
    }
}
