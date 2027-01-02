using Woodpile.Git.Model;
using Woodpile.Git.Ops;

namespace Woodpile.Tests.Git.Ops;

public sealed class SnapshotOpsTests
{
    private static readonly DateTimeOffset Now = new(2027, 1, 10, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void SelectOld_CountsOnlyAutomaticSnapshotsOfTheSameBranch()
    {
        var snapshots = new[]
        {
            Snapshot("a1", 1), Snapshot("m1", 2, SnapshotKind.Manual), Snapshot("a2", 3), Snapshot("s1", 4, SnapshotKind.Safety),
            Snapshot("b1", 5, branch: "other"), Snapshot("a3", 6), Snapshot("m2", 7, SnapshotKind.Manual),
        };

        Assert.Equal(["a3"], SnapshotOps.SelectOld(snapshots, 7, 2, Now).Select(snapshot => snapshot.Sha));
    }

    [Fact]
    public void SelectOld_RemovesEachKindAfterTheDaysButKeepsTheNewest()
    {
        var snapshots = new[]
        {
            Snapshot("newest", 24 * 30), Snapshot("auto", 24 * 31), Snapshot("manual", 24 * 32, SnapshotKind.Manual),
        };

        Assert.Equal(["auto", "manual"], SnapshotOps.SelectOld(snapshots, 7, 20, Now).Select(snapshot => snapshot.Sha));
        Assert.Empty(SnapshotOps.SelectOld([], 7, 20, Now));
    }

    [Fact]
    public void Message_KeepsPathsWithSpacesCyrillicAndLineBreaks()
    {
        string[] skipped = ["big file.bin", "папка/файл.bin", "a%0Ab\nc\r"];
        var message = new SnapshotMessage("feature/имя", SnapshotKind.Safety, 3, skipped, ["x y.txt"]);

        var parsed = SnapshotMessage.Parse(message.Format());

        Assert.StartsWith("woodpile snapshot of feature/имя\n\n", message.Format());
        Assert.Equal((message.Branch, message.Kind, message.FileCount), (parsed.Branch, parsed.Kind, parsed.FileCount));
        Assert.Equal(skipped, parsed.SkippedFiles);
        Assert.Equal(["x y.txt"], parsed.ExtraFiles);
    }

    [Fact]
    public void ParseList_PutsTheLastSnapshotOfOneSecondFirst()
    {
        static string Entry(string name, string sha) =>
            $"{SnapshotOps.SnapshotPrefix}{name}\0{sha}\0tree\0" + "1800000000\0woodpile snapshot of main\n\nKind: Auto\nFiles: 2\nSkipped: b.bin\n\0\n";

        var snapshots = SnapshotOps.ParseList(
            Entry("20270110-120000-500", "one") + Entry("20270110-120000-500-10", "ten") + Entry("20270110-120000-500-2", "two")
            + Entry("20270110-120000-700", "last") + Entry("20270110-120000-100-2", "first"));

        Assert.Equal(["last", "ten", "two", "one", "first"], snapshots.Select(snapshot => snapshot.Sha));
        Assert.Equal(("main", SnapshotKind.Auto, 2), (snapshots[0].Branch, snapshots[0].Kind, snapshots[0].FileCount));
        Assert.Equal(["b.bin"], snapshots[0].SkippedFiles);
        Assert.Empty(SnapshotOps.ParseList(string.Empty));
    }

    [Fact]
    public void Status_ReadsEachKindOfEntry()
    {
        const string sha = "1111111111111111111111111111111111111111";
        var status = SnapshotStatus.Parse(string.Join('\0',
            $"1 .M N... 100644 100644 100644 {sha} {sha} a b.txt",
            $"1 .D N... 100644 100644 000000 {sha} {sha} gone.txt",
            $"1 .M S.M. 160000 160000 160000 {sha} {sha} sub",
            $"2 R. N... 100644 100644 100644 {sha} {sha} R100 new name.txt",
            "old name.txt",
            $"u UU N... 100644 100644 100644 100644 {sha} {sha} {sha} конфликт.txt",
            "? new folder/file.txt",
            "? nested/",
            string.Empty));

        Assert.Equal(["a b.txt", "gone.txt", "new name.txt", "конфликт.txt", "new folder/file.txt"], status.Changed);
        Assert.Equal(["конфликт.txt"], status.Unmerged);
        Assert.Equal(["gone.txt"], status.DeletedInWorktree);
        Assert.Empty(SnapshotStatus.Parse(string.Empty).Changed);
    }

    [Fact]
    public void DeleteStaleTempFiles_TouchesOnlyItsOwnOldFiles()
    {
        var folder = Directory.CreateTempSubdirectory("woodpile-snapshot-temp-").FullName;
        try
        {
            string[] old = ["woodpile-snapshot-1.index", "woodpile-snapshot-1.index.lock", "index.lock", "woodpile-backup-1.index", "woodpile-snapshot-note.txt"];
            foreach (var name in old)
            {
                File.WriteAllText(Path.Combine(folder, name), name);
                File.SetLastWriteTimeUtc(Path.Combine(folder, name), DateTime.UtcNow.AddDays(-2));
            }

            File.WriteAllText(Path.Combine(folder, "woodpile-snapshot-2.index"), "new");

            SnapshotOps.DeleteStaleTempFiles(folder, DateTime.UtcNow);

            Assert.Equal(
                ["index.lock", "woodpile-backup-1.index", "woodpile-snapshot-2.index", "woodpile-snapshot-note.txt"],
                Directory.GetFiles(folder).Select(path => Path.GetFileName(path)).Order(StringComparer.Ordinal));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static WorktreeSnapshot Snapshot(string sha, int hoursAgo, SnapshotKind kind = SnapshotKind.Auto, string branch = "main") =>
        new(SnapshotOps.SnapshotPrefix + sha, sha, "tree", Now.AddHours(-hoursAgo), branch, kind, 1, []);
}
