using Avalonia.Controls;
using Avalonia.VisualTree;
using Woodpile.Git.Running;
using Woodpile.Platform.Tools;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

/// <summary>The merge tool writes a resolution, but another program changes the operation while it runs.</summary>
[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class MergeToolWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task OperationChangedWhileTheToolRuns_NoSuccessStatus()
    {
        using var repo = CreateRepo(out var threeSha);
        var scriptFolder = Directory.CreateTempSubdirectory("woodpile-mergetool-").FullName;
        try
        {
            var (program, arguments) = ToolCommand(scriptFolder, repo.RepoPath);
            await app.RunAsync(async driver =>
            {
                var tab = await driver.OpenAsync(repo, commits: 3);
                var tool = new ExternalToolChoice(ExternalToolCatalog.CustomId, program, arguments);
                driver.ViewModel.ApplySettingsDialogResult(
                    driver.ViewModel.CreateSettingsDialogResult(null) with { MergeTool = tool },
                    null);
                await driver.WaitForAsync(() => tab.ConflictFiles.Count == 1, () => $"{tab.ConflictFiles.Count} conflict rows");

                var button = driver.Window.GetVisualDescendants().OfType<Button>()
                    .Single(button => Equals(button.Content, "Merge tool"));
                WindowDriver.ClickAtOnce(button);

                await driver.WaitForAsync(
                    () => tab.Progress.Error?.Contains("nothing was done", StringComparison.Ordinal) == true,
                    () => tab.Progress.Error ?? tab.Progress.Title);
                Assert.NotEqual("Resolved a.txt with the merge tool.", driver.ViewModel.StatusMessage);
            });

            Assert.Equal(threeSha, repo.Run("rev-parse", "MERGE_HEAD").StandardOutput.Trim());
            Assert.NotEmpty(repo.Run("ls-files", "--unmerged", "--", "b.txt").StandardOutput);
        }
        finally
        {
            TestDirectory.Delete(scriptFolder);
        }
    }

    /// <summary>Resolves a.txt, then aborts the merge and starts a merge that conflicts only on b.txt.</summary>
    private static (string Program, string Arguments) ToolCommand(string scriptFolder, string repoPath)
    {
        // A batch file and not PowerShell: Windows PowerShell can start so slowly on CI that the wait ends first.
        // The script takes the repository from $MERGED, so its text has no path that cmd could read wrongly.
        if (OperatingSystem.IsWindows())
        {
            var script = Path.Combine(scriptFolder, "tool.cmd");
            File.WriteAllText(script, """
                @echo off
                cd /d "%~dp1" || exit /b 1
                echo resolved> "%~1"
                git merge --abort
                git merge three >nul 2>&1
                exit /b 0
                """);
            var program = Path.Combine(Environment.SystemDirectory, "cmd.exe");
            Assert.True(File.Exists(program), $"The tool program '{program}' is missing.");
            // "call" comes first, so cmd keeps the quotes when both paths have spaces.
            return (program, $"/d /c call \"{script}\" $MERGED");
        }

        var shellScript = Path.Combine(scriptFolder, "tool.sh");
        File.WriteAllText(shellScript, $"""
            #!/bin/sh
            printf resolved > "$1"
            git -C '{repoPath}' merge --abort
            git -C '{repoPath}' merge three >/dev/null 2>&1
            exit 0
            """);
        Assert.True(File.Exists("/bin/sh"), "The tool program '/bin/sh' is missing.");
        return ("/bin/sh", $"\"{shellScript}\" $MERGED");
    }

    /// <summary>Main has three commits. "one" conflicts on a.txt, "three" only on b.txt.</summary>
    private static TempRepo CreateRepo(out string threeSha)
    {
        var repo = new TempRepo();
        repo.WriteFile("a.txt", "base");
        repo.WriteFile("b.txt", "base");
        repo.Commit("Base");
        repo.Branch("one");
        repo.Checkout("one");
        repo.WriteFile("a.txt", "one");
        repo.Commit("Change a in one");
        repo.Checkout("main");
        repo.Branch("three");
        repo.Checkout("three");
        repo.WriteFile("b.txt", "three");
        repo.Commit("Change b in three");
        repo.Checkout("main");
        repo.WriteFile("a.txt", "main");
        repo.Commit("Change a in main");
        repo.WriteFile("b.txt", "main");
        repo.Commit("Change b in main");
        threeSha = repo.Run("rev-parse", "three").StandardOutput.Trim();
        Assert.Throws<GitException>(() => repo.Run("merge", "one"));
        return repo;
    }
}
