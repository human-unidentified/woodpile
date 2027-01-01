using Woodpile.App.ViewModels;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class ChangesDiffChoiceGitTests : IDisposable
{
    private const string Lines = "one\ntwo\nthree\nfour\nfive\nsix\n";

    private readonly TempRepo _repo = new();
    private readonly InlineUiDispatcher _ui = new();
    private RepoTabViewModel? _tab;

    public ChangesDiffChoiceGitTests() =>
        SharedStart.CopyTo(_repo, nameof(ChangesDiffChoiceGitTests), repo =>
        {
            repo.Run("config", "core.autocrlf", "false");
            repo.Run("config", "core.filemode", "false");
        });

    public void Dispose()
    {
        _tab?.Dispose();
        _repo.Dispose();
    }

    [Fact]
    public Task StagedCopy_ShowsAndUnstagesTheSelectedFile() => UiThread.Run(async () =>
    {
        _repo.Run("config", "diff.renames", "copies");
        _repo.Run("config", "status.renames", "copies");
        _repo.WriteFile("a.txt", Lines);
        _repo.Commit("Base");
        _repo.WriteFile("f.txt", Lines);
        _repo.WriteFile("a.txt", Lines + "changed\n");
        _repo.Run("add", "a.txt", "f.txt");
        await SelectAsync("f.txt", staged: true);

        Assert.DoesNotContain(_tab!.ChangesDiffLines!, line => line.Text == "changed");
        if (_tab.CaptureShownDiff() is { File.Hunks.Count: > 0 } shown)
        {
            Assert.True(await _tab.ApplyHunkAsync(shown, 0));
        }

        Assert.Equal(Lines + "changed\n", _repo.Run("show", ":a.txt").StandardOutput);
    });

    [Fact]
    public Task StagedRenameWithStatusRenamesOff_ShowsDiffOfBothRows() => UiThread.Run(async () =>
    {
        _repo.Run("config", "status.renames", "false");
        _repo.WriteFile("a.txt", Lines);
        _repo.Commit("Base");
        _repo.Run("mv", "a.txt", "f.txt");
        _repo.WriteFile("f.txt", Lines.Replace("three", "changed"));
        _repo.Run("add", "-A");

        await SelectAsync("f.txt", staged: true);
        Assert.Equal("f.txt", _tab!.ChangesDiffHeader);
        Assert.Contains(_tab.ChangesDiffLines!, line => line.Text == "changed");

        _tab.Dispose();
        await SelectAsync("a.txt", staged: true);
        Assert.Equal("a.txt", _tab!.ChangesDiffHeader);
        Assert.Contains(_tab.ChangesDiffLines!, line => line.Kind == DiffLineKind.Removed && line.Text == "three");
    });

    [Theory]
    [InlineData("120000", false)]
    [InlineData("120000", true)]
    [InlineData("100644", true)]
    public Task TypeChange_TurnsOffHunkAndLineActions(string oldMode, bool staged) => UiThread.Run(async () =>
    {
        _repo.Run("config", "core.symlinks", "true");
        AddEntry(oldMode, "target");
        _repo.Run("commit", "--quiet", "-m", "Base");
        if (staged)
        {
            AddEntry(oldMode == "120000" ? "100644" : "120000", "other");
        }
        else
        {
            _repo.WriteFile("item", "other");
        }

        var before = _repo.Run("ls-files", "-s").StandardOutput;
        await SelectAsync("item", staged);
        _tab!.SetWorkingDiffSelection(Enumerable.Range(0, _tab.ChangesDiffLines!.Count).ToArray());

        Assert.Contains(_tab.ChangesDiffLines, line => line.Text == "target");
        Assert.Contains(_tab.ChangesDiffLines, line => line.Text == "other");
        Assert.Equal(PartialChangeOps.TypeChangeReason, _tab.PartialActionsBlockedReason);
        Assert.Equal(PartialChangeOps.TypeChangeReason, _tab.LineActionsBlockedReason);
        Assert.False(_tab.CanApplySelectedLines);
        await Record.ExceptionAsync(() => _tab.ApplyHunkAsync(_tab.CaptureShownDiff()!, 0, TestContext.Current.CancellationToken));
        Assert.Equal(before, _repo.Run("ls-files", "-s").StandardOutput);
    });

    [Fact]
    public Task Link_RefusesDiscardOfSelectedLines() => UiThread.Run(async () =>
    {
        _repo.Run("config", "core.symlinks", "false");
        AddEntry("120000", "target");
        _repo.Run("commit", "--quiet", "-m", "Base");
        _repo.WriteFile("item", "other");
        await SelectAsync("item", staged: false);
        _tab!.SetWorkingDiffSelection(Enumerable.Range(0, _tab.ChangesDiffLines!.Count).ToArray());

        Assert.True(_tab.ShowDiscardSelectedLines);
        Assert.False(_tab.CanDiscardSelectedLines);
        Assert.Equal(PartialChangeOps.LinkLinesReason, _tab.LineDiscardBlockedReason);
    });

    [Fact]
    public Task Submodule_HasNoLinesToDiscard() => UiThread.Run(async () =>
    {
        using var library = new TempRepo();
        library.WriteFile("lib.txt", "lib\n");
        library.Commit("Library");
        _repo.Run("-c", "protocol.file.allow=always", "submodule", "--quiet", "add", library.RepoPath, "item");
        _repo.Commit("Add submodule");
        _repo.Run("-C", Path.Combine(_repo.RepoPath, "item"), "-c", "user.name=t", "-c", "user.email=t@example.invalid",
            "commit", "--quiet", "--allow-empty", "-m", "Next");
        await SelectAsync("item", staged: false);
        _tab!.SetWorkingDiffSelection(Enumerable.Range(0, _tab.ChangesDiffLines!.Count).ToArray());

        Assert.False(_tab.HasSelectedLines);
        Assert.False(_tab.CanDiscardSelectedLines);
        Assert.Null(_tab.CaptureShownDiff());
    });

    private void AddEntry(string mode, string content)
    {
        _repo.WriteFile("item", content);
        var id = _repo.Run("hash-object", "-w", "--", "item").StandardOutput.Trim();
        _repo.Run("update-index", "--add", "--cacheinfo", mode + "," + id + ",item");
    }

    private async Task SelectAsync(string path, bool staged)
    {
        _tab = await TestTab.OpenAsync(_repo, _ui);
        _tab.ShowWorkspace(changes: true);
        await _tab.RefreshStatusAsync();
        var rows = staged ? _tab.StagedRows! : _tab.UnstagedRows!;
        var row = rows.OfType<ChangeFileRow>().Single(row => row.File.Path == path);
        _tab.SelectChangeRows(staged, [row], row);
        await _ui.WaitForObservedAsync();
    }
}
