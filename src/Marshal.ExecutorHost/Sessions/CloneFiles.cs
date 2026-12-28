using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;

namespace Marshal.ExecutorHost.Sessions;

/// <summary>The files a sandbox left in a clone, which may be of any type and mode.</summary>
internal static class CloneFiles
{
    /// <summary>
    /// Gives the owner full access to every folder of the clone again, so the host can read and remove it. Links are never
    /// followed.
    /// </summary>
    public static void Unlock(string clone)
    {
        if (OperatingSystem.IsWindows())
            return;

        var pending = new Stack<DirectoryInfo>([new DirectoryInfo(clone)]);
        while (pending.TryPop(out DirectoryInfo? directory))
        {
            try
            {
                directory.UnixFileMode |= UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
                foreach (DirectoryInfo child in directory.EnumerateDirectories())
                {
                    if (child.LinkTarget is null)
                        pending.Push(child);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Another user's folder: reading or removing it fails later and is reported there.
            }
        }
    }

    /// <summary>
    /// False for links, folders, named pipes, sockets and devices. .NET reports the last three as ordinary files, and opening
    /// a named pipe blocks for good.
    /// </summary>
    public static bool IsRegularFile(string path)
    {
        if (!OperatingSystem.IsLinux())
            return true;

        // struct statx is the same on every architecture: 256 bytes with the 16 bit mode at offset 28.
        const int CurrentDirectory = -100, NoFollow = 0x100;
        const uint TypeOnly = 1;
        const int TypeMask = 0xF000, Regular = 0x8000;
        byte[] status = new byte[256];
        return Statx(CurrentDirectory, Encoding.UTF8.GetBytes(path + '\0'), NoFollow, TypeOnly, status) == 0
            && (BinaryPrimitives.ReadUInt16LittleEndian(status.AsSpan(28)) & TypeMask) == Regular;
    }

    [DllImport("libc", EntryPoint = "statx")]
    private static extern int Statx(int directory, byte[] path, int flags, uint mask, byte[] status);
}
