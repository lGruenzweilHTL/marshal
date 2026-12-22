using System.Globalization;
using System.Text;

namespace Marshal.Api.Cli.Setup;

/// <summary>
/// The text of <c>compose.yaml</c> and the Caddyfile. The plain HTTP port (8080 unless taken) is published in every way (Home Assistant and other clients with
/// a token use it). The running instance only gets <c>config/</c> and its data volume: never <c>compose.yaml</c>,
/// <c>update.sh</c> or the <c>secrets/</c> folder (its secrets arrive as Docker secrets, one file each).
/// </summary>
internal static class ComposeRenderer
{
    public const string Image = "ghcr.io/lgruenzweilhtl/marshal";
    public const string CaddyImage = "caddy:2";
    public const string CaddyfilePath = "caddy/Caddyfile";

    /// <summary>The port of Marshal's plain HTTP inside the container.</summary>
    public const int ContainerHttpPort = 8080;

    /// <summary>The port of Marshal's own HTTPS inside the container.</summary>
    public const int ContainerHttpsPort = 8443;

    // Docker keeps every log line of a container forever by default: 3 files of 10 MB per service are enough.
    private const string Logging = "    logging:\n      driver: json-file\n      options:\n        max-size: \"10m\"\n        max-file: \"3\"\n";

    /// <param name="a">The answers.</param>
    /// <param name="tag">The image tag.</param>
    /// <param name="writtenBy">The version named in the header, which decides the layout the file is read as later; the image tag unless
    /// an upgrade writes the layout of a release while the image line still names another.</param>
    public static string Compose(SetupDraft a, string tag, string? writtenBy = null)
    {
        bool ollama = new[] { a.ModelEndpoint, a.EmbeddingEndpoint }.Any(IsOllamaService);
        string[] secrets = [.. a.Secrets.Keys.Order(StringComparer.Ordinal)];
        bool caddy = a.CaddyDomain.Length > 0;

        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"""
            # Written by `marshal init` for Marshal {writtenBy ?? tag}. Marshal and its data volume, with the secrets in ./secrets as Docker secrets
            # (files, never part of ./config). Update with ./update.sh; to pin another version change the image tag.
            services:
              marshal:
                image: {Image}:{tag}
                restart: unless-stopped
                ports:

            """);
        text.Append(CultureInfo.InvariantCulture, $"      - \"{a.HttpPort}:{ContainerHttpPort}\"\n");
        if (a.LocalCertificate)
            text.Append(CultureInfo.InvariantCulture, $"      - \"{a.HttpsPort}:{ContainerHttpsPort}\"\n");
        text.Append("""
                volumes:

            """);
        text.Append(a.ConfigEditor
            ? string.Create(CultureInfo.InvariantCulture, $"      # rw: admins can change the configuration in the web UI (the folder belongs to group {a.ConfigGroup}, group write, setgid).\n      - ./config:/config:rw\n")
            : ReadOnlyConfig(a));
        text.Append("      - marshal-data:/data\n");
        if (secrets.Length > 0)
            text.Append("    secrets:\n").AppendJoin("", secrets.Select(name => $"      - {name}\n"));
        if (a.NeedsGroupAdd)
            text.Append(CultureInfo.InvariantCulture, $"    # The group of config/ (your user's primary group), so Marshal and you can both edit the files.\n    group_add:\n      - \"{a.ConfigGroup}\"\n");
        if (a.UsesHostGateway)
            text.Append("    extra_hosts:\n      - \"host.docker.internal:host-gateway\"\n");
        if (a.ExternalNetwork.Length > 0)
            text.Append(CultureInfo.InvariantCulture, $"    networks:\n      - default\n      - {a.ExternalNetwork}\n");
        if (ollama)
            text.Append("    depends_on:\n      - ollama\n");
        text.Append(Logging);

        if (caddy)
        {
            text.Append(CultureInfo.InvariantCulture, $"""

                  caddy:
                    image: {CaddyImage}
                    restart: unless-stopped
                    ports:
                      - "80:80"
                      - "443:443"
                      - "443:443/udp"
                    volumes:
                      # The folder, not the file: an editor that replaces the file would otherwise leave Caddy with the old one.
                      - ./caddy:/etc/caddy:ro
                      - caddy-data:/data
                      - caddy-config:/config
                    networks:
                      default:
                        ipv4_address: {a.CaddyAddress}
                    depends_on:
                      - marshal
                    logging:
                      driver: json-file
                      options:
                        max-size: "10m"
                        max-file: "3"

                """);
        }

        if (ollama)
        {
            text.Append("""

                  ollama:
                    image: ollama/ollama:latest
                    restart: unless-stopped
                    volumes:
                      - ollama-models:/root/.ollama
                    logging:
                      driver: json-file
                      options:
                        max-size: "10m"
                        max-file: "3"

                """);
            text.Append(a.OllamaGpu ? """
                    deploy:
                      resources:
                        reservations:
                          devices:
                            - driver: nvidia
                              count: all
                              capabilities: [gpu]

                """ : """
                    # With an NVIDIA GPU (and its container runtime) add:
                    # deploy:
                    #   resources:
                    #     reservations:
                    #       devices:
                    #         - driver: nvidia
                    #           count: all
                    #           capabilities: [gpu]

                """);
        }

        if (secrets.Length > 0)
        {
            text.Append("\nsecrets:\n");
            foreach (string name in secrets)
                text.Append(CultureInfo.InvariantCulture, $"  {name}:\n    file: ./secrets/{name}\n");
        }

