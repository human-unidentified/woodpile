using System.Text;
using Woodpile.App.Highlighting;
using Woodpile.App.Highlighting.TextMate;
using Woodpile.App.ViewModels.Syntax;
using Woodpile.Git.Model;
using Woodpile.Git.Parsing;
using Woodpile.Git.Running;
using Woodpile.Tests.App.Highlighting;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App.Syntax;

[Trait("Category", "Integration")]
public sealed class SyntaxLoaderGitTests : IDisposable
{
    private readonly TempRepo _repo = new();
    private readonly MemoryCommandLog _log = new();

    public void Dispose() => _repo.Dispose();

    [Fact]
    public async Task Unstaged_ReadsTheOldBlobAndTheFileOnDisk()
    {
        Commit("a.cs", "int before = 1;\n");
        _repo.WriteFile("a.cs", "// after\n");

        var (file, colors) = await LoadWorkingAsync(staged: false);

        Assert.Equal(SyntaxColorAt.Keyword, SyntaxColorAt.Light(colors.Old, Row(file, DiffLineKind.Removed), 1, "int"));
        Assert.Equal(SyntaxColorAt.Comment, SyntaxColorAt.Light(colors.New, Row(file, DiffLineKind.Added), 1, "after"));
    }

    [Fact]
    public async Task Staged_ReadsBothBlobs_AlsoWhenTheDiskFileIsNewer()
    {
        Commit("a.cs", "int before = 1;\n");
        _repo.WriteFile("a.cs", "// staged\n");
        _repo.Run("add", "-A");
        _repo.WriteFile("a.cs", "int later = 3;\n");

        var (file, colors) = await LoadWorkingAsync(staged: true);

        Assert.Equal(SyntaxColorAt.Comment, SyntaxColorAt.Light(colors.New, Row(file, DiffLineKind.Added), 1, "staged"));
    }

    [Fact]
    public async Task AddedAndDeletedFiles_HaveOneSide()
    {
        Commit("gone.cs", "int gone = 1;\n");
        File.Delete(Path.Combine(_repo.RepoPath, "gone.cs"));
        _repo.WriteFile("added.cs", "int added = 1;\n");
        _repo.Run("add", "-A");

        var files = await new DiffParser(_repo.Runner).ReadWorkingDiffAsync(_repo.RepoPath, staged: true, cancellationToken: TestContext.Current.CancellationToken);
        var added = files.Single(file => file.IsNewFile);
        var deleted = files.Single(file => file.IsDeletedFile);
        var addedColors = await LoadAsync(SyntaxFileSource.FromBlobs(added)!);
        var deletedColors = await LoadAsync(SyntaxFileSource.FromBlobs(deleted)!);

        Assert.Null(addedColors.Old);
        Assert.Equal(SyntaxColorAt.Keyword, SyntaxColorAt.Light(addedColors.New, Row(added, DiffLineKind.Added), 1, "int"));
        Assert.Null(deletedColors.New);
        Assert.Equal(SyntaxColorAt.Keyword, SyntaxColorAt.Light(deletedColors.Old, Row(deleted, DiffLineKind.Removed), 1, "int"));
    }

    [Fact]
    public async Task Renamed_TakesTheLanguageOfEachName()
    {
        var text = string.Concat(Enumerable.Range(1, 10).Select(i => $"int value{i} = {i};\n"));
        Commit("old.cs", text);
        _repo.Run("mv", "old.cs", "new.txt");
        _repo.WriteFile("new.txt", text.Replace("value5 = 5", "value5 = 50", StringComparison.Ordinal));
        _repo.Run("add", "-A");

        var file = Assert.Single(await new DiffParser(_repo.Runner).ReadWorkingDiffAsync(_repo.RepoPath, staged: true, cancellationToken: TestContext.Current.CancellationToken));
        var colors = await LoadAsync(SyntaxFileSource.FromBlobs(file)!);

        Assert.True(file.IsRenamed);
        Assert.Equal(SyntaxColorAt.Keyword, SyntaxColorAt.Light(colors.Old, Row(file, DiffLineKind.Removed), 5, "int"));
        Assert.Null(colors.New);
    }

    [Fact]
    public async Task Untracked_ReadsTheFileOnDisk_WithItsByteOrderMark()
    {
        File.WriteAllText(Path.Combine(_repo.RepoPath, "a.cs"), "int fresh = 1;\n", new UTF8Encoding(true));

        var colors = await LoadAsync(SyntaxFileSource.Untracked(_repo.RepoPath, "a.cs"));

        var row = new DiffLine(DiffLineKind.Added, null, 1, "\uFEFFint fresh = 1;");
        Assert.Equal(SyntaxColorAt.Keyword, SyntaxColorAt.Light(colors.New, row, 1, "int"));
    }

