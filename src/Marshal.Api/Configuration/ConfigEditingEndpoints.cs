using System.Text.Json;
using System.Text.Json.Nodes;
using Marshal.Abstractions;
using Marshal.Abstractions.Mcp;
using Marshal.Abstractions.Skills;
using Marshal.Abstractions.Templates;
using Marshal.Api.Auth;
using Marshal.Api.Problems;
using Marshal.Core.Configuration;
using Marshal.Core.Configuration.Editing;
using Marshal.Core.Guard;
using Marshal.Core.Satellites;
using Marshal.Plugins.Settings;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Marshal.Api.Configuration;

/// <summary>
/// <c>/config/files</c> and friends: the config editor's API for admins. Files are addressed by their path below <c>/config</c>;
/// the version of a file (SHA-256 of its bytes) is its <c>ETag</c> and the precondition of every change (<c>If-Match</c>,
/// <c>If-None-Match: *</c> to create). Validation errors carry key path, line and column, never values. Secret values never
/// pass through here, only secret names.
/// </summary>
internal static class ConfigEditingEndpoints
{
    internal const string PreconditionRequired = "config.precondition_required";
    internal const string InvalidRequest = "config.invalid_request";

    public static RouteGroupBuilder MapConfigEditingEndpoints(this RouteGroupBuilder group)
    {
        const string tag = "ConfigEditing";
        group.MapGet("/config/files", ListAsync).RequireAuthorization(Policies.Admin).WithTags(tag).WithName("ListConfigFiles")
            .WithDescription("Editable config files with kind, version and last reload error, and whether editing is available (writable mount, no demo mode).");
        group.MapGet("/config/files/{*path}", ReadAsync).RequireAuthorization(Policies.Admin).WithTags(tag).WithName("GetConfigFile")
            .WithDescription("A config file: text, version (also the ETag) and, for kinds with a form, the schema, parsed values and the paths only the raw editor can change.");
        group.MapPut("/config/files/{*path}", SaveAsync).RequireAuthorization(Policies.Admin).WithTags(tag).WithName("SaveConfigFile")
            .WithDescription("Saves the raw text of a file when If-Match names its current version; If-None-Match: * creates a file that does not exist. Nothing is written when the text is invalid (422).");
        group.MapPatch("/config/files/{*path}", PatchAsync).RequireAuthorization(Policies.Admin).WithTags(tag).WithName("PatchConfigFile")
            .WithDescription("Applies set, remove, append and add operations to the YAML of a file (the frontmatter of Markdown files) and keeps comments and layout. Needs If-Match.");
        group.MapDelete("/config/files/{*path}", DeleteAsync).RequireAuthorization(Policies.Admin).WithTags(tag).WithName("DeleteConfigFile")
            .WithDescription("Deletes a file when If-Match names its current version; the SKILL.md of a skill deletes the whole skill folder. A history copy is kept.");
        group.MapPost("/config/validate/{*path}", ValidateAsync).RequireAuthorization(Policies.Admin).WithTags(tag).WithName("ValidateConfigFile")
            .WithDescription("Dry run of raw text or patch operations: reports every error a save would, writes nothing. Works in demo mode and on a read-only mount.");
        group.MapGet("/config/history/{*path}", ListHistoryAsync).RequireAuthorization(Policies.Admin).WithTags(tag).WithName("ListConfigFileHistory")
            .WithDescription("History copies of a file, newest first. A skill file lists the copies of its folder.");
        group.MapGet("/config/history-entries/{id}/{*path}", ReadHistoryAsync).RequireAuthorization(Policies.Admin).WithTags(tag).WithName("GetConfigFileHistoryEntry")
            .WithDescription("The files of one history copy, by path relative to the copied file or folder.");
        group.MapPost("/config/restore/{id}/{*path}", RestoreAsync).RequireAuthorization(Policies.Admin).WithTags(tag).WithName("RestoreConfigFile")
            .WithDescription("Saves a history copy over the file like a normal save (validated, audited as a restore). Needs If-Match with the current version, or the absent version for a deleted file.");
        group.MapGet("/config/sources", GetSources).RequireAuthorization(Policies.Admin).WithTags(tag).WithName("GetConfigSources")
            .WithDescription("Where each marshal.yaml key gets its value (file, environment variable or default) and the keys changed since startup that need a restart.");
        return group;
    }

