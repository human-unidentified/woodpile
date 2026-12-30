using System.Text.Json;
using Woodpile.App;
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
    [InlineData(RewriteAction.Reword, "reword")]
    [InlineData(RewriteAction.Fixup, "fixup")]
    [InlineData(RewriteAction.Drop, "drop")]
    public void ApplySequencePlan_ReplacesPickOfTargetCommit(RewriteAction action, string word)
    {
        var todo = WriteTodo("pick 1111111 First\npick 1234567 Second\npick 2222222 Third\n");

        var applied = RewriteOps.ApplySequencePlan(todo, new RewritePlan(Sha, action));

        Assert.True(applied);
        Assert.Equal(
            $"pick 1111111 First\n{word} 1234567 Second\npick 2222222 Third\n",
            File.ReadAllText(todo));
    }

    [Fact]
    public void ApplySequencePlan_AbbreviatedAndFullPick_WritesFullWord()
    {
        var todo = WriteTodo("p 1111111 First\np 1234567 Second\n");
        Assert.True(RewriteOps.ApplySequencePlan(todo, new RewritePlan(Sha, RewriteAction.Drop)));
        Assert.Equal("p 1111111 First\ndrop 1234567 Second\n", File.ReadAllText(todo));

        todo = WriteTodo("pick 1111111 First\npick 1234567 Second\n");
        Assert.True(RewriteOps.ApplySequencePlan(todo, new RewritePlan(Sha, RewriteAction.Drop)));
        Assert.Equal("pick 1111111 First\ndrop 1234567 Second\n", File.ReadAllText(todo));
    }

    [Fact]
    public void ApplySequencePlan_AbbreviatedPickWithCrLf_KeepsLineEndings()
    {
        var todo = WriteTodo("p 1111111 First\r\np 1234567 Second\r\np 2222222 Third\r\n");

        Assert.True(RewriteOps.ApplySequencePlan(todo, new RewritePlan(Sha, RewriteAction.Reword)));

        Assert.Equal("p 1111111 First\r\nreword 1234567 Second\r\np 2222222 Third\r\n", File.ReadAllText(todo));
    }

    [Fact]
    public void ApplySequencePlan_KeepsCrLfLineEndings()
    {
        var todo = WriteTodo("pick 1111111 First\r\npick 1234567 Second\r\npick 2222222 Third\r\n");

        var applied = RewriteOps.ApplySequencePlan(todo, new RewritePlan(Sha, RewriteAction.Drop));

        Assert.True(applied);
        Assert.Equal(
            "pick 1111111 First\r\ndrop 1234567 Second\r\npick 2222222 Third\r\n",
            File.ReadAllText(todo));
    }

    [Fact]
    public void ApplySequencePlan_CrLfLineWithoutSubject_KeepsLineEnding()
    {
        var todo = WriteTodo("pick 1234567\r\npick 2222222\r\n");

        var applied = RewriteOps.ApplySequencePlan(todo, new RewritePlan(Sha, RewriteAction.Reword));

        Assert.True(applied);
        Assert.Equal("reword 1234567\r\npick 2222222\r\n", File.ReadAllText(todo));
    }

    [Fact]
    public void ApplySequencePlan_IndentedLine_KeepsIndent()
    {
        var todo = WriteTodo("pick 1111111 First\n  pick 1234567 Second\n");

        var applied = RewriteOps.ApplySequencePlan(todo, new RewritePlan(Sha, RewriteAction.Fixup));

        Assert.True(applied);
        Assert.Equal("pick 1111111 First\n  fixup 1234567 Second\n", File.ReadAllText(todo));
    }

    [Fact]
    public void ApplySequencePlan_ShortShaWithTabBeforeSubject_KeepsSubject()
    {
        var todo = WriteTodo("pick 1234\tSecond subject\n");

        var applied = RewriteOps.ApplySequencePlan(todo, new RewritePlan(Sha, RewriteAction.Reword));

        Assert.True(applied);
        Assert.Equal("reword 1234\tSecond subject\n", File.ReadAllText(todo));
    }

    [Fact]
    public void ApplySequencePlan_ShaMatchIgnoresCase()
    {
        var todo = WriteTodo("pick ABCDEF1 Second\n");

        var applied = RewriteOps.ApplySequencePlan(todo, new RewritePlan("abcdef1234567890", RewriteAction.Drop));

        Assert.True(applied);
        Assert.Equal("drop ABCDEF1 Second\n", File.ReadAllText(todo));
    }

    [Fact]
    public void ApplySequencePlan_ChangesOnlyFirstMatch()
    {
        var todo = WriteTodo("pick 1234567 Second\npick 1234567 Second again\n");

        RewriteOps.ApplySequencePlan(todo, new RewritePlan(Sha, RewriteAction.Drop));

        Assert.Equal("drop 1234567 Second\npick 1234567 Second again\n", File.ReadAllText(todo));
    }

    [Fact]
    public void ApplySequencePlan_NoMatchingCommit_ReturnsFalseAndKeepsFile()
    {
        const string original = "pick 1111111 First\npick 2222222 Third\n";
        var todo = WriteTodo(original);

        var applied = RewriteOps.ApplySequencePlan(todo, new RewritePlan(Sha, RewriteAction.Drop));

        Assert.False(applied);
        Assert.Equal(original, File.ReadAllText(todo));
    }

    [Fact]
    public void ApplySequencePlan_ShaShorterThanFourCharacters_DoesNotMatch()
    {
        const string original = "pick 123 Second\n";
        var todo = WriteTodo(original);

        var applied = RewriteOps.ApplySequencePlan(todo, new RewritePlan(Sha, RewriteAction.Drop));

        Assert.False(applied);
        Assert.Equal(original, File.ReadAllText(todo));
    }

    [Fact]
    public void ApplySequencePlan_IgnoresCommentsAndOtherCommands()
    {
        const string original = "# pick 1234567 Second\nexec echo 1234567\nlabel onto\n";
        var todo = WriteTodo(original);

        var applied = RewriteOps.ApplySequencePlan(todo, new RewritePlan(Sha, RewriteAction.Drop));

        Assert.False(applied);
        Assert.Equal(original, File.ReadAllText(todo));
    }

    [Fact]
    public void ApplySequencePlan_InvalidActionValue_ReturnsFalse()
    {
        const string original = "pick 1234567 Second\n";
        var todo = WriteTodo(original);

        var applied = RewriteOps.ApplySequencePlan(todo, new RewritePlan(Sha, (RewriteAction)99));

        Assert.False(applied);
        Assert.Equal(original, File.ReadAllText(todo));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void ApplySequencePlan_BlankPath_ReturnsFalse(string path)
    {
        Assert.False(RewriteOps.ApplySequencePlan(path, new RewritePlan(Sha, RewriteAction.Drop)));
    }

    [Fact]
    public void ApplySequencePlan_MissingFile_ReturnsFalse()
    {
        var missing = Path.Combine(_directory, "missing-todo");

        Assert.False(RewriteOps.ApplySequencePlan(missing, new RewritePlan(Sha, RewriteAction.Drop)));
    }

    [Fact]
    public void ApplySequencePlan_TodoWithCyrillicSubject_KeepsText()
    {
        var todo = WriteTodo("pick 1234567 Исправить ошибку\n");

        RewriteOps.ApplySequencePlan(todo, new RewritePlan(Sha, RewriteAction.Reword));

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

    [Theory]
    [InlineData(RewriteAction.Reword, "reword")]
    [InlineData(RewriteAction.Fixup, "fixup")]
    [InlineData(RewriteAction.Drop, "drop")]
    public void Plan_RoundTripsThroughJson(RewriteAction action, string word)
    {
        var plan = new RewritePlan(Sha, action);

        var json = RewriteOps.SerializePlan(plan);

        Assert.Equal($"{{\"sha\":\"{Sha}\",\"action\":\"{word}\"}}", json);
        Assert.Equal(plan, RewriteOps.DeserializePlan(json));
    }

    [Fact]
    public void DeserializePlan_ReadsCamelCaseProperties()
    {
        var plan = RewriteOps.DeserializePlan("{\"sha\":\"abc1234\",\"action\":\"drop\"}");

        Assert.Equal(new RewritePlan("abc1234", RewriteAction.Drop), plan);
    }

    [Fact]
    public void DeserializePlan_UnknownAction_Throws()
    {
        var exception = Assert.Throws<JsonException>(
            () => RewriteOps.DeserializePlan("{\"sha\":\"abc1234\",\"action\":\"squash\"}"));

        Assert.Contains("squash", exception.Message);
    }

    [Fact]
    public void DeserializePlan_MissingAction_ThrowsAndLeavesTodoUnchanged()
    {
        const string original = "pick 1234567 Second\n";
        var todo = WriteTodo(original);

        var exception = Assert.Throws<JsonException>(
            () => RewriteOps.DeserializePlan($"{{\"sha\":\"{Sha}\"}}"));

        Assert.Contains("action", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(original, File.ReadAllText(todo));
    }

    [Fact]
    public void DeserializePlan_MissingSha_Throws()
    {
        var exception = Assert.Throws<JsonException>(
            () => RewriteOps.DeserializePlan("{\"action\":\"drop\"}"));

        Assert.Contains("sha", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SequenceEdit_MissingAction_ReturnsFailureAndKeepsTodo()
    {
        const string original = "pick 1234567 Second\n";
        var todo = WriteTodo(original);
        var previous = Environment.GetEnvironmentVariable("WOODPILE_REBASE_PLAN");
        try
        {
            Environment.SetEnvironmentVariable("WOODPILE_REBASE_PLAN", $"{{\"sha\":\"{Sha}\"}}");

            var handled = CliMode.TryRun(["--seq-edit", todo], out var exitCode);

            Assert.True(handled);
            Assert.Equal(1, exitCode);
            Assert.Equal(original, File.ReadAllText(todo));
        }
        finally
        {
            Environment.SetEnvironmentVariable("WOODPILE_REBASE_PLAN", previous);
        }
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
