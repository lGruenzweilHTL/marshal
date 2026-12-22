using Marshal.Abstractions.Runs;
using Marshal.Core.Agent;
using Marshal.Testing;
using Microsoft.Extensions.AI;

namespace Marshal.Core.Tests.Agent;

public sealed class OutputLimitTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ReplyEndedAtTheLimit_RunIsMarkedCutOff()
    {
        LoopHarness harness = await LoopHarness.CreateAsync();
        harness.Model.Then(new ChatResponse(new ChatMessage(ChatRole.Assistant, "A long reply that stops mid-")) { FinishReason = ChatFinishReason.Length });

        AgentRunResult result = await harness.Runner.RunAsync(new AgentRunRequest { Context = TestExecutionContext.Text(), UserText = "write" }, Ct);

        Assert.Equal((RunOutcome.Ok, RunCompletion.OutputLimitReason, "A long reply that stops mid-"), (result.Outcome, result.OutcomeReason, result.Reply));
        Assert.Equal(RunCompletion.OutputLimitReason, harness.Recorder.OnlyRun.Completion?.Reason);
    }

    [Fact]
    public async Task ReplyEndedNormally_NoMark()
    {
        LoopHarness harness = await LoopHarness.CreateAsync();
        harness.Model.Then(new ChatResponse(new ChatMessage(ChatRole.Assistant, "Done.")) { FinishReason = ChatFinishReason.Stop });

        AgentRunResult result = await harness.Runner.RunAsync(new AgentRunRequest { Context = TestExecutionContext.Text(), UserText = "write" }, Ct);

        Assert.Null(result.OutcomeReason);
    }

    [Fact]
    public async Task EarlierRoundCutOff_FinalReplyComplete_NoMark()
    {
        var tool = FakeTool.Safe();
        LoopHarness harness = await LoopHarness.CreateAsync(tools: [tool]);
        harness.Model.ThenToolCall("test_safe").ThenText("Done.");

        AgentRunResult result = await harness.Runner.RunAsync(new AgentRunRequest { Context = TestExecutionContext.Text(), UserText = "go" }, Ct);

        Assert.Null(result.OutcomeReason);
    }
}