    private static async Task<Ok<ConfigFileList>> ListAsync(
        IConfigFileStore store,
        IConfigDemoMode demo,
        YamlConfigFile<RiskRulesFile> risk,
        YamlConfigFile<SatellitesFile> satellites,
        YamlConfigFile<PluginsFile> plugins,
        ISkillCatalog skills,
        ITemplateCatalog templates,
        IMcpServerCatalog servers,
        IEnumerable<IConfigFileKind> kinds,
        CancellationToken ct)
    {
        Dictionary<string, string> errors = [];
        foreach (ConfigError error in ConfigEndpoints.LoadErrors(risk, satellites, plugins, skills, templates, servers))
            errors.TryAdd(error.File, error.Message);
        var restart = kinds.ToDictionary(kind => kind.Name, kind => kind.RequiresRestart, StringComparer.Ordinal);

        IReadOnlyList<ConfigFileEntry> entries = await store.ListAsync(ct);
        string? blocked = Blocked(demo, store);
        return TypedResults.Ok(new ConfigFileList(
            blocked is null,
            blocked,
            [.. entries.Select(entry => new ConfigFileSummary(entry.Path, entry.Kind, entry.Version, restart.GetValueOrDefault(entry.Kind), errors.GetValueOrDefault(entry.Path)))]));
    }

    private static async Task<Results<Ok<ConfigFileDetail>, ProblemHttpResult>> ReadAsync(
        string path,
        IConfigFileStore store,
        IEnumerable<IConfigFileKind> kinds,
        ConfigFormReader forms,
        YamlConfigFile<RiskRulesFile> risk,
        YamlConfigFile<SatellitesFile> satellites,
        YamlConfigFile<PluginsFile> plugins,
        ISkillCatalog skills,
        ITemplateCatalog templates,
        IMcpServerCatalog servers,
        HttpResponse response,
        CancellationToken ct)
    {
        Result<string> resolved = store.Resolve(path);
        if (resolved.IsFailure)
            return resolved.Error.ToProblem();
        IConfigFileKind? kind = kinds.FirstOrDefault(candidate => candidate.Matches(path));
        if (kind is null)
            return NotEditable(path);

        Result<ConfigFileContent> read = await store.ReadAsync(path, ct);
        if (read.IsFailure)
            return read.Error.ToProblem();
        if (!read.Value.Exists)
            return new Error(ConfigFileErrors.NotFound, $"{path} does not exist.", ErrorType.NotFound).ToProblem();

        string text = read.Value.Text!;
        ConfigForm? form = forms.Read(kind, path, text);
        string? reloadError = ConfigEndpoints.LoadErrors(risk, satellites, plugins, skills, templates, servers).FirstOrDefault(error => error.File == path)?.Message;
        response.Headers.ETag = ETag(read.Value.Version);
        return TypedResults.Ok(new ConfigFileDetail(path, kind.Name, read.Value.Version, kind.RequiresRestart, text, reloadError, form?.Schema, form?.Values, form?.RawOnlyPaths ?? []));
    }

    private static async Task<Results<Ok<ConfigWriteResult>, ProblemHttpResult>> SaveAsync(
        string path, ConfigTextRequest request, HttpRequest http, HttpResponse response, System.Security.Claims.ClaimsPrincipal user, IConfigEditor editor, CancellationToken ct)
    {
        if (request.Text is null)
            return new Error(InvalidRequest, "The request needs: text.", ErrorType.Validation).ToProblem();

        ConfigActor actor = Actor(user);
        if (CreateRequested(http))
            return Finish(await editor.CreateAsync(actor, path, request.Text, ct), path, response);
        if (IfMatch(http) is not { } version)
            return MissingPrecondition();
        return Finish(await editor.SaveAsync(actor, path, request.Text, version, ct), path, response);
    }

