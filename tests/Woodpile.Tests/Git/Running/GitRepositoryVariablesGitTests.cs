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

    // git sets the three author variables and GIT_INDEX_FILE for the hooks of "git commit", and GIT_EDITOR=:
    // when a message is given. The rules in GitRepositoryVariables depend on it, so a new git version must not
    // change it silently. The commit below runs with no inherited author variables, so a value in the hook can
    // only come from git itself.
    [Fact]
    public async Task PreCommitHook_GitSetsTheAuthorVariablesTheIndexFileAndTheEditorMarker()
    {
        using var repo = new TempRepo();
        var environmentFile = Path.Combine(repo.RepoPath, ".git", "hook-environment.txt");
        var hook = Path.Combine(repo.RepoPath, ".git", "hooks", "pre-commit");
        Directory.CreateDirectory(Path.GetDirectoryName(hook)!);
        var target = environmentFile.Replace('\\', '/');
        File.WriteAllText(
            hook,
            "#!/bin/sh\n"
            + $"printf 'GIT_AUTHOR_NAME=%s\\n' \"$GIT_AUTHOR_NAME\" > '{target}'\n"
            + $"printf 'GIT_AUTHOR_EMAIL=%s\\n' \"$GIT_AUTHOR_EMAIL\" >> '{target}'\n"
            + $"printf 'GIT_AUTHOR_DATE=%s\\n' \"$GIT_AUTHOR_DATE\" >> '{target}'\n"
            + $"printf 'GIT_INDEX_FILE=%s\\n' \"$GIT_INDEX_FILE\" >> '{target}'\n"
            + $"printf 'GIT_EDITOR=%s\\n' \"$GIT_EDITOR\" >> '{target}'\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(hook, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        repo.WriteFile("a.txt", "one\n");
        repo.Run("add", "-A");

        // A null value in AdditionalEnvironment reaches ProcessStartInfo.Environment, and there it
        // deletes the variable for the child process. An empty value would keep the variable empty,
        // and git would fail the commit with an empty author ident.
        var clearedAuthor = new Dictionary<string, string>
        {
            ["GIT_AUTHOR_NAME"] = null!,
            ["GIT_AUTHOR_EMAIL"] = null!,
            ["GIT_AUTHOR_DATE"] = null!,
        };
        await repo.Runner.RunAsync(repo.RepoPath, ["commit", "--quiet", "-m", "Hooked"], new GitOptions { AdditionalEnvironment = clearedAuthor }, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(File.Exists(environmentFile), "The pre-commit hook did not run.");
        var variables = File.ReadAllLines(environmentFile)
            .Select(line => line.Split('=', 2))
            .ToDictionary(parts => parts[0], parts => parts.Length > 1 ? parts[1] : string.Empty);
        foreach (var name in new[] { "GIT_AUTHOR_NAME", "GIT_AUTHOR_EMAIL", "GIT_AUTHOR_DATE", "GIT_INDEX_FILE" })
        {
            Assert.False(
                string.IsNullOrEmpty(variables.GetValueOrDefault(name)),
                $"git did not set {name} for the hook.");
        }

        Assert.Equal(":", variables.GetValueOrDefault("GIT_EDITOR"));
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
        var error = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        await process.WaitForExitAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);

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