    [Theory]
    [InlineData("true")]
    [InlineData("false")]
    public async Task CrlfFile_MatchesItsDiffRows(string autocrlf)
    {
        _repo.Run("config", "core.autocrlf", autocrlf);
        Commit("a.cs", "int first = 1;\r\nint second = 2;\r\n");
        _repo.WriteFile("a.cs", "int first = 1;\r\nint second = 3;\r\n");

        var (file, colors) = await LoadWorkingAsync(staged: false);

        Assert.Equal(SyntaxColorAt.Keyword, SyntaxColorAt.Light(colors.Old, Row(file, DiffLineKind.Removed), 2, "int"));
        Assert.Equal(SyntaxColorAt.Keyword, SyntaxColorAt.Light(colors.New, Row(file, DiffLineKind.Added), 2, "int"));
    }

    [Fact]
    public async Task HunkInsideABlockComment_IsAComment()
    {
        var comment = string.Concat(Enumerable.Range(1, 20).Select(i => $"int line{i} = {i};\n"));
        var text = $"/*\n{comment}*/\n";
        Commit("a.cs", text);
        _repo.WriteFile("a.cs", text.Replace("line10 = 10", "line10 = 100", StringComparison.Ordinal));

        var (file, colors) = await LoadWorkingAsync(staged: false);

        var added = Row(file, DiffLineKind.Added);
        Assert.DoesNotContain(file.Hunks[0].Lines, line => line.Text == "/*");
        Assert.Equal(SyntaxColorAt.Comment, SyntaxColorAt.Light(colors.New, added, added.NewNo, "int"));
    }

    [Fact]
    public async Task ParseOfALargeFile_StopsAtTheLastShownLine()
    {
        // A file over 256 KB.
        var padding = string.Concat(Enumerable.Repeat("int padding = 1;\n", 20_000));
        _repo.WriteFile("a.cs", "int a = 1;\nint b = 2;\nint c = 3;\n" + padding);

        var colors = await Loader().LoadAsync(Repository(), SyntaxFileSource.Untracked(_repo.RepoPath, "a.cs"), 0, 2, default, TestContext.Current.CancellationToken);

        Assert.False(colors.New!.SpansFor(2, "int b = 2;").IsEmpty);
        Assert.True(colors.New.SpansFor(3, "int c = 3;").IsEmpty);
    }

    [Fact]
    public async Task SecondLoad_OfTheSameBlob_StartsNoGit()
    {
        Commit("a.cs", "int before = 1;\n");
        _repo.WriteFile("a.cs", "int after = 2;\n");
        var file = await ReadWorkingAsync(staged: false);
        var source = SyntaxFileSource.FromChange(file, staged: false, _repo.RepoPath)!;
        var loader = Loader();

        await loader.LoadAsync(Repository(), source, 1, 1, default, TestContext.Current.CancellationToken);
        var commands = _log.Entries.Count;
        var colors = await loader.LoadAsync(Repository(), source, 1, 1, default, TestContext.Current.CancellationToken);

        Assert.Equal(1, commands);
        Assert.Equal(commands, _log.Entries.Count);
        Assert.NotNull(colors.Old);
    }

    [Fact]
    public async Task DiskFileThatChanged_IsParsedAgain()
    {
        var source = SyntaxFileSource.Untracked(_repo.RepoPath, "a.cs");
        var loader = Loader();
        _repo.WriteFile("a.cs", "int a = 1;\n");
        await loader.LoadAsync(Repository(), source, 0, 1, default, TestContext.Current.CancellationToken);
        _repo.WriteFile("a.cs", "// new text\n");

        var colors = await loader.LoadAsync(Repository(), source, 0, 1, default, TestContext.Current.CancellationToken);

        var row = new DiffLine(DiffLineKind.Added, null, 1, "// new text");
        Assert.Equal(SyntaxColorAt.Comment, SyntaxColorAt.Light(colors.New, row, 1, "new"));
    }

    [Fact]
    public async Task DiskFileWithTheSameSizeAndTime_IsNotReadAgain()
    {
        var path = Path.Combine(_repo.RepoPath, "a.cs");
        var source = SyntaxFileSource.Untracked(_repo.RepoPath, "a.cs");
        var loader = Loader();
        _repo.WriteFile("a.cs", "int a = 1;\n");
        var written = File.GetLastWriteTimeUtc(path);
        await loader.LoadAsync(Repository(), source, 0, 1, default, TestContext.Current.CancellationToken);
        _repo.WriteFile("a.cs", "// 3456789\n");
        File.SetLastWriteTimeUtc(path, written);

        var colors = await loader.LoadAsync(Repository(), source, 0, 1, default, TestContext.Current.CancellationToken);

        Assert.False(colors.New!.SpansFor(1, "int a = 1;").IsEmpty);
    }