    private static async Task<Results<Ok<ConfigWriteResult>, ProblemHttpResult>> PatchAsync(
        string path, ConfigPatchRequest request, HttpRequest http, HttpResponse response, System.Security.Claims.ClaimsPrincipal user, IConfigEditor editor, CancellationToken ct)
    {
        if (IfMatch(http) is not { } version)
            return MissingPrecondition();
        if (ToOperations(request.Operations) is not { } operations)
            return BadOperations();
        return Finish(await editor.PatchAsync(Actor(user), path, operations, version, ct), path, response);
    }

    private static async Task<Results<Ok<ConfigWriteResult>, ProblemHttpResult>> DeleteAsync(
        string path, HttpRequest http, HttpResponse response, System.Security.Claims.ClaimsPrincipal user, IConfigEditor editor, CancellationToken ct)
    {
        if (IfMatch(http) is not { } version)
            return MissingPrecondition();
        return Finish(await editor.DeleteAsync(Actor(user), path, version, ct), path, response);
    }

    private static async Task<Results<Ok<ConfigWriteResult>, ProblemHttpResult>> RestoreAsync(
        string id, string path, HttpRequest http, HttpResponse response, System.Security.Claims.ClaimsPrincipal user, IConfigEditor editor, CancellationToken ct)
    {
        if (IfMatch(http) is not { } version)
            return MissingPrecondition();
        return Finish(await editor.RestoreAsync(Actor(user), path, id, version, ct), path, response);
    }

    private static async Task<Results<Ok<ConfigValidationResult>, ProblemHttpResult>> ValidateAsync(string path, ConfigValidateRequest request, IConfigEditor editor, CancellationToken ct)
    {
        Result<IReadOnlyList<ConfigValidationError>> result;
        if (request.Text is not null && request.Operations is null)
            result = await editor.ValidateAsync(path, request.Text, ct);
        else if (request.Operations is not null && request.Text is null)
            result = ToOperations(request.Operations) is { } operations ? await editor.ValidatePatchAsync(path, operations, ct) : Result.Failure<IReadOnlyList<ConfigValidationError>>(BadOperationsError);
        else
            return new Error(InvalidRequest, "Send either text or operations.", ErrorType.Validation).ToProblem();

        return result.IsFailure ? Problem(result.Error) : TypedResults.Ok(new ConfigValidationResult(result.Value.Count == 0, result.Value));
    }

    private static async Task<Results<Ok<IReadOnlyList<ConfigHistoryEntry>>, ProblemHttpResult>> ListHistoryAsync(string path, IConfigEditor editor, CancellationToken ct)
    {
        Result<IReadOnlyList<ConfigHistoryEntry>> result = await editor.ListHistoryAsync(path, ct);
        return result.IsFailure ? Problem(result.Error) : TypedResults.Ok(result.Value);
    }

    private static async Task<Results<Ok<ConfigHistorySnapshot>, ProblemHttpResult>> ReadHistoryAsync(string id, string path, IConfigEditor editor, CancellationToken ct)
    {
        Result<ConfigHistorySnapshot> result = await editor.ReadHistoryAsync(path, id, ct);
        return result.IsFailure ? Problem(result.Error) : TypedResults.Ok(result.Value);
    }

    private static Ok<ConfigSources> GetSources(IConfigValueSources sources) => TypedResults.Ok(new ConfigSources(sources.Sources(), sources.RestartPending()));

    /// <summary>Why editing is off: <c>demo</c>, <c>readOnly</c>, or <c>null</c> when it is available.</summary>
    internal static string? Blocked(IConfigDemoMode demo, IConfigFileStore store) => demo.IsDemo ? "demo" : store.IsWritable() ? null : "readOnly";

    private static readonly Error BadOperationsError = new(InvalidRequest, "Operations need an op of set, remove, append or add, a path, and a key and value where the op uses them.", ErrorType.Validation);

    private static ConfigActor Actor(System.Security.Claims.ClaimsPrincipal user)
    {
        (Marshal.Abstractions.Audit.AuditActorKind kind, string id) = user.Actor();
        return new ConfigActor(kind, id);
    }

    private static string ETag(string version) => $"\"{version}\"";

    // The version from If-Match (a quoted ETag; a weak prefix is tolerated), or null when the header is missing.
    private static string? IfMatch(HttpRequest request)
    {
        string header = request.Headers.IfMatch.ToString().Trim();
        return header.Length == 0 ? null : header.StartsWith("W/", StringComparison.Ordinal) ? header[2..].Trim('"') : header.Trim('"');
    }

