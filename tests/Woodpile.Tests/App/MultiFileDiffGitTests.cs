using Woodpile.App.ViewModels;
using Woodpile.Git.Model;
using Woodpile.Git.Running;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

[Trait("Category", "Integration")]
public sealed class MultiFileDiffGitTests : IDisposable
{
    private readonly TempRepo _repo = new();
    private readonly InlineUiDispatcher _ui = new();
    private readonly MemoryCommandLog _log = new();
    private RepoTabViewModel? _tab;

    public MultiFileDiffGitTests() => _repo.Run("config", "core.autocrlf", "false");

    public void Dispose()
    {
        _tab?.Dispose();
        _repo.Dispose();
    }

    [Fact]
    public Task ManyFiles_ReadWithAFewGitCalls() => UiThread.Run(async () =>
    {
        var names = Enumerable.Range(10, 50).Select(number => $"file {number}.txt").ToArray();
        foreach (var name in names)
        {
            _repo.WriteFile(name, "old\n");
        }

        _repo.Commit("Base");
        foreach (var name in names)
        {
            _repo.WriteFile(name, $"new {name}\n");
        }

        var (tab, calls) = await SelectAllAsync();

        Assert.InRange(calls.Count, 1, 4);
        Assert.Equal(
            names.Select(name => $"new {name}"),
            tab.ChangesDiffLines!.Where(line => line.Kind == DiffLineKind.Added).Select(line => line.Text));
    });

    [Fact]
    public Task FileOverTheLimit_TheFilesAfterItShowToo() => UiThread.Run(async () =>
    {
        _repo.WriteFile("a.txt", "old\n");
        _repo.WriteFile("big.txt", "old\n");
        _repo.WriteFile("c.txt", "old\n");
        _repo.WriteFile("d.txt", "old\n");
        _repo.WriteFile("e.txt", "old\n");
        _repo.Commit("Base");
        _repo.WriteFile("a.txt", "new a\n");
        _repo.WriteFile("big.txt", new string('x', 5 * 1024 * 1024) + "\n");
        _repo.WriteFile("c.txt", "new c\n");
        _repo.WriteFile("d.txt", "new d\n");
        _repo.WriteFile("e.txt", "new e\n");

        var (tab, calls) = await SelectAllAsync();

        // One call lists the submodules, one stops at big.txt, one reads the files after it.
        Assert.Equal(3, calls.Count);

        Assert.Contains(tab.ChangesDiffLines!, LargeDiffState.IsLargeLine);
        Assert.Contains(tab.ChangesDiffLines!, line => line.Text == "new a");
        Assert.Contains(tab.ChangesDiffLines!, line => line.Text == "new e");
    });

    // With "-w" the old text comes from a second read, which stops at a file that is large only there.
    [Fact]
    public Task IgnoreAllWhitespace_KeepsTheOldTextAfterAFileThatOnlyTheExactReadStopsAt() => UiThread.Run(async () =>
    {
        var lines = string.Concat(Enumerable.Repeat(new string('x', 1000) + "\n", 3000));
        _repo.WriteFile("big.txt", lines);
        _repo.WriteFile("small.txt", "  same\nold\n");
        _repo.Commit("Base");
        _repo.WriteFile("big.txt", " " + lines.Replace("\n", "\n "));
        _repo.WriteFile("small.txt", "same\nnew\n");

        var (tab, _) = await SelectAllAsync(DiffWhitespace.IgnoreAll);

        Assert.Contains(tab.ChangesDiffLines!, line => line.Text == "same" && line.OldText == "  same");
    });

    [Fact]
    public Task StagedRenameAndSimilarFiles_ShowAsTheStatusListsThem() => UiThread.Run(async () =>
    {
        _repo.WriteFile("moved.txt", "one\ntwo\nthree\n");
        _repo.WriteFile("other.txt", "old\n");
        _repo.Commit("Base");
        _repo.Run("mv", "moved.txt", "renamed.txt");
        _repo.WriteFile("other.txt", "changed\n");
        _repo.Run("add", "-A");

        _tab = await OpenAsync();
        var rows = _tab.StagedRows!.OfType<ChangeFileRow>().ToArray();
        _tab.SelectChangeRows(true, rows, rows[0]);
        await _ui.WaitForObservedAsync();

        Assert.Contains(_tab.ChangesDiffLines!, line => line.Text == "Renamed from moved.txt. No content changes.");
        Assert.Contains(_tab.ChangesDiffLines!, line => line.Text == "changed");
    });

    private async Task<RepoTabViewModel> OpenAsync()
    {
        var tab = await TestTab.OpenAsync(_repo, _ui, runner: new GitRunner(_repo.Runner.ExecutablePath, _log));
        tab.ShowWorkspace(changes: true);
        await tab.RefreshStatusAsync();
        await _ui.WaitForObservedAsync();
        return tab;
    }

    private async Task<(RepoTabViewModel Tab, IReadOnlyList<string> Calls)> SelectAllAsync(
        DiffWhitespace whitespace = DiffWhitespace.Exact)
    {
        _tab = await OpenAsync();
        _tab.DiffWhitespace = whitespace;
        await _ui.WaitForObservedAsync();
        var rows = _tab.UnstagedRows!.OfType<ChangeFileRow>().ToArray();
        var before = _log.Entries.Count;
        _tab.SelectChangeRows(false, rows, rows[0]);
        await _ui.WaitForObservedAsync();
        var calls = _log.Entries.Skip(before)
            .Select(entry => string.Join(' ', entry.Arguments))
            .Where(call => call.Contains("diff ", StringComparison.Ordinal) || call.Contains("ls-files", StringComparison.Ordinal))
            .ToList();
        return (_tab, calls);
    }
}
