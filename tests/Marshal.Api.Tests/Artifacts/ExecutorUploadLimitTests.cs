using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Marshal.Abstractions;
using Marshal.Abstractions.Artifacts;
using Marshal.Abstractions.Execution;
using Marshal.Abstractions.Executors;
using Marshal.Abstractions.Identity;
using Marshal.Abstractions.Tasks;
using Marshal.Api.Tests.Http;
using Marshal.Tasks.Executors;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Marshal.Api.Tests.Artifacts;

/// <summary>Kestrel cuts a streamed body over the limit by throwing while the store reads it; the executor upload must answer 413.</summary>
public sealed class ExecutorUploadLimitTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ExecutorUpload_Oversized_Returns413()
    {
        var executor = new StubExecutor();
        using var factory = new MarshalApiFactory(new Dictionary<string, string?> { ["executors:callbackBaseUrl"] = "http://marshal.test/" })
        {
            TestServices = services =>
            {
                services.AddSingleton<IExecutor>(executor);
                services.RemoveAll<IArtifactStore>();
                services.AddSingleton<IArtifactStore, CutOffStore>();
            },
        };
        _ = factory.Server;
        Guid session;
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            OwnerId owner = await scope.ServiceProvider.GetRequiredService<IInstanceOwner>().GetAsync(Ct);
            using (scope.ServiceProvider.GetRequiredService<IExecutionContextAccessor>().Use(new MarshalExecutionContext { OwnerId = owner, Source = SessionSource.Api }))
            {
                Result<StartedSession> started = await scope.ServiceProvider.GetRequiredService<ExecutorService>().StartAsync(
                    "stub", JsonSerializer.SerializeToElement(new { repository = "demo" }), new NewTask { Goal = "Report.", Trigger = TaskTrigger.Now() }, Ct);
                session = started.Value.SessionId;
            }
        }

        HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", executor.Starts[^1].CallbackToken);
        using var body = new ByteArrayContent([1, 2, 3]);
        body.Headers.Add("X-Artifact-Name", "big.bin");

        HttpResponseMessage response = await client.PostAsync($"/api/v1/executor/callbacks/{session}/artifacts", body, Ct);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal("artifacts.too_large", (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString());
    }

    private sealed class CutOffStore : IArtifactStore
    {
        public Task<Result<ArtifactRecord>> CreateAsync(ArtifactDraft draft, Stream content, CancellationToken cancellationToken) =>
            throw new BadHttpRequestException("Request body too large.", StatusCodes.Status413PayloadTooLarge);

        public Task<Result<ArtifactRecord>> GetAsync(ArtifactId id, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Result<(ArtifactRecord Artifact, Stream Content)>> OpenReadAsync(ArtifactId id, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<ArtifactRecord>> ListAsync(ArtifactQuery query, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<ArtifactRecord?> FindBySourceAsync(ArtifactSource source, string reference, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Result> DeleteAsync(ArtifactId id, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<ArtifactUsage> UsageAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class StubExecutor : IExecutor
    {
        public List<ExecutorStart> Starts { get; } = [];

        public string Name => "stub";

        public string Description => "Does stub work.";

        public Result ValidateSpec(JsonElement spec) => Result.Success();

        public Task<Result<ExecutorStarted>> StartAsync(ExecutorStart start, CancellationToken cancellationToken)
        {
            Starts.Add(start);
            return Task.FromResult(Result.Success(new ExecutorStarted($"s-{Starts.Count}", "demo")));
        }

        public Task<Result> CancelAsync(string handle, CancellationToken cancellationToken) => Task.FromResult(Result.Success());

        public Task<Result> MergeAsync(string handle, string target, CancellationToken cancellationToken) => Task.FromResult(Result.Success());

        public Task<Result> DiscardAsync(string handle, string target, CancellationToken cancellationToken) => Task.FromResult(Result.Success());
    }
}
