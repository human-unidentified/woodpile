using System.Security.AccessControl;
using System.Security.Principal;
using Woodpile.App.ViewModels;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

public sealed class RestorePathRuleTests
{
    private static readonly string Root = Path.GetPathRoot(Path.GetTempPath())!;
    private static readonly string Mounts = Path.Combine(Root, "mnt");
    private static readonly string Volume = Path.Combine(Mounts, "disk");
    private static readonly string Repository = Path.Combine(Volume, "repo");

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ExistingFolder_IsNotDeleted(bool isWindows) =>
        Assert.False(RestorePathRule.IsDeleted(Repository, _ => FileAttributes.Directory, isWindows));

    [Fact]
    public void Windows_MissingFolderWithAnExistingRoot_IsDeleted() =>
        Assert.True(RestorePathRule.IsDeleted(Repository, Only(Root), isWindows: true));

    [Fact]
    public void Windows_MissingRoot_IsKept() =>
        Assert.False(RestorePathRule.IsDeleted(Repository, Only(), isWindows: true));

    [Theory]
    [InlineData("")]
    [InlineData("/")]
    public void Unix_MissingFolderWithAnExistingParent_IsDeleted(string ending) =>
        Assert.True(RestorePathRule.IsDeleted(Repository + ending, Only(Volume), isWindows: false));

    [Fact]
    public void Unix_MissingParent_IsKept() =>
        Assert.False(RestorePathRule.IsDeleted(Repository, Only(Root, Mounts), isWindows: false));

    [Theory]
    [InlineData(typeof(UnauthorizedAccessException))]
    [InlineData(typeof(IOException))]
    public void AnotherError_KeepsThePath(Type error)
    {
        FileAttributes Read(string path) =>
            path == Repository ? throw (Exception)Activator.CreateInstance(error)! : FileAttributes.Directory;

        Assert.False(RestorePathRule.IsDeleted(Repository, Read, isWindows: true));
        Assert.False(RestorePathRule.IsDeleted(Repository, Read, isWindows: false));
    }

    [Fact]
    public void DeniedFolder_IsKept()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var parent = Directory.CreateTempSubdirectory("woodpile-denied-");
        var folder = parent.CreateSubdirectory("repo");
        var user = WindowsIdentity.GetCurrent().User!;
        var denyList = new FileSystemAccessRule(user, FileSystemRights.ListDirectory, AccessControlType.Deny);
        var denyRead = new FileSystemAccessRule(user, FileSystemRights.ReadAttributes | FileSystemRights.ListDirectory, AccessControlType.Deny);
        try
        {
            Change(folder, security => security.AddAccessRule(denyRead));
            Change(parent, security => security.AddAccessRule(denyList));

            // A process with the backup privilege, for example one from an elevated Git Bash, reads past the rights.
            if (Directory.Exists(folder.FullName))
            {
                return;
            }

            Assert.False(RestorePathRule.IsDeleted(folder.FullName, File.GetAttributes, isWindows: true));
        }
        finally
        {
            Change(parent, security => security.RemoveAccessRule(denyList));
            Change(folder, security => security.RemoveAccessRule(denyRead));
            TestDirectory.Delete(parent.FullName);
        }

        static void Change(DirectoryInfo directory, Action<DirectorySecurity> change)
        {
            if (OperatingSystem.IsWindows())
            {
                var security = directory.GetAccessControl(AccessControlSections.Access);
                change(security);
                directory.SetAccessControl(security);
            }
        }
    }

    // A probe of a disk that has only these folders.
    private static Func<string, FileAttributes> Only(params string[] folders) =>
        path => folders.Contains(path) ? FileAttributes.Directory : throw new DirectoryNotFoundException();
}
