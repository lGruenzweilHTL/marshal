using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Marshal.Integrations.Mail.Tests.Imap;

/// <summary>
/// A minimal IMAP responder with a script: <c>AUTHENTICATE</c> succeeds, every other command is answered by the script given to <see cref="Start"/>:
/// tagged lines (<c>{tag}</c> is replaced) or, when it returns <c>null</c>, by dropping the connection.
/// </summary>
internal sealed class ScriptedImapServer : IAsyncDisposable
{
    private readonly TcpListener _listener;
    private readonly Task _loop;
    private readonly CancellationTokenSource _stop = new();
    private readonly Func<string, string[]?> _respond;

    private ScriptedImapServer(Func<string, string[]?> respond)
    {
        _respond = respond;
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        _loop = Task.Run(ServeAsync);
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public static ScriptedImapServer Start(Func<string, string[]?> respond) => new(respond);

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener.Stop();
        try
        {
            await _loop;
        }
        catch (Exception exception) when (exception is OperationCanceledException or SocketException or IOException or ObjectDisposedException)
        {
        }

        _stop.Dispose();
    }

    private async Task ServeAsync()
    {
        using TcpClient client = await _listener.AcceptTcpClientAsync(_stop.Token);
        await using NetworkStream stream = client.GetStream();
        using var reader = new StreamReader(stream, Encoding.ASCII);
        await using var writer = new StreamWriter(stream, Encoding.ASCII) { NewLine = "\r\n", AutoFlush = true };
        await writer.WriteLineAsync("* OK [CAPABILITY IMAP4rev1 SASL-IR AUTH=XOAUTH2] ready");
        while (await reader.ReadLineAsync(_stop.Token) is { } line)
        {
            int space = line.IndexOf(' ', StringComparison.Ordinal);
            string tag = line[..space];
            string command = line[(space + 1)..];
            if (command.StartsWith("CAPABILITY", StringComparison.Ordinal))
            {
                await writer.WriteLineAsync("* CAPABILITY IMAP4rev1 SASL-IR AUTH=XOAUTH2");
                await writer.WriteLineAsync($"{tag} OK done");
            }
            else if (command.StartsWith("AUTHENTICATE", StringComparison.Ordinal))
            {
                await writer.WriteLineAsync($"{tag} OK [CAPABILITY IMAP4rev1] Logged in");
            }
            else if (_respond(command) is { } lines)
            {
                foreach (string answer in lines)
                    await writer.WriteLineAsync(answer.Replace("{tag}", tag, StringComparison.Ordinal));
            }
            else
            {
                return;
            }
        }
    }
}
