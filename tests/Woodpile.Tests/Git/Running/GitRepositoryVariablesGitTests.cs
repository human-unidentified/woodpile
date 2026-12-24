using System.Diagnostics;
using Woodpile.Git.Running;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Running;

[Trait("Category", "Integration")]
public sealed class GitRepositoryVariablesGitTests
{
    [Fact]
    public void Names_CoverTheListOfGit()
    {
        using var repo = new TempRepo();
        string[] kept = ["GIT_CONFIG_PARAMETERS", "GIT_CONFIG_COUNT", "GIT_NO_REPLACE_OBJECTS", "GIT_REPLACE_REF_BASE"];

        var listed = repo.Run("rev-parse", "--local-env-vars").StandardOutput
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        Assert.Empty(listed.Except(GitRepositoryVariables.Names).Except(kept));
    }

    // The variables of a git alias or hook of one repository, and Woodpile works in another one.
    [Fact]
    public async Task App_UsesTheRepositoryOfItsFolder_NotTheOneOfTheEnvironment()
    {
        using var current = CreateRepo();
        using var other = CreateRepo();
        var otherGit = Path.Combine(other.RepoPath, ".git");
        var startInfo = new ProcessStartInfo(AppExecutableLocator.Locate())
        {
            WorkingDirectory = current.RepoPath,
            UseShellExecute = false,
            RedirectStandardError = true,
        };
        startInfo.ArgumentList.Add("status");
        startInfo.ArgumentList.Add("running tests");
        startInfo.Environment["GIT_DIR"] = otherGit;
        startInfo.Environment["GIT_INDEX_FILE"] = Path.Combine(otherGit, "index");

        using var process = Process.Start(startInfo)!;
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(60));

        Assert.True(process.ExitCode == 0, await error);
        Assert.False(File.Exists(Path.Combine(otherGit, "woodpile.json")));
        Assert.True(File.Exists(Path.Combine(current.RepoPath, ".git", "woodpile.json")));
    }

    private static TempRepo CreateRepo()
    {
        var repo = new TempRepo();
        repo.WriteFile("a.txt", "one\n");
        repo.Commit("Base");
        return repo;
    }
}
