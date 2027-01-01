using Woodpile.Git.Model;
using Woodpile.Git.Parsing;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Parsing;

[Trait("Category", "Integration")]
public sealed class FileHistoryRenameTests
{
    [Fact]
    public async Task ReadFileHistoryAsync_RenameCommit_ParsesOldPathWithSpacesAndCyrillic()
    {
        using var repo = new TempRepo();
        repo.WriteFile("старый файл.txt", "one\ntwo\nthree\nfour\nfive\n");
        repo.Commit("Add old");
        repo.Run("mv", "старый файл.txt", "новый файл.txt");
        repo.WriteFile("новый файл.txt", "one\ntwo\nthree\nfour\nchanged\n");
        repo.Commit("Rename and edit");
        var parser = new LogParser(repo.Runner);

        var entries = new List<FileHistoryCommit>();
        await foreach (var entry in parser.ReadFileHistoryAsync(repo.RepoPath, "новый файл.txt", TestContext.Current.CancellationToken))
        {
            entries.Add(entry);
        }

        Assert.Equal(2, entries.Count);
        Assert.Equal("новый файл.txt", entries[0].Path);
        Assert.Equal("старый файл.txt", entries[0].OldPath);
        Assert.Equal("старый файл.txt", entries[1].Path);
        Assert.Null(entries[1].OldPath);
    }
}
