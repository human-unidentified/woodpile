using Woodpile.Git.Running;

namespace Woodpile.Tests.Git.Running;

public sealed class GitRepositoryVariablesTests
{
    private static readonly string[] AuthorNames = ["GIT_AUTHOR_NAME", "GIT_AUTHOR_EMAIL", "GIT_AUTHOR_DATE"];

    // The rows of the decision table. git sets the three author variables and GIT_INDEX_FILE for a commit
    // hook. A user who sets the author variables in the shell keeps them. GIT_COMMITTER_* always stays.
    [Theory]
    [InlineData(true, true, true, true, true)]
    [InlineData(true, true, false, false, false)]
    [InlineData(true, true, false, true, false)]
    [InlineData(true, true, true, false, false)]
    public void NamesToRemove_FollowsTheHookDecisionTable(
        bool hasAuthorName,
        bool hasAuthorEmail,
        bool hasAuthorDate,
        bool hasIndexFile,
        bool removesAuthor)
    {
        var variables = new Dictionary<string, string?>
        {
            ["GIT_COMMITTER_NAME"] = "Committer",
            ["GIT_COMMITTER_EMAIL"] = "committer@example.invalid",
            ["GIT_COMMITTER_DATE"] = "2026-01-01T00:00:00+00:00",
        };
        if (hasAuthorName)
        {
            variables["GIT_AUTHOR_NAME"] = "Hook Author";
        }

        if (hasAuthorEmail)
        {
            variables["GIT_AUTHOR_EMAIL"] = "hook-author@example.invalid";
        }

        if (hasAuthorDate)
        {
            variables["GIT_AUTHOR_DATE"] = "2026-01-01T00:00:00+00:00";
        }

        if (hasIndexFile)
        {
            variables["GIT_INDEX_FILE"] = "index";
        }

        var expected = GitRepositoryVariables.Names
            .Concat(removesAuthor ? AuthorNames : Array.Empty<string>())
            .ToArray();

        Assert.Equal(expected, GitRepositoryVariables.NamesToRemove(name => variables.GetValueOrDefault(name)));
    }

    [Theory]
    [InlineData(":", true)]
    [InlineData("nano", false)]
    [InlineData("", false)]
    [InlineData(" :", false)]
    [InlineData(null, false)]
    public void IsHookEditorMarker_MatchesOnlyTheGitNoEditorValue(string? value, bool expected)
    {
        Assert.Equal(expected, GitRepositoryVariables.IsHookEditorMarker(value));
    }
}