    private static bool CreateRequested(HttpRequest request) => request.Headers.IfNoneMatch.ToString().Trim() == "*";

    private static List<YamlPatchOperation>? ToOperations(IReadOnlyList<ConfigPatchOperation>? requests)
    {
        if (requests is null)
            return null;
        List<YamlPatchOperation> operations = [];
        foreach (ConfigPatchOperation request in requests)
        {
            if (request.Path is null)
                return null;
            YamlPatchOperation? operation = request.Op switch
            {
                "set" => new YamlSetOperation(request.Path, Value(request.Value)),
                "remove" => new YamlRemoveOperation(request.Path),
                "append" => new YamlAppendOperation(request.Path, Value(request.Value)),
                "add" when request.Key is not null => new YamlAddOperation(request.Path, request.Key, Value(request.Value)),
                _ => null,
            };
            if (operation is null)
                return null;
            operations.Add(operation);
        }

        return operations;
    }

    private static JsonElement? Value(JsonElement? value) => value is { ValueKind: not (JsonValueKind.Null or JsonValueKind.Undefined) } element ? element.Clone() : null;

    private static Results<Ok<ConfigWriteResult>, ProblemHttpResult> Finish(ConfigEditOutcome outcome, string path, HttpResponse response)
    {
        if (!outcome.IsSuccess)
            return outcome.Errors.Count > 0 || outcome.Error!.Code == ConfigEditorErrors.Invalid ? Invalid(outcome) : Problem(outcome.Error!);

        if (outcome.Version is not null)
            response.Headers.ETag = ETag(outcome.Version);
        return TypedResults.Ok(new ConfigWriteResult(path, outcome.Version, outcome.ReloadError, outcome.RestartRequired));
    }

    private static ProblemHttpResult Invalid(ConfigEditOutcome outcome) => TypedResults.Problem(
        detail: outcome.Error!.Message,
        statusCode: StatusCodes.Status422UnprocessableEntity,
        title: ConfigEditorErrors.Invalid,
        extensions: new Dictionary<string, object?> { ["code"] = ConfigEditorErrors.Invalid, ["errors"] = outcome.Errors });

    // The patcher's refusals (raw only, wrong value, missing path) are semantic problems: 422. Everything else follows the error type.
    private static readonly HashSet<string> PatchRefusals =
    [
        YamlPatchErrorCodes.RawOnly, YamlPatchErrorCodes.InvalidYaml, YamlPatchErrorCodes.PathNotFound, YamlPatchErrorCodes.PathExists,
        YamlPatchErrorCodes.InvalidValue, YamlPatchErrorCodes.PatchFailed,
    ];

    private static ProblemHttpResult Problem(Error error) => PatchRefusals.Contains(error.Code)
        ? TypedResults.Problem(detail: error.Message, statusCode: StatusCodes.Status422UnprocessableEntity, title: error.Code, extensions: new Dictionary<string, object?> { ["code"] = error.Code })
        : error.ToProblem();

    private static ProblemHttpResult NotEditable(string path) => new Error(ConfigEditorErrors.NotEditable, $"{path} is not an editable config file.", ErrorType.NotFound).ToProblem();

    private static ProblemHttpResult MissingPrecondition() => TypedResults.Problem(
        detail: "Send If-Match with the file's version, or If-None-Match: * to create a file.",
        statusCode: StatusCodes.Status428PreconditionRequired,
        title: PreconditionRequired,
        extensions: new Dictionary<string, object?> { ["code"] = PreconditionRequired });

    private static ProblemHttpResult BadOperations() => BadOperationsError.ToProblem();
}

/// <summary>The editable config files.</summary>
/// <param name="Editable">True when saving is possible: <c>/config</c> accepts writes and demo mode is off.</param>
/// <param name="BlockedReason"><c>demo</c> or <c>readOnly</c> when <paramref name="Editable"/> is false, else null.</param>
/// <param name="Files">Files some kind accepts, sorted by path. Includes files whose last load failed.</param>
public sealed record ConfigFileList(bool Editable, string? BlockedReason, IReadOnlyList<ConfigFileSummary> Files);