    [Fact]
    public async Task FileOverTheLineLimit_IsAskedOnce()
    {
        Commit("a.cs", "int one = 1;\nint two = 2;\n");
        _repo.WriteFile("a.cs", "int one = 1;\nint two = 3;\n");
        var file = await ReadWorkingAsync(staged: false);
        var source = SyntaxFileSource.FromChange(file, staged: false, _repo.RepoPath)!;
        var loader = new SyntaxLoader(
            new TextMateHighlighter(_ => { }, new SyntaxLimits { MaxLines = 1 }),
            new TextMateThemes(_ => { }),
            new SyntaxCache());

        await loader.LoadAsync(Repository(), source, 2, 2, default, TestContext.Current.CancellationToken);
        var commands = _log.Entries.Count;
        var colors = await loader.LoadAsync(Repository(), source, 2, 2, default, TestContext.Current.CancellationToken);

        Assert.Equal(new SyntaxFileColors(null, null), colors);
        Assert.Equal(commands, _log.Entries.Count);
    }

    [Fact]
    public async Task UnknownLanguage_StartsNoGit()
    {
        Commit("a.unknown", "int before = 1;\n");
        _repo.WriteFile("a.unknown", "int after = 2;\n");

        var (_, colors) = await LoadWorkingAsync(staged: false);

        Assert.Equal(new SyntaxFileColors(null, null), colors);
        Assert.Empty(_log.Entries);
    }

    [Fact]
    public async Task FileOverTheSizeLimit_IsNotRead()
    {
        Commit("a.cs", "int before = 1;\n");
        _repo.WriteFile("a.cs", "int after = 2;\n");
        var file = await ReadWorkingAsync(staged: false);

        var loader = Loader();
        loader.MaxFileBytes = 8;

        var colors = await loader.LoadAsync(Repository(), SyntaxFileSource.FromChange(file, staged: false, _repo.RepoPath)!, 1, 1, default, TestContext.Current.CancellationToken);

        Assert.Equal(new SyntaxFileColors(null, null), colors);
        Assert.Contains("--batch-command", Assert.Single(_log.Entries).Arguments);
    }

    [Fact]
    public async Task MaxFileSize_CanChangeWhileTheAppRuns()
    {
        Commit("a.cs", "int before = 1;\n");
        _repo.WriteFile("a.cs", "int after = 2;\n");
        var file = await ReadWorkingAsync(staged: false);
        var source = SyntaxFileSource.FromChange(file, staged: false, _repo.RepoPath)!;
        var loader = Loader();
        loader.MaxFileBytes = 8;
        var small = await loader.LoadAsync(Repository(), source, 1, 1, default, TestContext.Current.CancellationToken);

        loader.MaxFileBytes = 1024 * 1024;
        var large = await loader.LoadAsync(Repository(), source, 1, 1, default, TestContext.Current.CancellationToken);
        loader.MaxFileBytes = 8;
        var smallAgain = await loader.LoadAsync(Repository(), source, 1, 1, default, TestContext.Current.CancellationToken);

        Assert.Equal(new SyntaxFileColors(null, null), small);
        Assert.NotNull(large.Old);
        Assert.NotNull(large.New);
        Assert.Equal(new SyntaxFileColors(null, null), smallAgain);
    }

