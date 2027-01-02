using System.Globalization;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;

namespace Woodpile.Tests.Git.Ops;

public sealed class RewriteBackupSelectionTests
{
    private static readonly DateTimeOffset Cutoff = DateTimeOffset.Parse("2026-12-01T00:00:00Z", CultureInfo.InvariantCulture);

    [Fact]
    public void SelectOldBackups_ReturnsOnlyBackupsBeforeCutoff()
    {
        var backups = new[]
        {
            Create("before", Cutoff.AddSeconds(-1)),
            Create("at", Cutoff),
            Create("after", Cutoff.AddSeconds(1)),
            Create("old", Cutoff.AddDays(-40)),
        };

        var old = RewriteOps.SelectOldBackups(backups, Cutoff);

        Assert.Equal(["before", "old"], old.Select(backup => backup.Subject));
    }

    [Fact]
    public void SelectOldBackups_EmptyInput_ReturnsEmpty()
    {
        Assert.Empty(RewriteOps.SelectOldBackups([], Cutoff));
    }

    private static RewriteBackup Create(string subject, DateTimeOffset createdAt) =>
        new($"refs/woodpile/backup/{subject}", "0123456789abcdef", createdAt, "main", subject);
}
