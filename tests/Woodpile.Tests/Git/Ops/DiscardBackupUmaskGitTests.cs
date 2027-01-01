using Woodpile.Git.Ops;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[CollectionDefinition(nameof(DiscardBackupUmaskGitTests), DisableParallelization = true)]
[Collection(nameof(DiscardBackupUmaskGitTests))]
[Trait("Category", "Integration")]
public sealed class DiscardBackupUmaskGitTests
{
    private const uint Mask022 = 0x12;
    private const uint Mask077 = 0x3F;

    [Fact]
    public async Task RestoreDiscardBackup_NewFiles_HonorUmask()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using var repo = NewRepo();
        repo.WriteFile("plain.txt", "base\n");
        repo.WriteFile("script.sh", "base\n");
        repo.Commit("base");
        repo.WriteFile("plain.txt", "edited\n");
        repo.WriteFile("script.sh", "edited\n");
        var script = Path.Combine(repo.RepoPath, "script.sh");
        File.SetUnixFileMode(
            script,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var operations = new RewriteOps(repo.Runner);
        var backup = await operations.CreateDiscardBackupAsync(repo.RepoPath, ["plain.txt", "script.sh"], cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(backup);
        var plain = Path.Combine(repo.RepoPath, "plain.txt");
        File.Delete(plain);
        File.Delete(script);

        var previous = umask(Mask077);
        try
        {
            await operations.RestoreDiscardBackupAsync(repo.RepoPath, backup.RefName, TestContext.Current.CancellationToken);
        }
        finally
        {
            _ = umask(previous);
        }

        Assert.Equal("edited\n", File.ReadAllText(plain));
        Assert.Equal("edited\n", File.ReadAllText(script));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(plain));
        Assert.Equal(
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute,
            File.GetUnixFileMode(script));
    }

    [Fact]
    public async Task RestoreDiscardBackup_Existing0600File_StaysRestrictiveUnderPermissiveUmask()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using var repo = NewRepo();
        repo.WriteFile("plain.txt", "base\n");
        repo.Commit("base");
        repo.WriteFile("plain.txt", "edited\n");
        var operations = new RewriteOps(repo.Runner);
        var backup = await operations.CreateDiscardBackupAsync(repo.RepoPath, ["plain.txt"], cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(backup);
        var plain = Path.Combine(repo.RepoPath, "plain.txt");
        File.WriteAllText(plain, "current\n");
        File.SetUnixFileMode(plain, UnixFileMode.UserRead | UnixFileMode.UserWrite);

        var previous = umask(Mask022);
        try
        {
            await operations.RestoreDiscardBackupAsync(repo.RepoPath, backup.RefName, TestContext.Current.CancellationToken);
        }
        finally
        {
            _ = umask(previous);
        }

        Assert.Equal("edited\n", File.ReadAllText(plain));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(plain));
        Assert.Empty(Directory.EnumerateFileSystemEntries(repo.RepoPath, ".woodpile-restore-*", SearchOption.AllDirectories));
        Assert.Equal(2, (await operations.ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken)).Count);
    }

    [Fact]
    public async Task RestoreDiscardBackup_WhenRestrictingNewTempFails_WritesNothing()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using var repo = NewRepo();
        repo.WriteFile("plain.txt", "base\n");
        repo.Commit("base");
        repo.WriteFile("plain.txt", "edited\n");
        var operations = new RewriteOps(repo.Runner);
        var backup = await operations.CreateDiscardBackupAsync(repo.RepoPath, ["plain.txt"], cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(backup);
        var plain = Path.Combine(repo.RepoPath, "plain.txt");
        File.Delete(plain);

        var previous = umask(Mask022);
        try
        {
            operations.BeforeRestoreUnixModeSetForTests = _ => throw new IOException("Mode failed.");
            var error = await Assert.ThrowsAsync<InvalidOperationException>(
                () => operations.RestoreDiscardBackupAsync(repo.RepoPath, backup.RefName, TestContext.Current.CancellationToken));

            Assert.Contains("The restore is not complete.", error.Message);
        }
        finally
        {
            _ = umask(previous);
        }

        Assert.False(File.Exists(plain));
        Assert.Empty(Directory.EnumerateFileSystemEntries(repo.RepoPath, ".woodpile-restore-*", SearchOption.AllDirectories));
        Assert.Single(await operations.ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RestoreDiscardBackup_WhenFinalUnixModeFails_KeepsDestination()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using var repo = NewRepo();
        repo.WriteFile("plain.txt", "base\n");
        repo.Commit("base");
        repo.WriteFile("plain.txt", "edited\n");
        var operations = new RewriteOps(repo.Runner);
        var backup = await operations.CreateDiscardBackupAsync(repo.RepoPath, ["plain.txt"], cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(backup);
        var plain = Path.Combine(repo.RepoPath, "plain.txt");
        File.WriteAllText(plain, "current\n");
        var permissive = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead;
        File.SetUnixFileMode(plain, permissive);

        var previous = umask(Mask022);
        try
        {
            operations.BeforeRestoreUnixModeSetForTests = _ => throw new IOException("Mode failed.");
            var error = await Assert.ThrowsAsync<InvalidOperationException>(
                () => operations.RestoreDiscardBackupAsync(repo.RepoPath, backup.RefName, TestContext.Current.CancellationToken));

            Assert.Contains("The restore is not complete.", error.Message);
            Assert.Contains("backup refs/woodpile/backup/discard/", error.Message);
        }
        finally
        {
            _ = umask(previous);
        }

        Assert.Equal("current\n", File.ReadAllText(plain));
        Assert.Equal(permissive, File.GetUnixFileMode(plain));
        Assert.Empty(Directory.EnumerateFileSystemEntries(repo.RepoPath, ".woodpile-restore-*", SearchOption.AllDirectories));
        Assert.Equal(2, (await operations.ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken)).Count);
    }

    [Fact]
    public async Task RestoreDiscardBackup_WhenReadingExistingModeFails_KeepsDestination()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using var repo = NewRepo();
        repo.WriteFile("plain.txt", "base\n");
        repo.Commit("base");
        repo.WriteFile("plain.txt", "edited\n");
        var operations = new RewriteOps(repo.Runner);
        var backup = await operations.CreateDiscardBackupAsync(repo.RepoPath, ["plain.txt"], cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(backup);
        var plain = Path.Combine(repo.RepoPath, "plain.txt");
        File.WriteAllText(plain, "current\n");
        File.SetUnixFileMode(plain, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        operations.ReadRestoreUnixModeForTests = _ => throw new IOException("Read mode failed.");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => operations.RestoreDiscardBackupAsync(repo.RepoPath, backup.RefName, TestContext.Current.CancellationToken));

        Assert.Contains("The restore is not complete.", error.Message);
        Assert.Contains("backup refs/woodpile/backup/discard/", error.Message);
        Assert.Equal("current\n", File.ReadAllText(plain));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(plain));
        Assert.Empty(Directory.EnumerateFileSystemEntries(repo.RepoPath, ".woodpile-restore-*", SearchOption.AllDirectories));
        Assert.Equal(2, (await operations.ListBackupsAsync(repo.RepoPath, TestContext.Current.CancellationToken)).Count);
    }

    [System.Runtime.InteropServices.DllImport("libc")]
    private static extern uint umask(uint mask);

    private static TempRepo NewRepo()
    {
        var repo = new TempRepo();
        repo.Run("config", "core.autocrlf", "false");
        return repo;
    }
}
