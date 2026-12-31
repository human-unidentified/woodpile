using System.Diagnostics;
using System.Globalization;
using System.Text;
using Woodpile.Git.Model;
using Woodpile.Git.Parsing;
using Woodpile.Git.Ops;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;
using Xunit.Abstractions;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class LastModifiedGitTests(ITestOutputHelper output)
{
    [NeedsFact(MachineAbility.GitLastModified)]
    public async Task RootAndFolderPathspecsReturnDirectChildrenLiterally()
    {
        using var repo = new TempRepo();
        var blob = (await repo.Runner.RunAsync(repo.RepoPath, ["hash-object", "-w", "--stdin"])).StandardOutput.Trim();
        var rootName = OperatingSystem.IsWindows() ? "[root].txt" : "[root]*?.txt";
        var folderName = OperatingSystem.IsWindows() ? "folder[1]" : "folder[1]*?";
        var rootFiles = new List<string> { rootName, "Кириллица.txt", "Case.txt", "case.txt" };
        if (!OperatingSystem.IsWindows())
        {
            rootFiles.Add("tab\tand\nline.txt");
        }

        foreach (var path in rootFiles.Concat([$"{folderName}/one.txt", $"{folderName}/nested/two.txt", "folder1x/other.txt"]))
        {
            await repo.Runner.RunAsync(repo.RepoPath, ["update-index", "--add", "--cacheinfo", $"100644,{blob},{path}"]);
        }

        await repo.Runner.RunAsync(repo.RepoPath, ["commit", "--quiet", "-m", "Initial"]);
        var sha = (await repo.Runner.RunAsync(repo.RepoPath, ["rev-parse", "HEAD"])).StandardOutput.Trim();
        var options = new GitOptions { BackgroundRead = true };
        var root = await repo.Runner.RunAsync(repo.RepoPath, ["last-modified", "-z", "--max-depth=1", sha, "--", "."], options);
        var folder = await repo.Runner.RunAsync(repo.RepoPath, ["last-modified", "-z", "--max-depth=1", sha, "--", $"{folderName}/"], options);

        var rootEntries = LastModifiedParser.Parse(root.StandardOutput);
        var folderEntries = LastModifiedParser.Parse(folder.StandardOutput);
        Assert.Equal(rootFiles.Count + 2, rootEntries.Count);
        Assert.All(rootFiles, path => Assert.Equal(sha, rootEntries[path]));
        Assert.Equal(sha, rootEntries[folderName]);
        Assert.Equal(sha, rootEntries["folder1x"]);
        Assert.Equal(2, folderEntries.Count);
        Assert.Equal(sha, folderEntries[$"{folderName}/one.txt"]);
        Assert.Equal(sha, folderEntries[$"{folderName}/nested"]);

        var ops = new LastModifiedOps(repo.Runner);
        var changes = await ops.ReadAsync(repo.RepoPath, sha, string.Empty);
        Assert.Equal(rootEntries.Keys.Order(), changes.Keys.Order());
        Assert.All(changes.Values, change =>
        {
            Assert.Equal(sha, change.Oid);
            Assert.Equal("Initial", change.Subject);
            Assert.NotEqual(default, change.AuthorDate);
        });
        var folderChanges = await ops.ReadAsync(repo.RepoPath, sha, folderName);
        Assert.Equal(folderEntries.Keys.Order(), folderChanges.Keys.Order());
    }

    [NeedsFact(MachineAbility.GitLastModified)]
    public async Task Sha256RepositoryReturnsFullCommitIdsAndUnicodePaths()
    {
        using var repo = new TempRepo();
        var path = Path.Combine(repo.RepoPath, "sha256");
        Directory.CreateDirectory(path);
        await repo.Runner.RunAsync(path, ["init", "--quiet", "-b", "main", "--object-format=sha256"]);
        var blob = (await repo.Runner.RunAsync(path, ["hash-object", "-w", "--stdin"])).StandardOutput.Trim();
        await repo.Runner.RunAsync(path, ["update-index", "--add", "--cacheinfo", $"100644,{blob},Кириллица.txt"]);
        await repo.Runner.RunAsync(path,
            ["-c", "user.name=Test", "-c", "user.email=test@example.com", "commit", "--quiet", "-m", "First"]);
        var sha = (await repo.Runner.RunAsync(path, ["rev-parse", "HEAD"])).StandardOutput.Trim();
        var changes = await new LastModifiedOps(repo.Runner).ReadAsync(path, sha, string.Empty);
        Assert.Equal(64, sha.Length);
        Assert.Equal(sha, changes["Кириллица.txt"].Oid);
    }

    [NeedsFact(MachineAbility.GitLastModified)]
    public async Task TreeObjectsPreserveTabsNewlinesAndWildcardsWithoutCheckout()
    {
        using var repo = new TempRepo();
        var blob = (await repo.Runner.RunAsync(repo.RepoPath, ["hash-object", "-w", "--stdin"])).StandardOutput.Trim();
        var names = new[] { "tab\tline\nname", "Кириллица", "[brackets]*?", "Case", "case" };
        var input = string.Concat(names.Select(name => $"100644 blob {blob}\t{name}\0"));
        var tree = (await repo.Runner.RunAsync(repo.RepoPath, ["mktree", "-z"], new GitOptions { StandardInput = input }))
            .StandardOutput.Trim();
        var commit = (await repo.Runner.RunAsync(repo.RepoPath, ["commit-tree", tree, "-m", "First"])).StandardOutput.Trim();
        var changes = await new LastModifiedOps(repo.Runner).ReadAsync(repo.RepoPath, commit, string.Empty);
        Assert.Equal(names.Length, changes.Count);
        Assert.All(names, name => Assert.Equal(commit, changes[name].Oid));
    }

    [NeedsFact(MachineAbility.GitLastModified)]
    public async Task LargeFolderUsesOneFolderPassAndOneSharedMetadataBatch()
    {
        using var repo = new TempRepo();
        for (var i = 0; i < 1024; i++)
        {
            repo.WriteFile($"large/file-{i:D4}.txt", "data");
        }
        repo.Commit("Shared commit");
        var sha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        var log = new MemoryCommandLog();
        var runner = new GitRunner(repo.Runner.ExecutablePath, log);
        var before = GC.GetTotalAllocatedBytes(precise: true);
        var watch = Stopwatch.StartNew();
        var changes = await new LastModifiedOps(runner).ReadAsync(repo.RepoPath, sha, "large");
        watch.Stop();
        var allocated = GC.GetTotalAllocatedBytes(precise: true) - before;
        output.WriteLine($"1024 entries: {watch.Elapsed.TotalMilliseconds:F0} ms, {allocated} managed bytes allocated, {log.Entries.Count} git calls.");
        Assert.Equal(1024, changes.Count);
        Assert.Equal(2, log.Entries.Count);
        Assert.Single(log.Entries, entry => entry.Arguments.Contains("last-modified"));
        Assert.Single(log.Entries, entry => entry.Arguments.Contains("log"));
    }

    [NeedsFact(MachineAbility.GitLastModified)]
    public async Task DistinctCommitsReturnTheirSubjectsAndAuthorDates()
    {
        using var repo = new TempRepo();
        repo.WriteFile("folder/first.txt", "a");
        repo.WriteFile("folder/shared.txt", "b");
        repo.Commit("First subject");
        var first = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        var firstDate = DateOnly.FromDateTime(DateTimeOffset.Parse(repo.Run("show", "-s", "--format=%aI", first).StandardOutput.Trim(), CultureInfo.InvariantCulture).DateTime);
        repo.WriteFile("folder/second.txt", "c");
        repo.Commit("Second subject");
        var second = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        var secondDate = DateOnly.FromDateTime(DateTimeOffset.Parse(repo.Run("show", "-s", "--format=%aI", second).StandardOutput.Trim(), CultureInfo.InvariantCulture).DateTime);
        var log = new MemoryCommandLog();
        var changes = await new LastModifiedOps(new GitRunner(repo.Runner.ExecutablePath, log))
            .ReadAsync(repo.RepoPath, second, "folder");
        Assert.Equal(new LastChange(first, firstDate, "First subject"), changes["folder/first.txt"]);
        Assert.Equal(changes["folder/first.txt"], changes["folder/shared.txt"]);
        Assert.Equal(new LastChange(second, secondDate, "Second subject"), changes["folder/second.txt"]);
        Assert.Equal(2, log.Entries.Count);
    }

    [NeedsFact(MachineAbility.GitLastModified)]
    public async Task MetadataIgnoresHostileLogEncodingAndSignatureConfig()
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Commit("Тема");
        var sha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        repo.Run("config", "i18n.logOutputEncoding", "UTF-16LE");
        repo.Run("config", "log.showSignature", "true");
        var log = new MemoryCommandLog();
        var changes = await new LastModifiedOps(new GitRunner(repo.Runner.ExecutablePath, log))
            .ReadAsync(repo.RepoPath, sha, string.Empty);
        Assert.Equal("Тема", changes["file.txt"].Subject);
        var metadata = Assert.Single(log.Entries, entry => entry.Arguments.Contains("log"));
        Assert.Contains("--encoding=UTF-8", metadata.Arguments);
        Assert.Contains("--no-show-signature", metadata.Arguments);
    }

    [NeedsTheory(MachineAbility.GitLastModified)]
    [InlineData("+1500")]
    [InlineData("+0530")]
    [InlineData("-1200")]
    public async Task AuthorCalendarDatePreservesGitOffsets(string offset)
    {
        using var repo = new TempRepo();
        repo.WriteFile("file.txt", "content");
        repo.Run("add", "-A");
        await repo.Runner.RunAsync(repo.RepoPath, ["commit", "--quiet", "-m", "Dated"],
            new GitOptions
            {
                AdditionalEnvironment = new Dictionary<string, string>
                {
                    ["GIT_AUTHOR_DATE"] = $"2024-01-02T00:30:00 {offset}",
                },
            });
        var sha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        var changes = await new LastModifiedOps(repo.Runner).ReadAsync(repo.RepoPath, sha, string.Empty);
        Assert.Equal("2024-01-02", changes["file.txt"].AuthorDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
    }

    [NeedsFact(MachineAbility.GitLastModified)]
    public async Task ManyDistinctCommitsUseBoundedMetadataBatches()
    {
        using var repo = new TempRepo();
        var input = new StringBuilder();
        for (var i = 1; i <= 130; i++)
        {
            input.Append("commit refs/heads/main\n")
                .Append(CultureInfo.InvariantCulture, $"mark :{i}\n")
                .Append(CultureInfo.InvariantCulture, $"committer Test <test@example.com> {1700000000 + i} +0000\n")
                .Append("data 6\nCommit\n");
            if (i > 1)
            {
                input.Append(CultureInfo.InvariantCulture, $"from :{i - 1}\n");
            }

            input.Append(CultureInfo.InvariantCulture, $"M 100644 inline folder/file-{i:D3}.txt\n")
                .Append("data 1\nx\n\n");
        }

        await repo.Runner.RunAsync(repo.RepoPath, ["fast-import", "--quiet"],
            new GitOptions { StandardInput = input.ToString() });
        var sha = repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        var log = new MemoryCommandLog();
        var changes = await new LastModifiedOps(new GitRunner(repo.Runner.ExecutablePath, log))
            .ReadAsync(repo.RepoPath, sha, "folder");
        Assert.Equal(130, changes.Count);
        Assert.Equal(130, changes.Values.Select(change => change.Oid).Distinct().Count());
        var metadata = log.Entries.Where(entry => entry.Arguments.Contains("log")).ToArray();
        Assert.Equal(2, metadata.Length);
        Assert.All(metadata, entry =>
            Assert.InRange(entry.Arguments.Count(argument => argument.Length is 40 or 64 && argument.All(char.IsAsciiHexDigit)), 1, 128));
        Assert.Equal(3, log.Entries.Count);
    }
}