    [Fact]
    public async Task DiskFile_IsClosedBeforeTheParse()
    {
        _repo.WriteFile("a.cs", "int a = 1;\n");
        var highlighter = new ChangingHighlighter(new TextMateHighlighter(_ => { }, HighlightFixture.NoTimeLimit));
        var opened = false;
        highlighter.DuringTheParse = () =>
        {
            using var exclusive = new FileStream(
                Path.Combine(_repo.RepoPath, "a.cs"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            opened = true;
        };
        var loader = new SyntaxLoader(highlighter, new TextMateThemes(_ => { }), new SyntaxCache());

        var colors = await loader.LoadAsync(Repository(), SyntaxFileSource.Untracked(_repo.RepoPath, "a.cs"), 0, 1, default, TestContext.Current.CancellationToken);

        Assert.True(opened);
        Assert.NotNull(colors.New);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LockedDiskFile_IsTriedOneMoreTime(bool freeAfterTheFirstTry)
    {
        _repo.WriteFile("a.cs", "int a = 1;\n");
        using var locked = new FileStream(
            Path.Combine(_repo.RepoPath, "a.cs"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var waits = 0;
        var loader = new SyntaxLoader(
            new TextMateHighlighter(_ => { }, HighlightFixture.NoTimeLimit), new TextMateThemes(_ => { }), new SyntaxCache())
        {
            WaitForLockedFile = _ =>
            {
                waits++;
                if (freeAfterTheFirstTry)
                {
                    locked.Dispose();
                }

                return Task.CompletedTask;
            },
        };

        var colors = await loader.LoadAsync(Repository(), SyntaxFileSource.Untracked(_repo.RepoPath, "a.cs"), 0, 1, default, TestContext.Current.CancellationToken);

        Assert.Equal(1, waits);
        Assert.Equal(freeAfterTheFirstTry, colors.New is not null);
    }

    [Fact]
    public async Task LineAddedAtTheEnd_ParsesOnlyTheNewSide()
    {
        var text = string.Concat(Enumerable.Range(1, 30).Select(i => $"int value{i} = {i};\n"));
        Commit("a.cs", text);
        var highlighter = new ChangingHighlighter(new TextMateHighlighter(_ => { }, HighlightFixture.NoTimeLimit));
        var loader = new SyntaxLoader(highlighter, new TextMateThemes(_ => { }), new SyntaxCache());

        _repo.WriteFile("a.cs", text.Replace("int value2 = 2;", "int value2 = 20;", StringComparison.Ordinal));
        await LoadShownAsync(loader);
        var first = highlighter.Parses;
        _repo.WriteFile("a.cs", File.ReadAllText(Path.Combine(_repo.RepoPath, "a.cs")) + "int added = 31;\n");
        var colors = await LoadShownAsync(loader);

        Assert.Equal(2, first);
        Assert.Equal(1, highlighter.Parses - first);
        Assert.False(colors.Old!.SpansFor(30, "int value30 = 30;").IsEmpty);
    }

    [Fact]
    public async Task ResultOfAnOldSizeLimit_IsNotCached()
    {
        _repo.WriteFile("a.cs", "int a = 1;\n");
        var highlighter = new ChangingHighlighter(new TextMateHighlighter(_ => { }, HighlightFixture.NoTimeLimit));
        var loader = new SyntaxLoader(highlighter, new TextMateThemes(_ => { }), new SyntaxCache());
        highlighter.DuringTheParse = () => loader.MaxFileBytes = 1024;
        var source = SyntaxFileSource.Untracked(_repo.RepoPath, "a.cs");

        await loader.LoadAsync(Repository(), source, 0, 1, default, TestContext.Current.CancellationToken);
        await loader.LoadAsync(Repository(), source, 0, 1, default, TestContext.Current.CancellationToken);
        await loader.LoadAsync(Repository(), source, 0, 1, default, TestContext.Current.CancellationToken);

        Assert.Equal(2, highlighter.Parses);
    }

    [Fact]
    public async Task ResultThatTheTimeLimitCut_IsNotCached()
    {
        _repo.WriteFile("a.cs", "int a = 1;\nint b = 2;\n");
        var highlighter = new CutHighlighter(new TextMateHighlighter(_ => { }, HighlightFixture.NoTimeLimit));
        var loader = new SyntaxLoader(highlighter, new TextMateThemes(_ => { }), new SyntaxCache());
        var source = SyntaxFileSource.Untracked(_repo.RepoPath, "a.cs");

        var cut = await loader.LoadAsync(Repository(), source, 0, 2, default, TestContext.Current.CancellationToken);
        await loader.LoadAsync(Repository(), source, 0, 2, default, TestContext.Current.CancellationToken);

        Assert.False(cut.New!.SpansFor(1, "int a = 1;").IsEmpty);
        Assert.Equal(2, highlighter.Parses);
    }

    [Theory]
    [InlineData(100, false)]
    [InlineData(1024 * 1024 + 1, true)]
    public async Task ALargeFile_IsReported_FromGitAndFromDisk(int bytes, bool large)
    {
        var content = "//" + new string('x', bytes - 3) + "\n";
        Commit("a.cs", content);
        _repo.WriteFile("a.cs", content.Replace('x', 'y'));
        var file = await ReadWorkingAsync(staged: false);
        var reported = 0;
        var loader = Loader();
        var both = SyntaxFileSource.FromChange(file, staged: false, _repo.RepoPath)!;

        // One side at a time: the blob, and then the file on disk.
        await loader.LoadAsync(Repository(), both with { New = null }, 1, 0, () => reported++, TestContext.Current.CancellationToken);
        Assert.Equal(large ? 1 : 0, reported);
        await loader.LoadAsync(Repository(), both with { Old = null }, 0, 1, () => reported++, TestContext.Current.CancellationToken);
        Assert.Equal(large ? 2 : 0, reported);

        // Cached colors are ready at once.
        await loader.LoadAsync(Repository(), both, 1, 1, () => reported++, TestContext.Current.CancellationToken);
        Assert.Equal(large ? 2 : 0, reported);
    }

    [Fact]
    public async Task ClearCache_MakesTheNextLoadReadAgain()
    {
        Commit("a.cs", "int before = 1;\n");
        _repo.WriteFile("a.cs", "int after = 2;\n");
        var file = await ReadWorkingAsync(staged: false);
        var source = SyntaxFileSource.FromChange(file, staged: false, _repo.RepoPath)!;
        var loader = Loader();
        await loader.LoadAsync(Repository(), source, 1, 1, cancellationToken: TestContext.Current.CancellationToken);

        loader.ClearCache();
        await loader.LoadAsync(Repository(), source, 1, 1, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(2, _log.Entries.Count);
    }

    private static SyntaxLoader Loader() => new(
        new TextMateHighlighter(_ => { }, HighlightFixture.NoTimeLimit),
        new TextMateThemes(_ => { }),
        new SyntaxCache());

    // The log has only the commands of the loader.
    private SyntaxRepository Repository() => new(_repo.RepoPath, new GitRunner(_repo.Runner.ExecutablePath, _log));

    private void Commit(string path, string content)
    {
        _repo.WriteFile(path, content);
        _repo.Commit("Change");
    }

    private async Task<DiffFile> ReadWorkingAsync(bool staged) =>
        Assert.Single(await new DiffParser(_repo.Runner).ReadWorkingDiffAsync(_repo.RepoPath, staged: staged));

    private async Task<(DiffFile File, SyntaxFileColors Colors)> LoadWorkingAsync(bool staged)
    {
        var file = await ReadWorkingAsync(staged);
        return (file, await LoadAsync(SyntaxFileSource.FromChange(file, staged, _repo.RepoPath)!));
    }

    private Task<SyntaxFileColors> LoadAsync(SyntaxFileSource source) =>
        Loader().LoadAsync(Repository(), source, 100, 100, default);

    // Asks for the lines that the diff shows, as the app does.
    private async Task<SyntaxFileColors> LoadShownAsync(SyntaxLoader loader)
    {
        var file = await ReadWorkingAsync(staged: false);
        var rows = file.Hunks.SelectMany(hunk => hunk.Lines).ToList();
        return await loader.LoadAsync(
            Repository(),
            SyntaxFileSource.FromChange(file, staged: false, _repo.RepoPath)!,
            rows.Max(row => row.OldNo ?? 0),
            rows.Max(row => row.NewNo ?? 0),
            default);
    }

    private static DiffLine Row(DiffFile file, DiffLineKind kind) =>
        file.Hunks.SelectMany(hunk => hunk.Lines).First(line => line.Kind == kind);

    /// <summary>Does something while the parse runs.</summary>
    private sealed class ChangingHighlighter(ISyntaxHighlighter inner) : ISyntaxHighlighter
    {
        public int Parses { get; private set; }

        public Action? DuringTheParse { get; set; }

        public int MaxFileBytes
        {
            get => inner.MaxFileBytes;
            set => inner.MaxFileBytes = value;
        }

        public bool CanHighlight(string path) => inner.CanHighlight(path);

        public string? LanguageOf(string path) => inner.LanguageOf(path);

        public HighlightedFile Highlight(string path, IReadOnlyList<string> lines, CancellationToken cancellationToken)
        {
            Parses++;
            DuringTheParse?.Invoke();
            return inner.Highlight(path, lines, cancellationToken);
        }
    }

    /// <summary>Gives only the first line, like a parse that a slow second line stopped.</summary>
    private sealed class CutHighlighter(ISyntaxHighlighter inner) : ISyntaxHighlighter
    {
        public int Parses { get; private set; }

        public int MaxFileBytes
        {
            get => inner.MaxFileBytes;
            set => inner.MaxFileBytes = value;
        }

        public bool CanHighlight(string path) => inner.CanHighlight(path);

        public string? LanguageOf(string path) => inner.LanguageOf(path);

        public HighlightedFile Highlight(string path, IReadOnlyList<string> lines, CancellationToken cancellationToken)
        {
            Parses++;
            return inner.Highlight(path, lines.Take(1).ToArray(), cancellationToken);
        }
    }
}
