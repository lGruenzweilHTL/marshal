using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Marshal.Api.Cli;

/// <summary>
/// <c>marshal tls export</c>: prints the root certificate of the local HTTPS certificate (PEM, never a key), for installing on
/// devices. Reads the file in the data folder only, so it works next to the running instance.
/// </summary>
internal sealed class TlsCommand(string dataFolder, TextWriter output, TextWriter error)
{
    private const string Usage = """
        Usage:
          marshal tls export    prints the root certificate (PEM) that signs Marshal's local HTTPS certificate
        """;

    public int Run(IReadOnlyList<string> args)
    {
        if (args is not ["export"])
        {
            error.WriteLine(Usage);
            return 2;
        }

        string path = Path.Combine(dataFolder, "tls", "root.pem");
        if (!File.Exists(path))
        {
            error.WriteLine("There is no local certificate yet. Set http.localCertificate.enabled to true in marshal.yaml and start Marshal once; it creates the certificate in the data folder.");
            return 1;
        }

        try
        {
            using var root = X509Certificate2.CreateFromPem(File.ReadAllText(path));
            output.WriteLine(root.ExportCertificatePem());
            return 0;
        }
        catch (Exception exception) when (exception is CryptographicException or IOException or UnauthorizedAccessException)
        {
            error.WriteLine("The root certificate in the data folder cannot be read. Start Marshal; it replaces an unusable file with a new one.");
            return 1;
        }
    }
}
