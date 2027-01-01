using Woodpile.App.Highlighting.TextMate;
using Woodpile.App.ViewModels.Syntax;
using Woodpile.Git.Model;
using Woodpile.Git.Running;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.App.Highlighting;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App.Syntax;

[Trait("Category", "Integration")]
public sealed class SyntaxServiceFileGitTests : IDisposable
{
    private readonly TempRepo _repo = new();
    private readonly InlineUiDispatcher _ui = new();
    private readonly MemoryCommandLog _log = new();
    private readonly List<string> _warnings = [];

    public void Dispose() => _repo.Dispose();

    [Fact]
    public async Task LoadBlob_RealLoader_ReusesTheCacheForTheSameOidAndLanguage()
    {
        _repo.WriteFile("a.cs", "int count = 1;\npublic class A\n{\n}\n");
        _repo.Commit("First");
        var oid = _repo.Run("rev-parse", "HEAD:a.cs").StandardOutput.Trim();
        var service = Service();
        var repository = Repository();

        var first = await service.LoadBlobAsync(repository, "a.cs", oid, 4, TestContext.Current.CancellationToken);
        var commands = _log.Entries.Count;
        var second = await service.LoadBlobAsync(repository, "copy.cs", oid, 4, TestContext.Current.CancellationToken);

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.Equal(commands, _log.Entries.Count);
        Assert.Equal(SyntaxColorAt.Keyword, SyntaxColorAt.Light(first, new DiffLine(DiffLineKind.Context, null, null, "int count = 1;"), 1, "int"));
        Assert.False(first!.SpansFor(1, "int count = 1;").IsEmpty);
        Assert.True(first.SpansFor(1, "int count = 2;").IsEmpty);
        Assert.True(first.SpansFor(2, "public class B").IsEmpty);
        Assert.Equal(SyntaxColorAt.Keyword, SyntaxColorAt.Light(first, new DiffLine(DiffLineKind.Context, null, null, "public class A"), 2, "public"));
    }

    [Fact]
    public async Task LoadBlob_RealLoader_MatchesBomCrlfAndLastLineWithContents()
    {
        var path = Path.Combine(_repo.RepoPath, "bom.cs");
        File.WriteAllBytes(path, [.. System.Text.Encoding.UTF8.Preamble, .. System.Text.Encoding.UTF8.GetBytes("int a = 1;\r\nint b = 2;\r")]);
        _repo.Commit("Bom");
        var oid = _repo.Run("rev-parse", "HEAD:bom.cs").StandardOutput.Trim();
        var service = Service();

        var colors = await service.LoadBlobAsync(Repository(), "bom.cs", oid, 2, TestContext.Current.CancellationToken);

        Assert.NotNull(colors);
        var first = new DiffLine(DiffLineKind.Context, null, null, "int a = 1;");
        var firstWithBom = new DiffLine(DiffLineKind.Context, null, null, "\uFEFFint a = 1;");
        var last = new DiffLine(DiffLineKind.Context, null, null, "int b = 2;\r");
        Assert.Equal(SyntaxColorAt.Keyword, SyntaxColorAt.Light(colors, first, 1, "int"));
        Assert.Equal(SyntaxColorAt.Keyword, SyntaxColorAt.Light(colors, firstWithBom, 1, "int"));
        Assert.Equal(SyntaxColorAt.Keyword, SyntaxColorAt.Light(colors, last, 2, "int"));
        Assert.True(colors!.SpansFor(2, "int b = 3;\r").IsEmpty);
    }

    [Fact]
    public async Task LoadBlob_RealLoader_MatchesLineWithCrBeforeCrlf()
    {
        _repo.WriteFile("crlf.cs", "int a = 1;\r\r\nint b = 2;\r\n");
        _repo.Commit("Cr before crlf");
        var oid = _repo.Run("rev-parse", "HEAD:crlf.cs").StandardOutput.Trim();
        var service = Service();

        var colors = await service.LoadBlobAsync(Repository(), "crlf.cs", oid, 2, TestContext.Current.CancellationToken);

        Assert.NotNull(colors);
        var first = new DiffLine(DiffLineKind.Context, null, null, "int a = 1;\r");
        var second = new DiffLine(DiffLineKind.Context, null, null, "int b = 2;");
        Assert.Equal(SyntaxColorAt.Keyword, SyntaxColorAt.Light(colors, first, 1, "int"));
        Assert.Equal(SyntaxColorAt.Keyword, SyntaxColorAt.Light(colors, second, 2, "int"));
        Assert.False(colors!.SpansFor(1, "int a = 1;\r").IsEmpty);
        Assert.False(colors.SpansFor(1, "int a = 1;\r\r").IsEmpty);
        Assert.True(colors.SpansFor(1, "int a = 2;\r").IsEmpty);
    }

