using System.Text.Json;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;

using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

public sealed class RewriteEditorTests : IDisposable
{
    private const string Sha = "1234567890abcdef1234567890abcdef12345678";

    private readonly string _directory = Directory.CreateTempSubdirectory("woodpile-editor-").FullName;

    public void Dispose() => TestDirectory.Delete(_directory);

    [Theory]
    [InlineData("reword")]
    [InlineData("fixup")]
    [InlineData("drop")]
    public void ApplySequencePlan_ReplacesPickOfTargetCommit(string action)
    {
        var todo = WriteTodo("pick 1111111 First\npick 1234567 Second\npick 2222222 Third\n");

        var applied = RewriteOps.ApplySequencePlan(todo, new RewritePlan(Sha, action));

        Assert.True(applied);
        Assert.Equal(
            $"pick 1111111 First\n{action} 1234567 Second\npick 2222222 Third\n",
            File.ReadAllText(todo));
    }

    [Fact]
    public void ApplySequencePlan_AbbreviatedAndFullPick_WritesFullWord()
    {
        var todo = WriteTodo("p 1111111 First\np 1234567 Second\n");
        Assert.True(RewriteOps.ApplySequencePlan(todo, new RewritePlan(Sha, "drop")));
        Assert.Equal("p 1111111 First\ndrop 1234567 Second\n", File.ReadAllText(todo));

        todo = WriteTodo("pick 1111111 First\npick 1234567 Second\n");
        Assert.True(RewriteOps.ApplySequencePlan(todo, new RewritePlan(Sha, "drop")));
        Assert.Equal("pick 1111111 First\ndrop 1234567 Second\n", File.ReadAllText(todo));
    }

    [Fact]
    public void ApplySequencePlan_AbbreviatedPickWithCrLf_KeepsLineEndings()
    {
        var todo = WriteTodo("p 1111111 First\r\np 1234567 Second\r\np 2222222 Third\r\n");

        Assert.True(RewriteOps.ApplySequencePlan(todo, new RewritePlan(Sha, "reword")));

        Assert.Equal("p 1111111 First\r\nreword 1234567 Second\r\np 2222222 Third\r\n", File.ReadAllText(todo));
    }

    [Fact]
    public void ApplySequencePlan_KeepsCrLfLineEndings()
    {
        var todo = WriteTodo("pick 1111111 First\r\npick 1234567 Second\r\npick 2222222 Third\r\n");

        var applied = RewriteOps.ApplySequencePlan(todo, new RewritePlan(Sha, "drop"));

        Assert.True(applied);
        Assert.Equal(
            "pick 1111111 First\r\ndrop 1234567 Second\r\npick 2222222 Third\r\n",
            File.ReadAllText(todo));
    }

    [Fact]
    public void ApplySequencePlan_CrLfLineWithoutSubject_KeepsLineEnding()
    {
        var todo = WriteTodo("pick 1234567\r\npick 2222222\r\n");

        var applied = RewriteOps.ApplySequencePlan(todo, new RewritePlan(Sha, "reword"));

        Assert.True(applied);
        Assert.Equal("reword 1234567\r\npick 2222222\r\n", File.ReadAllText(todo));
    }

    [Fact]
    public void ApplySequencePlan_IndentedLine_KeepsIndent()
    {
        var todo = WriteTodo("pick 1111111 First\n  pick 1234567 Second\n");

        var applied = RewriteOps.ApplySequencePlan(todo, new RewritePlan(Sha, "fixup"));

        Assert.True(applied);
        Assert.Equal("pick 1111111 First\n  fixup 1234567 Second\n", File.ReadAllText(todo));
    }

    [Fact]
    public void ApplySequencePlan_ShortShaWithTabBeforeSubject_KeepsSubject()
    {
        var todo = WriteTodo("pick 1234\tSecond subject\n");

        var applied = RewriteOps.ApplySequencePlan(todo, new RewritePlan(Sha, "reword"));

        Assert.True(applied);
        Assert.Equal("reword 1234\tSecond subject\n", File.ReadAllText(todo));
    }

    [Fact]
    public void ApplySequencePlan_ShaMatchIgnoresCase()
    {
        var todo = WriteTodo("pick ABCDEF1 Second\n");

        var applied = RewriteOps.ApplySequencePlan(todo, new RewritePlan("abcdef1234567890", "drop"));

        Assert.True(applied);
        Assert.Equal("drop ABCDEF1 Second\n", File.ReadAllText(todo));
    }

    [Fact]
    public void ApplySequencePlan_ChangesOnlyFirstMatch()
    {
        var todo = WriteTodo("pick 1234567 Second\npick 1234567 Second again\n");

        RewriteOps.ApplySequencePlan(todo, new RewritePlan(Sha, "drop"));

        Assert.Equal("drop 1234567 Second\npick 1234567 Second again\n", File.ReadAllText(todo));
    }

    [Fact]
    public void ApplySequencePlan_NoMatchingCommit_ReturnsFalseAndKeepsFile()
    {
        const string original = "pick 1111111 First\npick 2222222 Third\n";
        var todo = WriteTodo(original);

        var applied = RewriteOps.ApplySequencePlan(todo, new RewritePlan(Sha, "drop"));

        Assert.False(applied);
        Assert.Equal(original, File.ReadAllText(todo));
    }

