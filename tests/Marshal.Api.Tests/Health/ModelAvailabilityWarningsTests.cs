using Marshal.Abstractions.Health;
using Marshal.Api.Health;
using Marshal.Core.Models;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Marshal.Api.Tests.Health;

public sealed class ModelAvailabilityWarningsTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 10, 16, 8, 0, 0, TimeSpan.Zero));
    private readonly ScriptedProbe _probe = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(ModelAvailability.Missing, "model.missing")]
    [InlineData(ModelAvailability.Unreachable, "model.unreachable")]
    [InlineData(ModelAvailability.Unauthorized, "model.unauthorized")]
    public async Task ModelProblem_BecomesACodedWarningNamingTheModel(ModelAvailability problem, string code)
    {
        _probe.Results["qwen3:30b"] = problem;

        HealthCondition condition = Assert.Single(await Warnings().GetConditionsAsync(Ct));

        Assert.Equal(("model:standard", code, HealthSeverity.Warning), (condition.Component, condition.Code, condition.Severity));
        Assert.Contains("qwen3:30b", condition.Message.En, StringComparison.Ordinal);
        Assert.Contains("qwen3:30b", condition.Message.De, StringComparison.Ordinal);
        Assert.NotEqual(condition.Message.De, condition.Message.En);
    }

    [Fact]
    public async Task MissingOllamaModel_MessageNamesTheDownloadCommand()
    {
        _probe.Results["qwen3:30b"] = ModelAvailability.Missing;

        HealthCondition condition = Assert.Single(await Warnings().GetConditionsAsync(Ct));

        Assert.Contains("ollama pull qwen3:30b", condition.Message.En, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EmbeddingModel_IsCheckedToo()
    {
        _probe.Results["bge-m3"] = ModelAvailability.Missing;

        HealthCondition condition = Assert.Single(await Warnings().GetConditionsAsync(Ct));

        Assert.Equal(("model:embedding", "model.missing"), (condition.Component, condition.Code));
    }

    [Fact]
    public async Task EverythingAvailable_NoWarnings()
    {
        Assert.Empty(await Warnings().GetConditionsAsync(Ct));
    }

    [Fact]
    public async Task Probes_RunAboutEveryFiveMinutes_AndTheWarningGoesWhenTheProviderIsBack()
    {
        ModelAvailabilityWarnings warnings = Warnings();
        _probe.Results["qwen3:30b"] = ModelAvailability.Unreachable;
        Assert.Single(await warnings.GetConditionsAsync(Ct));
        int first = _probe.Calls;

        _time.Advance(TimeSpan.FromMinutes(4));
        _probe.Results.Remove("qwen3:30b");
        Assert.Single(await warnings.GetConditionsAsync(Ct));
        Assert.Equal(first, _probe.Calls);

        _time.Advance(TimeSpan.FromMinutes(2));
        Assert.Empty(await warnings.GetConditionsAsync(Ct));
        Assert.Equal(first * 2, _probe.Calls);
    }

    [Fact]
    public async Task ProbeFailsUnexpectedly_IsTreatedAsUnreachable()
    {
        _probe.Throw = new InvalidOperationException("boom with secret-detail");

        List<HealthCondition> conditions = [.. await Warnings().GetConditionsAsync(Ct)];

        Assert.All(conditions, condition => Assert.Equal("model.unreachable", condition.Code));
        Assert.DoesNotContain(conditions, condition => condition.Message.En.Contains("secret-detail", StringComparison.Ordinal));
    }

    private ModelAvailabilityWarnings Warnings()
    {
        var options = new ModelRoutingOptions
        {
            Models =
            {
                ["fast"] = new ModelOptions { Tier = Marshal.Abstractions.Models.ModelTier.Fast, Provider = ModelProviders.Ollama, Model = "qwen3:8b" },
                ["standard"] = new ModelOptions { Tier = Marshal.Abstractions.Models.ModelTier.Standard, Provider = ModelProviders.Ollama, Model = "qwen3:30b" },
            },
            Embedding = new EmbeddingModelOptions { Provider = ModelProviders.Ollama, Model = "bge-m3" },
        };
        return new ModelAvailabilityWarnings(Options.Create(options), _probe, _time);
    }

    private sealed class ScriptedProbe : IModelCatalogProbe
    {
        public Dictionary<string, ModelAvailability> Results { get; } = [];

        public Exception? Throw { get; set; }

        public int Calls { get; private set; }

        public Task<ModelAvailability> ProbeAsync(ModelEndpoint target, CancellationToken cancellationToken)
        {
            Calls++;
            return Throw is not null ? Task.FromException<ModelAvailability>(Throw) : Task.FromResult(Results.GetValueOrDefault(target.Model, ModelAvailability.Available));
        }
    }
}