/// <summary>One editable config file.</summary>
/// <param name="Path">Path relative to <c>/config</c>, with <c>/</c> separators.</param>
/// <param name="Kind"><c>marshal</c>, <c>risk</c>, <c>satellites</c>, <c>plugins</c>, <c>mcp</c>, <c>skill</c> or <c>template</c>.</param>
/// <param name="Version">SHA-256 (hex) of the file's bytes; also its ETag.</param>
/// <param name="RequiresRestart">True when a change applies only after a restart (<c>marshal.yaml</c>).</param>
/// <param name="ReloadError">Why the last load of this file failed, or null.</param>
public sealed record ConfigFileSummary(string Path, string Kind, string Version, bool RequiresRestart, string? ReloadError);

/// <summary>A config file with its form data.</summary>
/// <param name="Path">Path relative to <c>/config</c>.</param>
/// <param name="Kind">The file's kind.</param>
/// <param name="Version">SHA-256 (hex) of the bytes; also the ETag header.</param>
/// <param name="RequiresRestart">True when a change applies only after a restart.</param>
/// <param name="Text">The file's text.</param>
/// <param name="ReloadError">Why the last load failed, or null.</param>
/// <param name="Schema">JSON Schema for the form (of the frontmatter for Markdown files); null when only the raw editor applies.</param>
/// <param name="Values">The parsed values for the form; null without a schema or when the YAML is invalid.</param>
/// <param name="RawOnlyPaths">Key paths the form cannot edit (anchors, aliases, tags, merge keys).</param>
public sealed record ConfigFileDetail(
    string Path, string Kind, string Version, bool RequiresRestart, string Text, string? ReloadError, JsonNode? Schema, JsonNode? Values, IReadOnlyList<string> RawOnlyPaths);

/// <summary>Raw text of a file.</summary>
/// <param name="Text">The new content.</param>
public sealed record ConfigTextRequest(string Text);

/// <summary>Patch operations for a file.</summary>
/// <param name="Operations">Applied in order.</param>
public sealed record ConfigPatchRequest(IReadOnlyList<ConfigPatchOperation> Operations);

/// <summary>One patch operation.</summary>
/// <param name="Op"><c>set</c>, <c>remove</c>, <c>append</c> or <c>add</c>.</param>
/// <param name="Path">Key path (<c>satellites.kitchen.verbosity</c>, <c>risk[2].tier</c>; dots in keys as <c>\.</c>); the mapping or sequence for <c>add</c> and <c>append</c> (empty = root).</param>
/// <param name="Key">The new key for <c>add</c>.</param>
/// <param name="Value">The value for <c>set</c>, <c>append</c> and <c>add</c> (any JSON).</param>
public sealed record ConfigPatchOperation(string Op, string Path, string? Key, JsonElement? Value);

/// <summary>A dry run: either raw text or patch operations.</summary>
/// <param name="Text">Raw text to check.</param>
/// <param name="Operations">Patch operations to check against the file as it is now.</param>
public sealed record ConfigValidateRequest(string? Text, IReadOnlyList<ConfigPatchOperation>? Operations);

/// <summary>The result of a dry run.</summary>
/// <param name="Valid">True when the content has no errors.</param>
/// <param name="Errors">Every problem, without values.</param>
public sealed record ConfigValidationResult(bool Valid, IReadOnlyList<ConfigValidationError> Errors);

/// <summary>The result of a change.</summary>
/// <param name="Path">The file.</param>
/// <param name="Version">The new version (also the ETag); null after a delete.</param>
/// <param name="ReloadError">The file was written but its reload failed with this message, or null.</param>
/// <param name="RestartRequired">True when the change applies only after a restart.</param>
public sealed record ConfigWriteResult(string Path, string? Version, string? ReloadError, bool RestartRequired);

/// <summary>Where <c>marshal.yaml</c> values come from.</summary>
/// <param name="Sources">Every key set by the file or an environment variable at startup.</param>
/// <param name="RestartPending">Keys whose value in the file differs from the one the process started with.</param>
public sealed record ConfigSources(IReadOnlyList<ConfigValueSource> Sources, IReadOnlyList<string> RestartPending);