    [Fact]
    public void ApplySequencePlan_ShaShorterThanFourCharacters_DoesNotMatch()
    {
        const string original = "pick 123 Second\n";
        var todo = WriteTodo(original);

        var applied = RewriteOps.ApplySequencePlan(todo, new RewritePlan(Sha, "drop"));

        Assert.False(applied);
        Assert.Equal(original, File.ReadAllText(todo));
    }

    [Fact]
    public void ApplySequencePlan_IgnoresCommentsAndOtherCommands()
    {
        const string original = "# pick 1234567 Second\nexec echo 1234567\nlabel onto\n";
        var todo = WriteTodo(original);

        var applied = RewriteOps.ApplySequencePlan(todo, new RewritePlan(Sha, "drop"));

        Assert.False(applied);
        Assert.Equal(original, File.ReadAllText(todo));
    }

    [Fact]
    public void ApplySequencePlan_UnsupportedAction_ReturnsFalse()
    {
        const string original = "pick 1234567 Second\n";
        var todo = WriteTodo(original);

        var applied = RewriteOps.ApplySequencePlan(todo, new RewritePlan(Sha, "squash"));

        Assert.False(applied);
        Assert.Equal(original, File.ReadAllText(todo));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void ApplySequencePlan_BlankPath_ReturnsFalse(string path)
    {
        Assert.False(RewriteOps.ApplySequencePlan(path, new RewritePlan(Sha, "drop")));
    }

    [Fact]
    public void ApplySequencePlan_MissingFile_ReturnsFalse()
    {
        var missing = Path.Combine(_directory, "missing-todo");

        Assert.False(RewriteOps.ApplySequencePlan(missing, new RewritePlan(Sha, "drop")));
    }

    [Fact]
    public void ApplySequencePlan_TodoWithCyrillicSubject_KeepsText()
    {
        var todo = WriteTodo("pick 1234567 Исправить ошибку\n");

        RewriteOps.ApplySequencePlan(todo, new RewritePlan(Sha, "reword"));

        Assert.Equal("reword 1234567 Исправить ошибку\n", File.ReadAllText(todo));
    }

    [Fact]
    public void CopyMessageFile_CopiesTextAsUtf8WithoutBom()
    {
        var source = Path.Combine(_directory, "source.txt");
        var target = Path.Combine(_directory, "target.txt");
        File.WriteAllText(source, "Новый заголовок\n\n#123 body\n");
        File.WriteAllText(target, "old");

        RewriteOps.CopyMessageFile(target, source);

        Assert.Equal("Новый заголовок\n\n#123 body\n", File.ReadAllText(target));
        Assert.NotEqual(0xEF, File.ReadAllBytes(target)[0]);
    }

    [Theory]
    [InlineData("", "source")]
    [InlineData("target", " ")]
    public void CopyMessageFile_BlankPath_Throws(string target, string source)
    {
        Assert.Throws<ArgumentException>(() => RewriteOps.CopyMessageFile(target, source));
    }

    [Fact]
    public void CopyMessageFile_MissingSource_Throws()
    {
        var target = Path.Combine(_directory, "target.txt");

        Assert.Throws<FileNotFoundException>(
            () => RewriteOps.CopyMessageFile(target, Path.Combine(_directory, "missing.txt")));
    }

    [Fact]
    public void Plan_RoundTripsThroughJson()
    {
        var json = RewriteOps.SerializePlan(new RewritePlan(Sha, "reword"));

        Assert.Equal(new RewritePlan(Sha, "reword"), RewriteOps.DeserializePlan(json));
    }

    [Fact]
    public void DeserializePlan_ReadsCamelCaseProperties()
    {
        var plan = RewriteOps.DeserializePlan("{\"sha\":\"abc1234\",\"action\":\"drop\"}");

        Assert.Equal(new RewritePlan("abc1234", "drop"), plan);
    }

    [Fact]
    public void DeserializePlan_InvalidJson_Throws()
    {
        Assert.Throws<JsonException>(() => RewriteOps.DeserializePlan("not json"));
    }

    [Fact]
    public void DeserializePlan_NullLiteral_ReturnsNull()
    {
        Assert.Null(RewriteOps.DeserializePlan("null"));
    }

    [Fact]
    public void FormatEditorCommand_QuotesPathWithSpacesAndUsesForwardSlashes()
    {
        var command = RewriteOps.FormatEditorCommand(@"C:\Program Files\Woodpile\Woodpile.exe", "--seq-edit");

        Assert.Equal("\"C:/Program Files/Woodpile/Woodpile.exe\" --seq-edit", command);
    }

    [Fact]
    public void FormatEditorCommand_UnixPath_IsUnchanged()
    {
        var command = RewriteOps.FormatEditorCommand("/opt/woodpile app/Woodpile", "--msg-edit");

        Assert.Equal("\"/opt/woodpile app/Woodpile\" --msg-edit", command);
    }

    private string WriteTodo(string content)
    {
        var path = Path.Combine(_directory, "git-rebase-todo");
        File.WriteAllText(path, content);
        return path;
    }
}
