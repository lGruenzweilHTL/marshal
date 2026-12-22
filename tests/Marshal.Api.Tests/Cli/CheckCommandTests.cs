using Marshal.Abstractions;
using Marshal.Api.Cli;
using Marshal.Api.Cli.Checks;
using Microsoft.Extensions.Options;

namespace Marshal.Api.Tests.Cli;

public sealed class CheckCommandTests
{
    private readonly StringWriter _output = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Run_EveryCheckPasses_PrintsOneLineEachAndExitsZero()
    {
        int exit = await Command(Source(new Check("a", InstanceCheckResult.Ok("fine")), new Check("b", InstanceCheckResult.Skipped("not started")))).RunAsync(Ct);

        Assert.Equal(0, exit);
        Assert.Equal(["[ok]   a: fine", "[skip] b: not started"], Lines());
    }

    [Fact]
    public async Task Run_OneFails_PrintsTheFixOnTheSameLineRunsTheRestAndExitsTwo()
    {
        var after = new Check("after", InstanceCheckResult.Ok("fine"));

        int exit = await Command(Source(new Check("ha", InstanceCheckResult.Failed("refused", "Create a new token.")), after)).RunAsync(Ct);

        Assert.Equal(2, exit);
        Assert.Equal(["[FAIL] ha: refused Fix: Create a new token.", "[ok]   after: fine"], Lines());
    }

    [Fact]
    public async Task Run_CheckThrows_PrintsOnlyTheExceptionTypeNotItsMessage()
    {
        int exit = await Command(Source(new Check("model:fast", exception: new HttpRequestException("secret-key-123 rejected by https://internal.example")))).RunAsync(Ct);

        Assert.Equal(2, exit);
        string text = _output.ToString();
        Assert.Contains("HttpRequestException", text, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-key-123", text, StringComparison.Ordinal);
        Assert.DoesNotContain("internal.example", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Run_CheckHangs_FailsAfterTheTimeoutAndContinues()
    {
        var hanging = new Check("slow", hang: true);
        var next = new Check("next", InstanceCheckResult.Ok("fine"));

        int exit = await Command(Source(hanging, next), TimeSpan.FromMilliseconds(50)).RunAsync(Ct);

        Assert.Equal(2, exit);
        Assert.StartsWith("[FAIL] slow: No answer within", Lines()[0], StringComparison.Ordinal);
        Assert.Equal("[ok]   next: fine", Lines()[1]);
    }

    [Fact]
    public async Task Run_InvalidOptions_ReportsTheirFailuresAsOneConfigLine()
    {
        int exit = await Command(new ThrowingSource(new OptionsValidationException("ha", typeof(object), ["ha.tokenSecret is required when ha.url is set."]))).RunAsync(Ct);

        Assert.Equal(2, exit);
        string line = Assert.Single(Lines());
        Assert.Contains("config:", line, StringComparison.Ordinal);
        Assert.Contains("ha.tokenSecret is required", line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Run_NoChecks_ExitsZeroWithoutOutput()
    {
        int exit = await Command(Source()).RunAsync(Ct);

        Assert.Equal(0, exit);
        Assert.Empty(Lines());
    }

    [Theory]
    [InlineData(ErrorType.Forbidden, "refused the credentials")]
    [InlineData(ErrorType.Unavailable, "could not be reached")]
    [InlineData(ErrorType.NotFound, "not at the configured address")]
    [InlineData(ErrorType.Failure, "did not answer as expected")]
    public void FromError_UsesTheTypeAndCodeNeverTheMessage(ErrorType type, string expected)
    {
        var result = InstanceCheckResult.FromError(new Error("x.code", "token abc leaked", type), "Service");

        Assert.Equal(InstanceCheckStatus.Failed, result.Status);
        Assert.Contains(expected, result.Message, StringComparison.Ordinal);
        Assert.Contains("x.code", result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("abc", result.Message + result.Fix, StringComparison.Ordinal);
        Assert.NotNull(result.Fix);
    }

    private CheckCommand Command(IInstanceCheckSource source, TimeSpan? timeout = null) => new([source], _output, timeout ?? TimeSpan.FromSeconds(30));

    private static FixedSource Source(params Check[] checks) => new(checks);

    private string[] Lines() => _output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private sealed class FixedSource(Check[] checks) : IInstanceCheckSource
    {
        public IEnumerable<IInstanceCheck> GetChecks() => checks;
    }

    private sealed class ThrowingSource(Exception exception) : IInstanceCheckSource
    {
        public IEnumerable<IInstanceCheck> GetChecks() => throw exception;
    }

    private sealed class Check(string id, InstanceCheckResult? result = null, Exception? exception = null, bool hang = false) : IInstanceCheck
    {
        public string Id => id;

        public async Task<InstanceCheckResult> RunAsync(CancellationToken cancellationToken)
        {
            if (hang)
                await Task.Delay(Timeout.Infinite, cancellationToken);
            return exception is null ? result! : throw exception;
        }
    }
}
