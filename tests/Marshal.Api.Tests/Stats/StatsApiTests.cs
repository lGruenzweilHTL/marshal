using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Marshal.Abstractions.Execution;
using Marshal.Abstractions.Guard;
using Marshal.Abstractions.Health;
using Marshal.Abstractions.Identity;
using Marshal.Abstractions.Notifications;
using Marshal.Abstractions.Suggestions;
using Marshal.Abstractions.Tasks;
using Marshal.Abstractions.Tokens;
using Marshal.Abstractions.Tools;
using Marshal.Api.Tests.Auth;
using Marshal.Api.Tests.Http;
using Marshal.Data.Notifications;
using Marshal.Tasks.Suggestions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Marshal.Api.Tests.Stats;

public sealed class StatsApiTests : IAsyncLifetime
{
    private const string Stats = "/api/v1/stats";

    private MarshalApiFactory _factory = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _factory = new MarshalApiFactory(AuthFactory.Local().ToSettings(0))
        {
            TestServices = services => services.AddSingleton<IHealthWarningProvider>(new LeakyHealthProvider()),
        };
        _ = _factory.Server;
        await Task.CompletedTask;
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task AllThreeScopes_ReturnAllSections()
    {
        HttpClient machine = await _factory.ClientWithTokenAsync(ApiScopes.StatsCost, ApiScopes.StatsAttention, ApiScopes.StatsTasks);

        JsonElement body = await machine.GetFromJsonAsync<JsonElement>(Stats, Ct);

        Assert.Equal(["attention", "cost", "tasks"], body.EnumerateObject().Select(property => property.Name).Order());
        Assert.Equal(0, body.GetProperty("cost").GetProperty("runsToday").GetInt32());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("cost").GetProperty("medianFirstReplyMs").ValueKind);
        Assert.Equal(["approvals", "inbox", "inputRequests", "suggestions"], body.GetProperty("attention").EnumerateObject().Select(property => property.Name).Order());
        JsonElement tasks = body.GetProperty("tasks");
        Assert.False(tasks.GetProperty("killSwitchActive").GetBoolean());
        Assert.False(string.IsNullOrEmpty(tasks.GetProperty("version").GetString()));
    }

    [Fact]
    public async Task OneScopeMissing_OmitsThatSectionOnly()
    {
        HttpClient machine = await _factory.ClientWithTokenAsync(ApiScopes.StatsAttention, ApiScopes.StatsTasks);

        JsonElement body = await machine.GetFromJsonAsync<JsonElement>(Stats, Ct);

        Assert.Equal(["attention", "tasks"], body.EnumerateObject().Select(property => property.Name).Order());
    }

    [Fact]
    public async Task SingleScope_ReturnsOnlyItsSection()
    {
        HttpClient machine = await _factory.ClientWithTokenAsync(ApiScopes.StatsCost);

        JsonElement body = await machine.GetFromJsonAsync<JsonElement>(Stats, Ct);

        Assert.Equal(["cost"], body.EnumerateObject().Select(property => property.Name));
    }

    [Theory]
    [InlineData(ApiScopes.ConversationWrite)]
    [InlineData(ApiScopes.StatsSchedule)]
    [InlineData(ApiScopes.Admin)]
    public async Task WithoutAStatsSectionScope_Returns403(string scope)
    {
        HttpClient machine = await _factory.ClientWithTokenAsync(scope);

        Assert.Equal(HttpStatusCode.Forbidden, (await machine.GetAsync(Stats, Ct)).StatusCode);
    }

    [Fact]
    public async Task Anonymous_Returns401()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await Browser.Create(_factory).GetAsync(Stats, Ct)).StatusCode);
    }

    [Fact]
    public async Task BrowserSession_IsAuthorizedByTheSameScopes()
    {
        (HttpClient browser, _) = await Browser.SignInAsync(_factory, "user");

        JsonElement body = await browser.GetFromJsonAsync<JsonElement>(Stats, Ct);

        Assert.Equal(["attention", "cost", "tasks"], body.EnumerateObject().Select(property => property.Name).Order());
    }

    [Fact]
    public async Task OtherOwnersData_IsNotCounted()
    {
        (HttpClient alice, OwnerId aliceId) = await Browser.SignInAsync(_factory, "user");
        (_, OwnerId bobId) = await Browser.SignInAsync(_factory, "user");
        await SeedAsync(bobId);
        await SeedAsync(bobId);
        await SeedAsync(aliceId);

        JsonElement attention = (await alice.GetFromJsonAsync<JsonElement>(Stats, Ct)).GetProperty("attention");
        JsonElement tasks = (await alice.GetFromJsonAsync<JsonElement>(Stats, Ct)).GetProperty("tasks");

        // Enqueuing an approval also notifies the owner, so the inbox is compared with the owner's own rows.
        int aliceInbox = await _factory.WithDatabaseAsync(aliceId, db => db.Notifications.CountAsync(row => row.Outcome == NotificationOutcome.Inboxed && row.ConsumedAt == null, Ct));
        Assert.True(aliceInbox >= 1);
        Assert.Equal((1, aliceInbox, 1), (attention.GetProperty("approvals").GetInt32(), attention.GetProperty("inbox").GetInt32(), attention.GetProperty("suggestions").GetInt32()));
        Assert.Equal(1, tasks.GetProperty("waiting").GetInt32());
    }

    [Fact]
    public async Task Response_ContainsNoTextOfApprovalsNotificationsTasksSuggestionsOrHealthWarnings()
    {
        (HttpClient browser, OwnerId user) = await Browser.SignInAsync(_factory, "user");
        await SeedAsync(user);
        await _factory.Services.GetRequiredService<ISystemHealth>().GetWarningsAsync(Ct);

        string raw = await browser.GetStringAsync(Stats, Ct);

        JsonElement tasks = JsonDocument.Parse(raw).RootElement.GetProperty("tasks");
        Assert.True(tasks.GetProperty("healthWarnings").GetInt32() >= 1);
        Assert.Equal("warning", tasks.GetProperty("healthSeverity").GetString());
        Assert.Equal(1, JsonDocument.Parse(raw).RootElement.GetProperty("attention").GetProperty("approvals").GetInt32());
        foreach (string secret in new[] { Secret.Approval, Secret.Tool, Secret.Arguments, Secret.Notification, Secret.TaskGoal, Secret.TaskName, Secret.Suggestion, Secret.Health, "unlock", "front" })
            Assert.DoesNotContain(secret, raw, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Schedule_NeedsTheScheduleScope()
    {
        HttpClient machine = await _factory.ClientWithTokenAsync(ApiScopes.StatsCost, ApiScopes.StatsAttention, ApiScopes.StatsTasks);

        HttpResponseMessage response = await machine.GetAsync(ScheduleUrl(DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddDays(1)), Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Schedule_ListsDailyRunsOfTheCallersTasks_WithoutGoals()
    {
        (HttpClient browser, OwnerId user) = await Browser.SignInAsync(_factory, "user");
        await CreateTaskAsync(user, TaskTrigger.Cron("0 7 * * *"), "briefing");
        await CreateTaskAsync(user, TaskTrigger.At(DateTimeOffset.UtcNow.AddHours(2)), null);
        (_, OwnerId bob) = await Browser.SignInAsync(_factory, "user");
        await CreateTaskAsync(bob, TaskTrigger.Cron("0 8 * * *"), "bobs");
        DateTimeOffset from = DateTimeOffset.UtcNow;

        string raw = await browser.GetStringAsync(ScheduleUrl(from, from.AddDays(7)), Ct);

        JsonElement root = JsonDocument.Parse(raw).RootElement;
        List<JsonElement> runs = [.. root.GetProperty("runs").EnumerateArray()];
        Assert.False(root.GetProperty("truncated").GetBoolean());
        Assert.Equal(1, runs.Count(run => run.GetProperty("name").ValueKind == JsonValueKind.Null));
        Assert.True(runs.Count(run => run.GetProperty("name").GetString() == "briefing") is 7 or 8);
        Assert.DoesNotContain(runs, run => run.GetProperty("name").GetString() == "bobs");
        Assert.Equal(["name", "startsAt", "taskId"], runs[0].EnumerateObject().Select(property => property.Name).Order());
        Assert.DoesNotContain(Secret.TaskGoal, raw, StringComparison.Ordinal);
        Assert.Equal(runs.Select(run => run.GetProperty("startsAt").GetDateTimeOffset()).Order(), runs.Select(run => run.GetProperty("startsAt").GetDateTimeOffset()));
    }

    [Fact]
    public async Task Schedule_TokenWithScope_IsAllowed()
    {
        HttpClient machine = await _factory.ClientWithTokenAsync(ApiScopes.StatsSchedule);
        DateTimeOffset from = DateTimeOffset.UtcNow;

        HttpResponseMessage response = await machine.GetAsync(ScheduleUrl(from, from.AddDays(1)), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty((await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("runs").EnumerateArray());
    }

    [Fact]
    public async Task Schedule_Range_IsValidated()
    {
        HttpClient machine = await _factory.ClientWithTokenAsync(ApiScopes.StatsSchedule);
        DateTimeOffset from = DateTimeOffset.UtcNow;

        HttpResponseMessage tooLong = await machine.GetAsync(ScheduleUrl(from, from.AddDays(90)), Ct);
        HttpResponseMessage maximum = await machine.GetAsync(ScheduleUrl(from, from.AddDays(62)), Ct);
        HttpResponseMessage reversed = await machine.GetAsync(ScheduleUrl(from, from.AddDays(-1)), Ct);
        HttpResponseMessage empty = await machine.GetAsync(ScheduleUrl(from, from), Ct);
        HttpResponseMessage missing = await machine.GetAsync($"{Stats}/schedule?from={Uri.EscapeDataString(from.ToString("O"))}", Ct);

        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        Assert.Contains("62", await tooLong.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, maximum.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, reversed.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
    }

    private static string ScheduleUrl(DateTimeOffset from, DateTimeOffset to) =>
        $"{Stats}/schedule?from={Uri.EscapeDataString(from.ToString("O"))}&to={Uri.EscapeDataString(to.ToString("O"))}";

    private async Task CreateTaskAsync(OwnerId owner, TaskTrigger trigger, string? name)
    {
        using (_factory.Services.GetRequiredService<IExecutionContextAccessor>().Use(new MarshalExecutionContext { OwnerId = owner, Source = SessionSource.Api }))
            Assert.True((await _factory.Services.GetRequiredService<ITaskStore>().CreateAsync(new NewTask { Goal = Secret.TaskGoal, Trigger = trigger, Name = name }, Ct)).IsSuccess);
    }

    // One open approval, one unread inbox item, one open suggestion and one waiting task for the owner, all with recognizable texts.
    private async Task SeedAsync(OwnerId owner)
    {
        IServiceProvider services = _factory.Services;
        var context = new MarshalExecutionContext { OwnerId = owner, Source = SessionSource.Task, IsInteractive = false };
        using (services.GetRequiredService<IExecutionContextAccessor>().Use(context))
        {
            ITaskStore tasks = services.GetRequiredService<ITaskStore>();
            TaskRecord task = (await tasks.CreateAsync(new NewTask { Goal = Secret.TaskGoal, Name = $"{Secret.TaskName}-{Guid.NewGuid().ToString("N")[..6]}", Trigger = TaskTrigger.At(DateTimeOffset.UtcNow.AddDays(1)) }, Ct)).Value;
            await tasks.UpdateAsync(task with { Status = AgentTaskStatus.Waiting, NextRunAt = null }, Ct);
            await services.GetRequiredService<IApprovalQueue>().EnqueueAsync(new FreezeRequest(
                null, null, new ToolId("ha", Secret.Tool), $$"""{"{{Secret.Arguments}}":"front"}""", Secret.Approval, [new ConfirmationReason(ConfirmationReasonCode.Rule, "needs approval")], "en", DateTimeOffset.UtcNow.AddMinutes(5), task.Id), Ct);
            await services.GetRequiredService<ISuggestionStore>().AddAsync(
                new SuggestionRecord(Guid.CreateVersion7(), owner, "window_rain", "k", Secret.Suggestion, new Dictionary<string, string>(), SuggestionDelivery.Push, SuggestionStatus.Open, "nonce" + Guid.NewGuid().ToString("N"), null, null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddDays(1)), Ct);
        }

        await _factory.WithDatabaseAsync(owner, async db =>
        {
            db.Notifications.Add(new Notification { Id = Guid.CreateVersion7(), OwnerId = owner, Source = "task:1", Priority = NotificationPriority.Low, Content = Secret.Notification, Outcome = NotificationOutcome.Inboxed, CreatedAt = DateTimeOffset.UtcNow });
            return await db.SaveChangesAsync(Ct);
        });
    }

    private static class Secret
    {
        public const string Approval = "Open sesame for the zebra door";
        public const string Tool = "unlock_vault";
        public const string Arguments = "vaultcode";
        public const string Notification = "Parcel for the purple walrus";
        public const string TaskGoal = "Water the hidden bonsai";
        public const string TaskName = "bonsai-job";
        public const string Suggestion = "Close the yellow window";
        public const string Health = "mcp-server-on-hostname-nas7";
    }

    private sealed class LeakyHealthProvider : IHealthWarningProvider
    {
        public ValueTask<IReadOnlyList<HealthCondition>> GetConditionsAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<HealthCondition>>([new HealthCondition("test", "test.leaky", HealthSeverity.Warning, new HealthText(Secret.Health, Secret.Health))]);
    }
}