    [Fact]
    public async Task LoadBlob_RealLoader_MatchesBomLineWithCrBeforeCrlf()
    {
        var path = Path.Combine(_repo.RepoPath, "bom-cr.cs");
        File.WriteAllBytes(path, [.. System.Text.Encoding.UTF8.Preamble, .. System.Text.Encoding.UTF8.GetBytes("int a = 1;\r\r\nint b = 2;\r\n")]);
        _repo.Commit("Bom and cr before crlf");
        var oid = _repo.Run("rev-parse", "HEAD:bom-cr.cs").StandardOutput.Trim();
        var service = Service();

        var colors = await service.LoadBlobAsync(Repository(), "bom-cr.cs", oid, 2, TestContext.Current.CancellationToken);

        Assert.NotNull(colors);
        var first = new DiffLine(DiffLineKind.Context, null, null, "int a = 1;\r");
        var second = new DiffLine(DiffLineKind.Context, null, null, "int b = 2;");
        Assert.Equal(SyntaxColorAt.Keyword, SyntaxColorAt.Light(colors, first, 1, "int"));
        Assert.Equal(SyntaxColorAt.Keyword, SyntaxColorAt.Light(colors, second, 2, "int"));
        Assert.True(colors!.SpansFor(1, "int a = 2;\r").IsEmpty);
    }

    [Fact]
    public async Task LoadBlob_RealLoader_UnknownLanguageReadsNoBlob()
    {
        _repo.WriteFile("a.txt", "int count = 1;\n");
        _repo.Commit("First");
        var oid = _repo.Run("rev-parse", "HEAD:a.txt").StandardOutput.Trim();
        var service = Service();

        var colors = await service.LoadBlobAsync(Repository(), "a.txt", oid, 1, TestContext.Current.CancellationToken);

        Assert.Null(colors);
        Assert.Empty(_log.Entries);
    }

    [Fact]
    public async Task LoadBlob_RealLoader_MissingBlobStaysPlain()
    {
        _repo.WriteFile("a.cs", "int count = 1;\n");
        _repo.Commit("First");
        var service = Service();

        var colors = await service.LoadBlobAsync(Repository(), "a.cs", new string('0', 40), 1, TestContext.Current.CancellationToken);

        Assert.Null(colors);
    }

    [Fact]
    public async Task LoadBlob_RealLoader_FileOverTheSizeLimitGetsNoColors()
    {
        _repo.WriteFile("big.cs", "//" + new string('x', (1024 * 1024) + 16) + "\n");
        _repo.Commit("First");
        var oid = _repo.Run("rev-parse", "HEAD:big.cs").StandardOutput.Trim();
        var service = Service();
        var repository = Repository();

        service.Use(SyntaxPreferences.Default with { MaxFileMegabytes = 1 });
        var small = await service.LoadBlobAsync(repository, "big.cs", oid, 1, TestContext.Current.CancellationToken);

        service.Use(SyntaxPreferences.Default with { MaxFileMegabytes = 10 });
        var large = await service.LoadBlobAsync(repository, "big.cs", oid, 1, TestContext.Current.CancellationToken);

        Assert.Null(small);
        Assert.NotNull(large);
    }

    private SyntaxService Service() =>
        new(
            _ui,
            new SyntaxLoader(
                new TextMateHighlighter(_warnings.Add, HighlightFixture.NoTimeLimit),
                new TextMateThemes(_warnings.Add),
                new SyntaxCache()),
            _warnings.Add);

    private SyntaxRepository Repository() =>
        new(_repo.RepoPath, new GitRunner(_repo.Runner.ExecutablePath, _log));
}
