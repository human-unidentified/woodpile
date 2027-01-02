using System.Diagnostics;
using System.Runtime.InteropServices;
using Woodpile.App.ViewModels;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

public sealed class FileEntryClassifierTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("woodpile-classify-").FullName;

    public void Dispose() => TestDirectory.Delete(_root);

    [Fact]
    public void ClassifiesRegularFilesAndDirectories()
    {
        var file = Path.Combine(_root, "a.txt");
        File.WriteAllText(file, "one");
        var directory = Path.Combine(_root, "dir");
        Directory.CreateDirectory(directory);

        Assert.True(FileEntryClassifier.IsRegularFile(file));
        Assert.False(FileEntryClassifier.IsRegularFile(directory));
        Assert.False(FileEntryClassifier.IsRegularFile(Path.Combine(_root, "missing.txt")));
    }

    [NeedsTheory(MachineAbility.SymbolicLink)]
    [InlineData(true)]
    public void ClassifiesSymbolicLinksAsNotRegular(bool _)
    {
        var target = Path.Combine(_root, "target.txt");
        File.WriteAllText(target, "target");
        var link = Path.Combine(_root, "link.txt");
        File.CreateSymbolicLink(link, target);

        Assert.False(FileEntryClassifier.IsRegularFile(link));
    }

    [Fact]
    public void UnixSpecialFilesAreNotRegularFiles_AndDoNotBlockClassification()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var fifo = Path.Combine(_root, "pipe");
        Assert.Equal(0, MkFifo(fifo, 0x1A4));
        try
        {
            Assert.False(FileEntryClassifier.IsRegularFile(fifo));
            var check = RepositoryPathSafety.CheckWorkingFile(_root, "pipe");
            Assert.False(check.IsSafe);
            Assert.Equal(RepositoryPathSafety.NotRegularFileReason, check.Reason);
            Assert.Equal(RepositoryPathSafety.DestinationNotRegularReason, RepositoryPathSafety.CheckSaveTarget(fifo).Reason);
            var watch = Stopwatch.StartNew();
            Assert.True(ExecutableFileRule.IsPotentiallyExecutable(fifo));
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5));
        }
        finally
        {
            File.Delete(fifo);
        }
    }

    [DllImport("libc", EntryPoint = "mkfifo", SetLastError = true)]
    private static extern int MkFifo([MarshalAs(UnmanagedType.LPUTF8Str)] string path, uint mode);
}
