using System.ComponentModel;
using System.Diagnostics;

namespace Marshal.Api.Cli.Setup;

/// <summary>Sets the owner of a file with the system's <c>chown</c> (in the image through coreutils); false without the privilege.</summary>
internal static class SystemOwnership
{
    /// <summary>As the group of <see cref="TryChown"/>: leave the group as it is.</summary>
    public const int KeepGroup = -1;

    /// <summary>As the user of <see cref="TryChown"/>: leave the owner as it is.</summary>
    public const int KeepOwner = -1;

    /// <summary>The argument of <c>chown</c> for an owner and a group, either of which can be kept (<c>1000</c>, <c>:1654</c>, <c>1000:1654</c>).</summary>
    public static string Spec(int uid, int gid) =>
        uid < 0 ? $":{gid}" : gid < 0 ? $"{uid}" : $"{uid}:{gid}";

    public static bool TryChown(string path, int uid, int gid)
    {
        var start = new ProcessStartInfo("chown") { RedirectStandardError = true, RedirectStandardOutput = true };
        start.ArgumentList.Add(Spec(uid, gid));
        start.ArgumentList.Add("--");
        start.ArgumentList.Add(path);
        try
        {
            using Process process = Process.Start(start)!;
            process.WaitForExit();
            return process.ExitCode == 0;
        }
        catch (Win32Exception)
        {
            return false;
        }
    }
}
