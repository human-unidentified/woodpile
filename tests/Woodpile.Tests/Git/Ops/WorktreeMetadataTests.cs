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

        var metadata = await new WorktreeOps(repo.Runner).ReadMetadataAsync(repo.RepoPath);

        Assert.Equal(string.Empty, metadata.Agent);
    }

    [Fact]
    public async Task UpdateStatusAsync_BrokenFile_ThrowsAndKeepsFile()
    {
        using var repo = CreateRepo();
        File.WriteAllText(MetadataPath(repo), Broken);

        var error = await Assert.ThrowsAsync<IOException>(() =>
            new WorktreeOps(repo.Runner).UpdateStatusAsync(repo.RepoPath, "running tests"));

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
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(60));

        Assert.Equal(1, process.ExitCode);
        Assert.Contains("woodpile.json", await error);
        Assert.Equal(Broken, File.ReadAllText(MetadataPath(repo)));
    }

    [Fact]
    public async Task UpdateMetadataAsync_StatusChangedMeanwhile_KeepsNewStatus()
    {
        using var repo = CreateRepo();
        var operations = new WorktreeOps(repo.Runner);
        await operations.WriteMetadataAsync(repo.RepoPath, new WorktreeMetadata { Agent = "claude", Status = "idle" });
        var opened = await operations.ReadMetadataAsync(repo.RepoPath);
        var written = await operations.UpdateStatusAsync(repo.RepoPath, "running tests");

        var saved = await operations.UpdateMetadataAsync(repo.RepoPath, opened, new WorktreeMetadata
        {
            Agent = "claude",
            Note = "Waiting for review",
            Status = "idle",
            StatusAt = opened.StatusAt,
        });

        var loaded = await operations.ReadMetadataAsync(repo.RepoPath);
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
        var opened = await operations.ReadMetadataAsync(repo.RepoPath);

        await operations.UpdateMetadataAsync(repo.RepoPath, opened, new WorktreeMetadata { Agent = "codex" });
        await operations.UpdateStatusAsync(repo.RepoPath, "running tests");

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
        await operations.WriteMetadataAsync(repo.RepoPath, new WorktreeMetadata { Agent = "claude", Task = "Old", CreatedAt = "then" });
        var opened = await operations.ReadMetadataAsync(repo.RepoPath);

        await operations.UpdateMetadataAsync(repo.RepoPath, opened, new WorktreeMetadata
        {
            Agent = string.Empty,
            Task = "New",
            Status = "done",
            StatusAt = "now",
            CreatedAt = "then",
        });

        var loaded = await operations.ReadMetadataAsync(repo.RepoPath);
        Assert.Equal(string.Empty, loaded.Agent);
        Assert.Equal("New", loaded.Task);
        Assert.Equal("done", loaded.Status);
        Assert.Equal("now", loaded.StatusAt);
        Assert.Equal("then", loaded.CreatedAt);
        Assert.Equal(["woodpile.json"], Directory.GetFiles(Path.Combine(repo.RepoPath, ".git"), "woodpile*").Select(Path.GetFileName));
    }
}
