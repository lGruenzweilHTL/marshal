namespace Marshal.Api.Cli.Setup;

/// <summary>The numeric user and group Marshal runs as in the image.</summary>
internal readonly record struct ImageUser(int Uid, int Gid)
{
    /// <summary>The user name of the image (<c>USER app</c> in the Dockerfile).</summary>
    public const string Name = "app";

    /// <summary>The ASP.NET base image's <c>app</c> user, used when <c>/etc/passwd</c> has no entry.</summary>
    public static ImageUser Fallback { get; } = new(1654, 1654);

    /// <summary>Reads <paramref name="name"/> from a passwd file; null when the file or the entry is missing.</summary>
    public static ImageUser? Read(string passwdPath, string name)
    {
        if (!File.Exists(passwdPath))
            return null;

        foreach (string line in File.ReadLines(passwdPath))
        {
            string[] fields = line.Split(':');
            if (fields.Length >= 4 && fields[0] == name && int.TryParse(fields[2], out int uid) && int.TryParse(fields[3], out int gid))
                return new ImageUser(uid, gid);
        }

        return null;
    }
}
