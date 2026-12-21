using Marshal.Abstractions;
using Marshal.Abstractions.Tasks;
using Marshal.Api.Cli;

namespace Marshal.Api.Tests.Cli;

public sealed class BackupCommandTests
{
    private readonly StringWriter _output = new();
    private readonly StringWriter _error = new();
    private readonly FakeBackup _backup = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Run_NoArguments_BacksUpAsManualAndPrintsTheFolder()
    {
        int exit = await Command().RunAsync([], Ct);

        Assert.Equal(0, exit);
        Assert.Null(_backup.Label);
        Assert.Equal("/data/backups/20260930-030000-manual\n", _output.ToString().Replace("\r\n", "\n", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Run_Label_PassesItOn()
    {
        int exit = await Command().RunAsync(["--label", "pre-0.2.1"], Ct);

        Assert.Equal(0, exit);
        Assert.Equal("pre-0.2.1", _backup.Label);
    }

    [Theory]
    [InlineData("--label")]
    [InlineData("--bogus")]
    public async Task Run_BadArguments_PrintsUsage(string argument)
    {
        int exit = await Command().RunAsync([argument], Ct);

        Assert.Equal(2, exit);
        Assert.Contains("Usage:", _error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Run_FailedResult_PrintsTheErrorAndFails()
    {
        _backup.Outcome = Result.Failure<BackupOutcome>(new Error("backup.label_invalid", "bad label"));

        int exit = await Command().RunAsync(["--label", "x"], Ct);

        Assert.Equal(1, exit);
        Assert.Contains("bad label", _error.ToString(), StringComparison.Ordinal);
        Assert.Equal("", _output.ToString());
    }

    [Fact]
    public async Task Run_BackupThrows_PrintsTheMessageAndFails()
    {
        _backup.Throw = new IOException("disk full");

        int exit = await Command().RunAsync([], Ct);

        Assert.Equal(1, exit);
        Assert.Contains("disk full", _error.ToString(), StringComparison.Ordinal);
        Assert.Equal("", _output.ToString());
    }

    private BackupCommand Command() => new(_backup, _output, _error);

    private sealed class FakeBackup : IManualBackup
    {
        public string? Label { get; private set; }

        public Result<BackupOutcome> Outcome { get; set; } = Result.Success(new BackupOutcome("/data/backups/20260930-030000-manual", "ok"));

        public Exception? Throw { get; set; }

        public Task<Result<BackupOutcome>> BackupAsync(string? label, CancellationToken cancellationToken)
        {
            Label = label;
            return Throw is null ? Task.FromResult(Outcome) : throw Throw;
        }
    }
}
