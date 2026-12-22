using System.ComponentModel;
using System.Diagnostics;

namespace Marshal.Api.Cli.Setup;

/// <summary>Sets the owner of a file with the system's <c>chown</c> (in the image through coreutils); false without the privilege.</summary>
internal static class SystemOwnership
{
    public static bool TryChown(string path, int uid, int gid)
    {
        var start = new ProcessStartInfo("chown") { RedirectStandardError = true, RedirectStandardOutput = true };
        start.ArgumentList.Add($"{uid}:{gid}");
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
