using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Syntax;
using Woodpile.Git.Model;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.App.Highlighting;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App.Syntax;

/// <summary>Each diff of a tab comes with the sources of its colors.</summary>
[Trait("Category", "Integration")]
public sealed class SyntaxDiffGitTests : IDisposable
{
    private readonly TempRepo _repo = new();
    private readonly InlineUiDispatcher _ui = new();
    private readonly SyntaxService _service;

    public SyntaxDiffGitTests() =>
        _service = new SyntaxService(_ui, HighlightFixture.CreateLoader(_ => { }), _ => { });

    public void Dispose() => _repo.Dispose();

    [Fact]
    public Task WorkingDiffs_OfOneFile_GetColors() => UiThread.Run(async () =>
    {
        Commit("int before = 1;\n", "a.cs", "b.cs");
        _repo.WriteFile("a.cs", "// staged\n");
        _repo.Run("add", "-A");
        _repo.WriteFile("b.cs", "// unstaged\n");
        _repo.WriteFile("c.cs", "// untracked\n");
        using var tab = await TestTab.OpenAsync(_repo, _ui, _service);
        await tab.RefreshStatusAsync();

        foreach (var (change, word) in new[]
        {
            (tab.StagedChanges.Single(), "staged"),
            (tab.UnstagedChanges.Single(file => file.Path == "b.cs"), "unstaged"),
            (tab.UnstagedChanges.Single(file => file.Path == "c.cs"), "untracked"),
        })
        {
            tab.SetSelectedChanges([change], change);
            await _ui.WaitForObservedAsync();

            await AssertCommentAsync(tab.ChangesDiffLines, file: 0, word);
        }
    });

    [Fact]
    public Task WorkingDiff_OfSeveralFiles_GetsColorsByFile() => UiThread.Run(async () =>
    {
        Commit("int before = 1;\n", "a.cs");
        _repo.WriteFile("a.cs", "// tracked\n");
        _repo.WriteFile("c.cs", "// untracked\n");
        using var tab = await TestTab.OpenAsync(_repo, _ui, _service);
        await tab.RefreshStatusAsync();

        var changes = tab.UnstagedChanges.OrderBy(file => file.Path, StringComparer.Ordinal).ToArray();
        tab.SetSelectedChanges(changes, changes[0]);
        await _ui.WaitForObservedAsync();

        await AssertCommentAsync(tab.ChangesDiffLines, file: 0, "tracked");
        await AssertCommentAsync(tab.ChangesDiffLines, file: 1, "untracked");
    });

    [Fact]
    public Task CommitDiffs_GetColors() => UiThread.Run(async () =>
    {
        Commit("int before = 1;\n", "a.cs", "b.cs");
        _repo.WriteFile("a.cs", "// first\n");
        _repo.WriteFile("b.cs", "// second\n");
        _repo.Commit("Change both");
        var sha = _repo.Run("rev-parse", "HEAD").StandardOutput.Trim();
        using var tab = await TestTab.OpenAsync(_repo, _ui, _service);
        await tab.LoadHistoryAsync();

        await tab.SelectCommitByShaAsync(sha);
        await _ui.WaitForObservedAsync();
        await AssertCommentAsync(tab.CommitDetails.DiffLines, file: 0, "first");

        tab.CommitDetails.SelectCommitRows(tab.CommitDetails.CommitFileRows!.Cast<ITreeRow>().ToArray());
        await _ui.WaitForObservedAsync();
        await AssertCommentAsync(tab.CommitDetails.DiffLines, file: 0, "first");
        await AssertCommentAsync(tab.CommitDetails.DiffLines, file: 1, "second");
    });

    [Fact]
    public Task FileHistoryDiff_GetsColors() => UiThread.Run(async () =>
    {
        Commit("int before = 1;\n", "a.cs");
        _repo.WriteFile("a.cs", "// history\n");
        _repo.Commit("Change");
        using var tab = await TestTab.OpenAsync(_repo, _ui, _service);
        await tab.FileHistory.OpenAsync("a.cs");

        await tab.FileHistory.ShowSelectionAsync([tab.FileHistory.Entries[0]]);

        await AssertCommentAsync(tab.FileHistory.DiffLines, file: 0, "history");
    });

    private void Commit(string content, params string[] paths)
    {
        foreach (var path in paths)
        {
            _repo.WriteFile(path, content);
        }

        _repo.Commit("Add files");
    }

    // Does what the diff view does: it shows the file, and the delay ends.
    private async Task AssertCommentAsync(IReadOnlyList<DiffLine>? lines, int file, string word)
    {
        var colored = Assert.IsType<SyntaxDiffLines>(lines);
        colored.Syntax.Show(file, file);
        if (_service.Pause is InlineUiTimer { IsEnabled: true } pause)
        {
            pause.Tick();
        }

        await _ui.WaitForObservedAsync();

        var row = colored.Single(line => line.Kind == DiffLineKind.Added && line.Text == $"// {word}");
        Assert.Equal(SyntaxColorAt.Comment, SyntaxColorAt.Light(colored.Syntax.ColorsOf(file)?.New, row, row.NewNo, word));
    }
}
