using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Marshal.Abstractions;
using Marshal.Abstractions.Secrets;
using Marshal.Plugins.Bundles;
using Marshal.Plugins.Scripting;
using Marshal.Plugins.Settings;
using Microsoft.Extensions.Logging;

namespace Marshal.Plugins.Http;

/// <summary>
/// The requests of one plugin call: only declared connections and methods, authentication added after the script's part is
/// checked. Addresses are logged without their query, which may hold a key.
/// </summary>
internal sealed partial class PluginHttpClient(
    string pluginId,
    string @namespace,
    PluginToolManifest tool,
    PluginConfiguration configuration,
    PluginLimits limits,
    ISecretStore secrets,
    Func<PluginConnectionConfiguration, HttpMessageInvoker> invokers,
    TimeProvider time,
    ILogger logger) : IPluginHttp
{
    private const int MaxRetries = 2;

    private int _requests;

    /// <inheritdoc />
    public async Task<Result<PluginHttpResponse>> SendAsync(PluginHttpRequest request, CancellationToken cancellationToken)
    {
        if (++_requests > limits.Requests)
        {
            return PluginErrors.Limit("sent too many requests");
        }

        if (!configuration.Connections.TryGetValue(request.Connection, out PluginConnectionConfiguration? connection))
        {
            return Refuse("The plugin used a connection that its manifest does not declare.");
        }

        if (!tool.Methods.Contains(request.Method, StringComparer.Ordinal))
        {
            return Refuse($"The plugin used an HTTP method that the tool does not declare; declared: {string.Join(", ", tool.Methods)}.");
        }

        if (PluginRequestUri.Create(connection.Url, request.Path) is not { } target)
        {
            return Refuse("The plugin tried to leave the URL of its connection. Paths must be relative and without '..'.");
        }

        if (request.Accept is not null && !IsAccept(request.Accept))
        {
            return Refuse("The plugin sent an invalid Accept value.");
        }

        if (connection.Auth.Type == PluginAuthType.Query && SetsParameter(target, request, connection.Auth.Name!))
        {
            return Refuse("The plugin tried to set the parameter Marshal authenticates with.");
        }

        Result<string> credential = await CredentialAsync(connection, cancellationToken);
        if (credential.IsFailure)
        {
            return credential.Error;
        }

        return await SendWithRetriesAsync(request, connection, Address(target, request, connection, credential.Value), credential.Value, cancellationToken);
    }

    private async Task<Result<PluginHttpResponse>> SendWithRetriesAsync(
        PluginHttpRequest request, PluginConnectionConfiguration connection, Uri address, string credential, CancellationToken cancellationToken)
    {
        for (int attempt = 0; ; attempt++)
        {
            (Result<PluginHttpResponse> result, bool retry) = await SendOnceAsync(request, connection, address, credential, cancellationToken);
            if (!retry || request.Method != "GET" || attempt == MaxRetries)
            {
                return result;
            }

            await Task.Delay(limits.RetryDelay * (1 << attempt), time, cancellationToken);
        }
    }

    private async Task<(Result<PluginHttpResponse> Result, bool Retry)> SendOnceAsync(
        PluginHttpRequest request, PluginConnectionConfiguration connection, Uri address, string credential, CancellationToken cancellationToken)
    {
        using HttpRequestMessage message = Message(request, connection, address, credential);
        using var timeout = new CancellationTokenSource(limits.RequestTime, time);
        using var either = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        try
        {
            using HttpResponseMessage response = await invokers(connection).SendAsync(message, either.Token);
            byte[]? body = await ReadAsync(response.Content, either.Token);
            if (body is null)
            {
                return (PluginErrors.Limit("got an answer that is too large"), false);
            }

            int status = (int)response.StatusCode;
            bool retry = response.StatusCode is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests || status >= 500;
            return (new PluginHttpResponse(status, response.Content.Headers.ContentType?.MediaType, body), retry);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return (Unreachable(connection, "did not answer in time", "timeout"), false);
        }
        catch (HttpRequestException exception) when (exception.HttpRequestError == HttpRequestError.SecureConnectionError)
        {
            return (Unreachable(connection, "showed a certificate that is not accepted", "certificate"), false);
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException)
        {
            string reason = (exception as HttpRequestException)?.HttpRequestError.ToString() ?? nameof(IOException);
            return (Unreachable(connection, $"cannot be reached ({reason})", reason), true);
        }
        catch (Exception exception) when (exception is InvalidOperationException or UriFormatException or NotSupportedException)
        {
            // An address the handler cannot use (a scheme it does not know, a malformed URI): retrying changes nothing.
            return (Unreachable(connection, "cannot be called with this address", exception.GetType().Name), false);
        }
    }

    private static HttpRequestMessage Message(PluginHttpRequest request, PluginConnectionConfiguration connection, Uri address, string credential)
    {
        var message = new HttpRequestMessage(new HttpMethod(request.Method), address);
        message.Headers.UserAgent.ParseAdd("Marshal");
        if (request.Accept is not null)
        {
            message.Headers.Accept.ParseAdd(request.Accept);
        }

        if (request.Body is not null)
        {
            message.Content = new StringContent(request.Body, Encoding.UTF8, request.ContentType ?? "text/plain");
        }

        switch (connection.Auth.Type)
        {
            case PluginAuthType.Header:
                message.Headers.TryAddWithoutValidation(connection.Auth.Name!, credential);
                break;
            case PluginAuthType.Basic:
                string pair = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{connection.Username}:{credential}"));
                message.Headers.Authorization = new AuthenticationHeaderValue("Basic", pair);
                break;
        }

        return message;
    }

    /// <summary>The value the connection authenticates with; empty without authentication.</summary>
    private async Task<Result<string>> CredentialAsync(PluginConnectionConfiguration connection, CancellationToken cancellationToken)
    {
        if (connection.Auth.Type == PluginAuthType.None)
        {
            return "";
        }

        // Read for every request, so a replaced secret needs no restart. These errors are not for the script, so their type
        // is not Unavailable, which it could catch.
        Result<string> secret = connection.Secret is { } name ? await secrets.GetAsync(name, cancellationToken) : new Error("secret.not_found", "", ErrorType.NotFound);
        if (secret.IsFailure)
        {
            if (secret.Error.Type == ErrorType.NotFound)
            {
                return new Error($"{@namespace}.unavailable", $"The secret '{connection.Secret}' of the connection '{connection.Name}' is not set.");
            }

            LogSecretUnreadable(logger, pluginId, tool.Name, secret.Error.Code, secret.Error.Message);
            return new Error($"{@namespace}.unavailable", $"The secret '{connection.Secret}' of the connection '{connection.Name}' could not be read. The log has the details.");
        }

        string value = secret.Value.Trim();
        if (connection.Auth.Type != PluginAuthType.Basic)
        {
            // A setting the format uses must exist; without it the header would be filled with an empty value.
            foreach (Match match in Placeholder().Matches(connection.Auth.Format))
            {
                if (match.Groups[1].Success && !configuration.Settings.ContainsKey(match.Groups[1].Value))
                {
                    return new Error($"{@namespace}.unavailable", $"The setting '{match.Groups[1].Value}' that the connection '{connection.Name}' authenticates with is not set.");
                }
            }

            // One pass, so a placeholder inside a value is not filled.
            value = Placeholder().Replace(connection.Auth.Format, match => match.Groups[1].Success ? Setting(match.Groups[1].Value) : value);
        }

        return connection.Auth.Type == PluginAuthType.Header && value.Any(char.IsControl)
            ? new Error($"{@namespace}.unavailable", $"The secret '{connection.Secret}' of the connection '{connection.Name}' has a line break or control character.")
            : value;
    }

    private string Setting(string key) =>
        !configuration.Settings.TryGetValue(key, out JsonElement value) ? "" : value.ValueKind == JsonValueKind.String ? value.GetString()! : value.GetRawText();

    private static Uri Address(Uri target, PluginHttpRequest request, PluginConnectionConfiguration connection, string credential)
    {
        IEnumerable<KeyValuePair<string, string>> parameters = request.Query;
        if (connection.Auth.Type == PluginAuthType.Query)
        {
            parameters = parameters.Append(KeyValuePair.Create(connection.Auth.Name!, credential));
        }

        string query = string.Join('&', parameters.Select(pair => $"{Uri.EscapeDataString(pair.Key)}={Uri.EscapeDataString(pair.Value)}"));
        return query.Length == 0 ? target : new UriBuilder(target) { Query = target.Query.Length > 1 ? $"{target.Query}&{query}" : query }.Uri;
    }

    private static bool SetsParameter(Uri target, PluginHttpRequest request, string name) =>
        request.Query.Select(pair => pair.Key)
            .Concat(target.Query.TrimStart('?').Split('&').Select(part => Uri.UnescapeDataString(part.Split('=')[0].Replace('+', ' '))))
            .Contains(name, StringComparer.OrdinalIgnoreCase);

    private static bool IsAccept(string value)
    {
        using var message = new HttpRequestMessage();
        return !value.Any(char.IsControl) && message.Headers.Accept.TryParseAdd(value);
    }

    // Reads at most one byte more than allowed, whatever length the server announces.
    private async Task<byte[]?> ReadAsync(HttpContent content, CancellationToken cancellationToken)
    {
        if (content.Headers.ContentLength > limits.ResponseBytes)
        {
            return null;
        }

        await using Stream stream = await content.ReadAsStreamAsync(cancellationToken);
        using var buffer = new MemoryStream();
        byte[] chunk = new byte[16 * 1024];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > limits.ResponseBytes)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    private Error Refuse(string message)
    {
        LogRefused(logger, pluginId, tool.Name, message);
        return new Error("plugin.request_refused", message);
    }

    private Error Unreachable(PluginConnectionConfiguration connection, string what, string reason)
    {
        string server = connection.Url.GetLeftPart(UriPartial.Authority);
        LogUnreachable(logger, pluginId, tool.Name, server, reason);
        return new Error($"{@namespace}.unavailable", $"The server of the connection '{connection.Name}' {what}.", ErrorType.Unavailable);
    }

    [GeneratedRegex(@"\{(?:secret|settings\.([A-Za-z0-9]+))\}")]
    private static partial Regex Placeholder();

    [LoggerMessage(Level = LogLevel.Warning, Message = "Plugin {Plugin}, tool {Tool}: request refused: {Reason}")]
    private static partial void LogRefused(ILogger logger, string plugin, string tool, string reason);

    [LoggerMessage(Level = LogLevel.Error, Message = "Plugin {Plugin}, tool {Tool}: the secret store could not read the connection's secret: {Code}: {Reason}")]
    private static partial void LogSecretUnreadable(ILogger logger, string plugin, string tool, string code, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Plugin {Plugin}, tool {Tool}: no answer from {Server} ({Reason})")]
    private static partial void LogUnreachable(ILogger logger, string plugin, string tool, string server, string reason);
}
