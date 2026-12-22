using Marshal.Abstractions;
using Marshal.Abstractions.Setup;
using Marshal.Api.Cli.Setup;

namespace Marshal.Api.Tests.Cli.Setup;

[System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
public sealed class FileSetupWriterTests : IDisposable
{
    private const UnixFileMode Private = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private readonly string _root = Directory.CreateTempSubdirectory("marshal-init-").FullName;
    private readonly List<(string Path, int Uid, int Gid)> _owners = [];

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private FileSetupWriter Writer(int? hostUid = 1000, bool chownWorks = true, int? hostGid = null) =>
        new(_root, hostUid, new ImageUser(1654, 1654), (path, uid, gid) =>
        {
            _owners.Add((Path.GetRelativePath(_root, path), uid, gid));
            return chownWorks;
        }, hostGid);

    [Fact]
    public void Write_CreatesFoldersAndSetsTheMode()
    {
        Result<IReadOnlyList<string>> result = Writer().Write(new SetupFile("secrets/ha_token", "tok", SetupFileOwner.Application, Private), overwrite: false);

        Assert.True(result.IsSuccess);
        string path = Path.Combine(_root, "secrets", "ha_token");
        Assert.Equal("tok", File.ReadAllText(path));
        Assert.Equal(Private, File.GetUnixFileMode(path));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(Path.Combine(_root, "secrets")));
    }

    [Fact]
    public void Write_SecretsBelongToTheImageUser_AndOtherFilesToTheOperator()
    {
        FileSetupWriter writer = Writer();

        writer.Write(new SetupFile("secrets/ha_token", "tok", SetupFileOwner.Application, Private), overwrite: false);
        writer.Write(new SetupFile("config/marshal.yaml", "x", SetupFileOwner.Operator, UnixFileMode.UserRead | UnixFileMode.UserWrite), overwrite: false);

        Assert.Contains(("secrets/ha_token", 1654, 1654), _owners);
        Assert.Contains(("config/marshal.yaml", 1000, 1000), _owners);
        Assert.Contains(("config", 1000, 1000), _owners);
    }

    private const UnixFileMode SharedFile = Private | UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.OtherRead;
    private const UnixFileMode SharedFolder = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupWrite
        | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute | UnixFileMode.SetGroup;

    [Fact]
    public void Write_SharedFiles_BelongToTheOperatorAndTheGroupOfTheImage_InFoldersWithGroupWriteAndSetgid()
    {
        FileSetupWriter writer = Writer();

        writer.Write(new SetupFile("config/marshal.yaml", "x", SetupFileOwner.Shared, SharedFile), overwrite: false);
        writer.Write(new SetupFile("config/mcp/ha.yaml", "y", SetupFileOwner.Shared, SharedFile), overwrite: false);

        Assert.Contains(("config/marshal.yaml", 1000, 1654), _owners);
        Assert.Contains(("config/mcp/ha.yaml", 1000, 1654), _owners);
        Assert.Contains(("config", 1000, 1654), _owners);
        Assert.Contains(("config/mcp", 1000, 1654), _owners);
        Assert.Equal(SharedFile, File.GetUnixFileMode(Path.Combine(_root, "config", "marshal.yaml")));
        Assert.Equal(SharedFolder, File.GetUnixFileMode(Path.Combine(_root, "config")));
        Assert.Equal(SharedFolder, File.GetUnixFileMode(Path.Combine(_root, "config", "mcp")));
    }

    [Fact]
    public void Write_SharedFiles_WithAHostGid_BelongToTheGroupOfTheHostUser()
    {
        FileSetupWriter writer = Writer(hostGid: 1001);

        Result<IReadOnlyList<string>> result = writer.Write(new SetupFile("config/mcp/ha.yaml", "y", SetupFileOwner.Shared, SharedFile), overwrite: false);

        Assert.Contains(("config/mcp/ha.yaml", 1000, 1001), _owners);
        Assert.Contains(("config", 1000, 1001), _owners);
        Assert.Contains(("config/mcp", 1000, 1001), _owners);
        Assert.DoesNotContain(_owners, owner => owner.Gid == 1654);
        Assert.Equal(SharedFolder, File.GetUnixFileMode(Path.Combine(_root, "config", "mcp")));
        Assert.Empty(result.Value);
    }

    [Fact]
    public void Write_SharedWhenTheHostGroupCannotBeSet_SaysWhichCommandToRun()
    {
        Result<IReadOnlyList<string>> result = Writer(hostGid: 1001, chownWorks: false).Write(new SetupFile("config/marshal.yaml", "x", SetupFileOwner.Shared, SharedFile), overwrite: false);

        Assert.Contains(result.Value, note => note.Contains("sudo chown 1000:1001", StringComparison.Ordinal));
    }

    [Fact]
    public void Write_SharedFile_InAnExistingFolder_OpensTheFolderToo()
    {
        Directory.CreateDirectory(Path.Combine(_root, "config"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        File.SetUnixFileMode(Path.Combine(_root, "config"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        Writer().Write(new SetupFile("config/marshal.yaml", "x", SetupFileOwner.Shared, SharedFile), overwrite: false);

        Assert.Equal(SharedFolder, File.GetUnixFileMode(Path.Combine(_root, "config")));
        Assert.Contains(("config", 1000, 1654), _owners);
    }

    [Fact]
    public void Write_OperatorFiles_StayInPrivateGroupFolders()
    {
        Writer().Write(new SetupFile("config/marshal.yaml", "x", SetupFileOwner.Operator, UnixFileMode.UserRead | UnixFileMode.UserWrite), overwrite: false);

        UnixFileMode folder = File.GetUnixFileMode(Path.Combine(_root, "config"));
        Assert.Equal(UnixFileMode.None, folder & (UnixFileMode.GroupWrite | UnixFileMode.SetGroup));
    }

    [Fact]
    public void Write_SharedWithoutHostUid_OnlyChangesTheGroup()
    {
        Writer(hostUid: null).Write(new SetupFile("config/marshal.yaml", "x", SetupFileOwner.Shared, SharedFile), overwrite: false);

        Assert.Contains(("config/marshal.yaml", SystemOwnership.KeepOwner, 1654), _owners);
    }

    [Fact]
    public void Write_SharedWhenTheGroupCannotBeSet_SaysWhichCommandToRun()
    {
        Result<IReadOnlyList<string>> result = Writer(hostUid: null, chownWorks: false).Write(new SetupFile("config/marshal.yaml", "x", SetupFileOwner.Shared, SharedFile), overwrite: false);

        Assert.Contains(result.Value, note => note.Contains("sudo chown :1654", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(1000, 1654, "1000:1654")]
    [InlineData(1000, -1, "1000")]
    [InlineData(-1, 1654, ":1654")]
    public void Chown_SpecKeepsWhatIsNotGiven(int uid, int gid, string expected)
    {
        Assert.Equal(expected, SystemOwnership.Spec(uid, gid));
    }

    [Fact]
    public void Write_WithoutHostUid_LeavesOperatorFilesWithTheCaller()
    {
        Writer(hostUid: null).Write(new SetupFile("compose.yaml", "x", SetupFileOwner.Operator, UnixFileMode.UserRead), overwrite: false);

        Assert.Empty(_owners);
    }

    [Fact]
    public void Write_WhenTheOwnerCannotBeSet_SaysWhichCommandToRun()
    {
        Result<IReadOnlyList<string>> result = Writer(chownWorks: false).Write(new SetupFile("secrets/ha_token", "tok", SetupFileOwner.Application, Private), overwrite: false);

        Assert.True(result.IsSuccess);
        Assert.Contains(result.Value, note => note.Contains("sudo chown 1654:1654", StringComparison.Ordinal) && note.Contains("secrets/ha_token", StringComparison.Ordinal));
        Assert.Equal("tok", File.ReadAllText(Path.Combine(_root, "secrets", "ha_token")));
    }

    [Fact]
    public void Write_ExistingFile_IsKeptUnlessOverwriting()
    {
        FileSetupWriter writer = Writer();
        writer.Write(new SetupFile("compose.yaml", "old", SetupFileOwner.Operator, UnixFileMode.UserRead | UnixFileMode.UserWrite), overwrite: false);

        Result<IReadOnlyList<string>> refused = writer.Write(new SetupFile("compose.yaml", "new", SetupFileOwner.Operator, UnixFileMode.UserRead | UnixFileMode.UserWrite), overwrite: false);
        Assert.True(refused.IsFailure);
        Assert.Equal("setup.exists", refused.Error.Code);
        Assert.Equal("old", File.ReadAllText(Path.Combine(_root, "compose.yaml")));

        writer.Write(new SetupFile("compose.yaml", "new", SetupFileOwner.Operator, UnixFileMode.UserRead | UnixFileMode.UserWrite), overwrite: true);
        Assert.Equal("new", File.ReadAllText(Path.Combine(_root, "compose.yaml")));
        Assert.True(writer.Exists("compose.yaml"));
    }

    [Fact]
    public void Write_PathOutsideTheFolder_IsRefused()
    {
        Result<IReadOnlyList<string>> result = Writer().Write(new SetupFile("../escape", "x", SetupFileOwner.Operator, UnixFileMode.UserRead), overwrite: true);

        Assert.True(result.IsFailure);
        Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(_root)!, "escape")));
    }

    [Fact]
    public void Write_OverwritingASecret_NeverLeavesItReadable()
    {
        FileSetupWriter writer = Writer();
        string path = Path.Combine(_root, "secrets", "ha_token");
        writer.Write(new SetupFile("secrets/ha_token", "old", SetupFileOwner.Application, Private), overwrite: false);

        writer.Write(new SetupFile("secrets/ha_token", "new", SetupFileOwner.Application, Private), overwrite: true);

        Assert.Equal("new", File.ReadAllText(path));
        Assert.Equal(Private, File.GetUnixFileMode(path));
    }

    [Fact]
    public void ImageUser_IsReadFromThePasswdFile()
    {
        string passwd = Path.Combine(_root, "passwd");
        File.WriteAllText(passwd, "root:x:0:0:root:/root:/bin/bash\napp:x:1654:1655::/home/app:/bin/sh\n");

        Assert.Equal(new ImageUser(1654, 1655), ImageUser.Read(passwd, "app"));
        Assert.Null(ImageUser.Read(passwd, "nobody"));
        Assert.Null(ImageUser.Read(Path.Combine(_root, "missing"), "app"));
    }
}
