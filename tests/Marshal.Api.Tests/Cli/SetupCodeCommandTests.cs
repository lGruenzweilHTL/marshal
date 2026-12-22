using Marshal.Abstractions.Identity;
using Marshal.Api.Cli;

namespace Marshal.Api.Tests.Cli;

public sealed class SetupCodeCommandTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly StringWriter _output = new();
    private readonly StringWriter _error = new();

    [Fact]
    public async Task Unclaimed_PrintsTheCodeOnItsOwnLineAndHowToUseIt()
    {
        int exit = await Command(new FakeSetupCodes("K7M2P9XQ4T")).RunAsync([], Ct);

        Assert.Equal(0, exit);
        Assert.Contains("K7M2P9XQ4T", _output.ToString().Split('\n').Select(line => line.Trim()));
        Assert.Contains("/setup", _output.ToString(), StringComparison.Ordinal);
        Assert.Equal("", _error.ToString());
    }

    [Fact]
    public async Task Claimed_PrintsNoCodeAndSaysTheAdminExists()
    {
        int exit = await Command(new FakeSetupCodes(null)).RunAsync([], Ct);

        Assert.Equal(0, exit);
        Assert.Contains("admin account already exists", _output.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("Setup code", _output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Arguments_PrintUsageAndIssueNothing()
    {
        var codes = new FakeSetupCodes("K7M2P9XQ4T");

        int exit = await Command(codes).RunAsync(["extra"], Ct);

        Assert.Equal(1, exit);
        Assert.Contains("Usage: marshal setup-code", _error.ToString(), StringComparison.Ordinal);
        Assert.Equal(0, codes.Issued);
    }

    [Fact]
    public void IsACommand()
    {
        Assert.True(MarshalCli.IsCommand(["setup-code"]));
    }

    private SetupCodeCommand Command(ISetupCodes codes) => new(codes, _output, _error);

    private sealed class FakeSetupCodes(string? code) : ISetupCodes
    {
        public int Issued { get; private set; }

        public Task<string?> IssueAsync(CancellationToken cancellationToken)
        {
            Issued++;
            return Task.FromResult(code);
        }

        public Task<bool> IsPendingAsync(CancellationToken cancellationToken) => Task.FromResult(code is not null);
    }
}