        if (a.PinnedSubnet.Length > 0 || a.ExternalNetwork.Length > 0)
        {
            text.Append("\nnetworks:\n");
            if (a.PinnedSubnet.Length > 0)
            {
                text.Append(CultureInfo.InvariantCulture, $"""
                      # Pinned, so the address of the proxy that Marshal trusts does not change. Docker hands out its own
                      # addresses from ip_range (the lower half); the proxy's fixed address is in the upper half.
                      default:
                        ipam:
                          config:
                            - subnet: {a.PinnedSubnet}
                              ip_range: {HostFacts.DynamicRange(a.PinnedSubnet)}
                              gateway: {HostFacts.Gateway(a.PinnedSubnet)}

                    """);
            }

            if (a.ExternalNetwork.Length > 0)
                text.Append(CultureInfo.InvariantCulture, $"  {a.ExternalNetwork}:\n    name: {a.ExternalNetwork}\n    external: true\n");
        }

        text.Append("\nvolumes:\n  marshal-data:\n");
        if (caddy)
            text.Append("  caddy-data:\n  caddy-config:\n");
        if (ollama)
            text.Append("  ollama-models:\n");
        return text.ToString();
    }


    /// <summary>
    /// <c>compose.yaml</c> exactly as <c>marshal init</c> 0.2.0 wrote it (taken from that release): port 8080 only, <c>config/</c>
    /// read-only, the Ollama service with the GPU lines as a comment. The setup needs it to tell an unedited 0.2.0 file from an
    /// edited one when it runs again or upgrades the install.
    /// </summary>
    public static string Compose020(SetupDraft a, string tag)
    {
        bool ollama = new[] { a.ModelEndpoint, a.EmbeddingEndpoint }.Any(IsOllamaService);
        string[] secrets = [.. a.Secrets.Keys.Order(StringComparer.Ordinal)];

        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"""
            # Written by `marshal init` for Marshal {tag}. Marshal and its data volume, with the secrets in ./secrets as Docker secrets
            # (files, never part of ./config). Update with ./update.sh; to pin another version change the image tag.
            services:
              marshal:
                image: {Image}:{tag}
                restart: unless-stopped
                ports:
                  - "8080:8080"
                volumes:
                  # ro: the config editor in the web UI is read-only. rw enables it; edit the files from outside with `ro` if you prefer.
                  - ./config:/config:ro
                  - marshal-data:/data

            """);
        if (secrets.Length > 0)
            text.Append("    secrets:\n").AppendJoin("", secrets.Select(name => $"      - {name}\n"));
        if (ollama)
            text.Append("    depends_on:\n      - ollama\n");

        if (ollama)
        {
            text.Append("""

                  ollama:
                    image: ollama/ollama:latest
                    restart: unless-stopped
                    volumes:
                      - ollama-models:/root/.ollama
                    # With an NVIDIA GPU add:
                    # deploy:
                    #   resources:
                    #     reservations:
                    #       devices:
                    #         - driver: nvidia
                    #           count: all
                    #           capabilities: [gpu]

                """);
        }

        if (secrets.Length > 0)
        {
            text.Append("\nsecrets:\n");
            foreach (string name in secrets)
                text.Append(CultureInfo.InvariantCulture, $"  {name}:\n    file: ./secrets/{name}\n");
        }

        text.Append("\nvolumes:\n  marshal-data:\n");
        if (ollama)
            text.Append("  ollama-models:\n");
        return text.ToString();
    }

    /// <summary>The template that wrote a file of version <paramref name="writtenBy"/>.</summary>
    public static string ComposeOf(string writtenBy, SetupDraft a) => ComposeOf(writtenBy, a, writtenBy);

    /// <summary>The template of the version <paramref name="writtenBy"/>, with <paramref name="tag"/> as the image tag.</summary>
    public static string ComposeOf(string writtenBy, SetupDraft a, string tag) => IsLegacyLayout(writtenBy) ? Compose020(a, tag) : Compose(a, tag);

    /// <summary>True for a file written before 0.3.0: no HTTPS port, no log rotation.</summary>
    public static bool IsLegacyLayout(string tag) =>
        Version.TryParse(tag.Split('-', '+')[0], out Version? version) && version < new Version(0, 3, 0);

    // The comment must be a recipe that works: rw, the group under group_add (unless it is Marshal's own), and the folder's group.
    private static string ReadOnlyConfig(SetupDraft a)
    {
        int group = a.ConfigGroup;
        string addGroup = group == ImageUser.Fallback.Gid ? "" : string.Create(CultureInfo.InvariantCulture, $", add group_add: [\"{group}\"] to this service");
        return string.Create(CultureInfo.InvariantCulture, $$"""
                  # ro: the config editor in the web UI cannot save. To let admins edit the configuration there, change ro to rw{{addGroup}},
                  # and run: sudo chown -R :{{group}} config && sudo chmod -R g+w config && sudo find config -type d -exec chmod g+s {} +
                  - ./config:/config:ro

            """);
    }

    public static string Caddyfile(SetupDraft a) => $$"""
        # Written by `marshal init`. Caddy gets and renews the certificate for {{a.CaddyDomain}} by itself (the DNS record must point
        # to this host, and ports 80 and 443 must be reachable from the internet). Marshal trusts only this proxy's fixed address.
        {{a.CaddyDomain}} {
        	reverse_proxy marshal:8080
        }

        """;

    // The compose service name `ollama`: the example's default endpoint, which only works with the service next to Marshal.
    internal static bool IsOllamaService(string endpoint) =>
        Uri.TryCreate(endpoint, UriKind.Absolute, out Uri? uri) && uri.Host == "ollama";
}
