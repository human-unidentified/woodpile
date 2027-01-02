using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

public sealed class RebaseTodoTests : IDisposable
{
    private const string A = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string B = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
    private const string C = "cccccccccccccccccccccccccccccccccccccccc";

    private readonly string _directory = Directory.CreateTempSubdirectory("woodpile-todo-").FullName;

    public void Dispose() => TestDirectory.Delete(_directory);

    [Fact]
    public void Build_Reorder_WritesPicksInPlanOrder()
    {
        var todo = Build(new RebaseStep(B, RebaseAction.Pick), new RebaseStep(A, RebaseAction.Pick));

        Assert.Equal($"pick {B}\npick {A}\n", todo.Text);
        Assert.Empty(todo.MessageFiles);
    }

    [Fact]
    public void Build_Group_SetsMessageAfterLastFixup()
    {
        var todo = Build(
            new RebaseStep(A, RebaseAction.Pick),
            new RebaseStep(B, RebaseAction.Fixup),
            new RebaseStep(C, RebaseAction.Fixup, "All"));

        Assert.Equal(
            $"label woodpile-1\npick {A}\nfixup {B}\nfixup {C}\n"
            + "exec test \"$(git rev-parse -q --verify HEAD^)\" != \"$(git rev-parse refs/rewritten/woodpile-1)\""
            + " || git -c i18n.commitEncoding=UTF-8 commit --amend --only --allow-empty --cleanup=whitespace -F '/repo/it'\\''s here/3.txt'\n",
            todo.Text);
        Assert.Equal(("/repo/it's here/3.txt", "All"), Assert.Single(todo.MessageFiles));
    }

    [Fact]
    public void Build_Drop_WritesNoMessage()
    {
        var todo = Build(new RebaseStep(A, RebaseAction.Pick), new RebaseStep(B, RebaseAction.Drop, "Ignored"));

        Assert.Equal($"pick {A}\ndrop {B}\n", todo.Text);
        Assert.Empty(todo.MessageFiles);
    }

    [Fact]
    public void Validate_GoodPlan_ReturnsNull()
    {
        Assert.Null(Validate(
            new RebaseStep(A, RebaseAction.Drop), new RebaseStep(C, RebaseAction.Pick), new RebaseStep(B, RebaseAction.Fixup, "x")));
    }

    [Fact]
    public void Validate_BadPlans_ReturnReason()
    {
        var pickA = new RebaseStep(A, RebaseAction.Pick);
        var pickB = new RebaseStep(B, RebaseAction.Pick);
        var pickC = new RebaseStep(C, RebaseAction.Pick);

        Assert.Contains("twice", Validate(pickA, pickB, pickB));
        Assert.Contains("changed", Validate(pickA, pickB));
        Assert.Contains("at least one", Validate(
            pickA with { Action = RebaseAction.Drop }, pickB with { Action = RebaseAction.Drop }, pickC with { Action = RebaseAction.Drop }));
        Assert.Contains("no previous", Validate(pickA with { Action = RebaseAction.Drop }, pickB with { Action = RebaseAction.Fixup }, pickC));
        Assert.Contains("Write", Validate(pickA, pickB with { Message = " \n" }, pickC));
        Assert.Contains("Replace", Validate(pickA, pickB with { Message = "a" + (char)0xFFFD }, pickC));
    }

    [Theory]
    [InlineData("pick aaaaaaa First\npick bbbbbbb Second\n\n# Rebase\n", true)]
    [InlineData("p aaaaaaa First\np bbbbbbb Second\n", true)]
    [InlineData("pick aaaaaaa First\npick bbbbbbb Second\npick ccccccc New\n", false)]
    [InlineData("pick aaaaaaa First\npick ccccccc Other\n", false)]
    [InlineData("noop\n", false)]
    public void Replace_ChangesTodoOnlyForSameCommits(string original, bool expected)
    {
        var todo = Path.Combine(_directory, "todo");
        var planned = Path.Combine(_directory, "planned");
        File.WriteAllText(todo, original);
        var text = $"pick {B}\ndrop {A}\n";
        File.WriteAllText(planned, text);

        Assert.Equal(expected, RebaseTodoWriter.Replace(todo, planned));
        Assert.Equal(expected ? text : original, File.ReadAllText(todo));
    }

    private static RebaseTodo Build(params RebaseStep[] steps) =>
        RebaseTodoWriter.Build(new RebasePlan("base", steps), "/repo/it's here");

    private static string? Validate(params RebaseStep[] steps) =>
        RebaseTodoWriter.Validate(new RebasePlan("base", steps), [A, B, C]);
}
