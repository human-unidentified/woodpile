using System.Diagnostics;
using System.Text.Json;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class WorktreeMetadataTests
{
    private const string Broken = "{ \"agent\": \"claude\", \"note\": ";

    private static TempRepo CreateRepo() =>
        SharedStart.Create(nameof(WorktreeMetadataTests), repo =>
        {
            repo.WriteFile("file.txt", "content");
            repo.Commit("Base commit");
        });

    private static string MetadataPath(TempRepo repo) => Path.Combine(repo.RepoPath, ".git", "woodpile.json");

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task ReadMetadataAsync_NoFileOrEmptyFile_ReturnsEmpty(string? content)
    {
        using var repo = CreateRepo();
        if (content is not null)
        {
            File.WriteAllText(MetadataPath(repo), content);
        }

        var metadata = await new WorktreeOps(repo.Runner).ReadMetadataAsync(repo.RepoPath, TestContext.Current.CancellationToken);

        Assert.Equal(string.Empty, metadata.Agent);
    }

    [Fact]
    public async Task UpdateStatusAsync_BrokenFile_ThrowsAndKeepsFile()
    {
        using var repo = CreateRepo();
        File.WriteAllText(MetadataPath(repo), Broken);

        var error = await Assert.ThrowsAsync<IOException>(() =>
            new WorktreeOps(repo.Runner).UpdateStatusAsync(repo.RepoPath, "running tests", TestContext.Current.CancellationToken));

        Assert.Contains("woodpile.json", error.Message);
        Assert.Equal(Broken, File.ReadAllText(MetadataPath(repo)));
    }

    [Fact]
    public async Task StatusCommand_BrokenFile_ExitsWithOneAndKeepsFile()
    {
        using var repo = CreateRepo();
        File.WriteAllText(MetadataPath(repo), Broken);
        var startInfo = new ProcessStartInfo(AppExecutableLocator.Locate())
        {
            WorkingDirectory = repo.RepoPath,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        startInfo.ArgumentList.Add("status");
        startInfo.ArgumentList.Add("running tests");

        using var process = Process.Start(startInfo)!;
        var error = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        await process.WaitForExitAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);

        Assert.Equal(1, process.ExitCode);
        Assert.Contains("woodpile.json", await error);
        Assert.Equal(Broken, File.ReadAllText(MetadataPath(repo)));
    }

    [Fact]
    public async Task UpdateMetadataAsync_StatusChangedMeanwhile_KeepsNewStatus()
    {
        using var repo = CreateRepo();
        var operations = new WorktreeOps(repo.Runner);
        await operations.WriteMetadataAsync(repo.RepoPath, new WorktreeMetadata { Agent = "claude", Status = "idle" }, TestContext.Current.CancellationToken);
        var opened = await operations.ReadMetadataAsync(repo.RepoPath, TestContext.Current.CancellationToken);
        var written = await operations.UpdateStatusAsync(repo.RepoPath, "running tests", TestContext.Current.CancellationToken);

        var saved = await operations.UpdateMetadataAsync(repo.RepoPath, opened, new WorktreeMetadata
        {
            Agent = "claude",
            Note = "Waiting for review",
            Status = "idle",
            StatusAt = opened.StatusAt,
        }, TestContext.Current.CancellationToken);

        var loaded = await operations.ReadMetadataAsync(repo.RepoPath, TestContext.Current.CancellationToken);
        Assert.Equal("running tests", loaded.Status);
        Assert.Equal(written.StatusAt, loaded.StatusAt);
        Assert.Equal("Waiting for review", loaded.Note);
        Assert.Equal("running tests", saved.Status);
    }

    [Fact]
    public async Task UpdateMetadataAsync_UnknownFields_AreKept()
    {
        using var repo = CreateRepo();
        File.WriteAllText(MetadataPath(repo), """{ "agent": "claude", "future": { "level": 1 }, "tags": ["a"] }""");
        var operations = new WorktreeOps(repo.Runner);
        var opened = await operations.ReadMetadataAsync(repo.RepoPath, TestContext.Current.CancellationToken);

        await operations.UpdateMetadataAsync(repo.RepoPath, opened, new WorktreeMetadata { Agent = "codex" }, TestContext.Current.CancellationToken);
        await operations.UpdateStatusAsync(repo.RepoPath, "running tests", TestContext.Current.CancellationToken);

        using var saved = JsonDocument.Parse(File.ReadAllText(MetadataPath(repo)));
        Assert.Equal("codex", saved.RootElement.GetProperty("agent").GetString());
        Assert.Equal(1, saved.RootElement.GetProperty("future").GetProperty("level").GetInt32());
        Assert.Equal("a", saved.RootElement.GetProperty("tags")[0].GetString());
    }

    [Fact]
    public async Task UpdateMetadataAsync_ChangedFields_AreWritten()
    {
        using var repo = CreateRepo();
        var operations = new WorktreeOps(repo.Runner);
        await operations.WriteMetadataAsync(repo.RepoPath, new WorktreeMetadata { Agent = "claude", Task = "Old", CreatedAt = "then" }, TestContext.Current.CancellationToken);
        var opened = await operations.ReadMetadataAsync(repo.RepoPath, TestContext.Current.CancellationToken);

        await operations.UpdateMetadataAsync(repo.RepoPath, opened, new WorktreeMetadata
        {
            Agent = string.Empty,
            Task = "New",
            Status = "done",
            StatusAt = "now",
            CreatedAt = "then",
        }, TestContext.Current.CancellationToken);

        var loaded = await operations.ReadMetadataAsync(repo.RepoPath, TestContext.Current.CancellationToken);
        Assert.Equal(string.Empty, loaded.Agent);
        Assert.Equal("New", loaded.Task);
        Assert.Equal("done", loaded.Status);
        Assert.Equal("now", loaded.StatusAt);
        Assert.Equal("then", loaded.CreatedAt);
        Assert.Equal(["woodpile.json"], Directory.GetFiles(Path.Combine(repo.RepoPath, ".git"), "woodpile*").Select(Path.GetFileName));
    }

    [Fact]
    public async Task ConcurrentUpdates_KeepEveryField()
    {
        using var repo = CreateRepo();
        var operations = new WorktreeOps(repo.Runner);
        var initial = new WorktreeMetadata
        {
            Agent = "base-agent",
            Task = "base-task",
            Note = "base-note",
            Status = "idle",
            StatusAt = "base-status-time",
            CreatedAt = "base-created-time",
        };
        await operations.WriteMetadataAsync(repo.RepoPath, initial, TestContext.Current.CancellationToken);
        var opened = await operations.ReadMetadataAsync(repo.RepoPath, TestContext.Current.CancellationToken);
        var gitDirectory = Path.Combine(repo.RepoPath, ".git");

        for (var round = 0; round < 10; round++)
        {
            await operations.WriteMetadataAsync(repo.RepoPath, initial, TestContext.Current.CancellationToken);
            await Task.WhenAll(
                operations.UpdateMetadataAsync(repo.RepoPath, opened, new WorktreeMetadata
                {
                    Agent = "next-agent",
                    Task = opened.Task,
                    Note = opened.Note,
                    Status = opened.Status,
                    StatusAt = opened.StatusAt,
                    CreatedAt = opened.CreatedAt,
                }, cancellationToken: TestContext.Current.CancellationToken),
                operations.UpdateMetadataAsync(repo.RepoPath, opened, new WorktreeMetadata
                {
                    Agent = opened.Agent,
                    Task = "next-task",
                    Note = opened.Note,
                    Status = opened.Status,
                    StatusAt = opened.StatusAt,
                    CreatedAt = opened.CreatedAt,
                }, cancellationToken: TestContext.Current.CancellationToken),
                operations.UpdateMetadataAsync(repo.RepoPath, opened, new WorktreeMetadata
                {
                    Agent = opened.Agent,
                    Task = opened.Task,
                    Note = "next-note",
                    Status = opened.Status,
                    StatusAt = opened.StatusAt,
                    CreatedAt = opened.CreatedAt,
                }, cancellationToken: TestContext.Current.CancellationToken),
                operations.UpdateStatusAsync(repo.RepoPath, "running tests", cancellationToken: TestContext.Current.CancellationToken));

            var loaded = await operations.ReadMetadataAsync(repo.RepoPath, TestContext.Current.CancellationToken);
            Assert.Equal("next-agent", loaded.Agent);
            Assert.Equal("next-task", loaded.Task);
            Assert.Equal("next-note", loaded.Note);
            Assert.Equal("running tests", loaded.Status);
            Assert.Equal(opened.CreatedAt, loaded.CreatedAt);
        }

        Assert.Equal(["woodpile.json"], Directory.GetFiles(gitDirectory, "woodpile*").Select(Path.GetFileName));
    }

    [Fact]
    public async Task UpdateStatusAsync_LockHeld_WaitsThenCancelsAndSucceedsAfterRelease()
    {
        using var repo = CreateRepo();
        var operations = new WorktreeOps(repo.Runner);
        var lockPath = MetadataPath(repo) + ".lock";
        var held = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        try
        {
            using var cancellation = new CancellationTokenSource();
            var busy = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            operations.MetadataLockBusy = () => busy.TrySetResult();
            var pending = operations.UpdateStatusAsync(repo.RepoPath, "running tests", cancellation.Token);
            await busy.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            Assert.False(pending.IsCompleted);
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        }
        finally
        {
            held.Dispose();
        }

        var updated = await operations.UpdateStatusAsync(repo.RepoPath, "running tests", TestContext.Current.CancellationToken);
        Assert.Equal("running tests", updated.Status);
        Assert.False(File.Exists(lockPath));
        Assert.Equal(["woodpile.json"], Directory.GetFiles(Path.Combine(repo.RepoPath, ".git"), "woodpile*").Select(Path.GetFileName));
    }
}
