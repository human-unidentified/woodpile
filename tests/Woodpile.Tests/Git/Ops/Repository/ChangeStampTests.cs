using Woodpile.Git.Ops;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

public sealed class ChangeStampTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("woodpile-stamp-").FullName;

    public void Dispose() => TestDirectory.Delete(_folder);

    [Fact]
    public void OldFile_IsTheSame_UntilSizeTimeOrIndexChanges()
    {
        var file = WriteFile(DateTime.UtcNow.AddHours(-1));
        var stamp = Read(file);

        Assert.True(stamp.IsSameAs(Read(file)));
        Assert.False(stamp.IsSameAs(Read(file, version: "2")));

        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddHours(-2));
        Assert.False(stamp.IsSameAs(Read(file)));
    }

    // A second write in the same clock step gives the same size and time.
    [Fact]
    public void FileOfThisMoment_IsNeverTheSame()
    {
        var file = WriteFile(DateTime.UtcNow.AddMinutes(1));
        Assert.True(Read(file).IsSettled);

        var now = DateTime.UtcNow;
        File.SetLastWriteTimeUtc(file, now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond)));

        Assert.False(Read(file).IsSameAs(Read(file)));
    }

    [Fact]
    public void StagedChange_DoesNotLookAtTheDisk()
    {
        var file = WriteFile(DateTime.UtcNow.AddHours(-1));
        var stamp = ChangeStamp.Read(file, "1", isStaged: true, followsLink: false);
        File.Delete(file);

        Assert.True(stamp.IsSameAs(ChangeStamp.Read(file, "1", isStaged: true, followsLink: false)));
    }

    private static ChangeStamp Read(string file, string version = "1") =>
        ChangeStamp.Read(file, version, isStaged: false, followsLink: false);

    private string WriteFile(DateTime written)
    {
        var file = Path.Combine(_folder, "a.txt");
        File.WriteAllText(file, "text");
        File.SetLastWriteTimeUtc(file, written);
        return file;
    }
}
