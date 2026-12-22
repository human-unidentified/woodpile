using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class RecentMessageReplaceTests
{
    [Theory]
    [InlineData("", "Fix bug")]
    [InlineData("  \r\n", "Fix bug")]
    public void EmptyField_NeedsNoQuestion(string current, string recent)
    {
        Assert.False(CommitMessageReplace.NeedsConfirmation(current, recent));
    }

    [Fact]
    public void SameMessage_NeedsNoQuestion()
    {
        Assert.False(CommitMessageReplace.NeedsConfirmation("Fix bug\n\nBody", "Fix bug\r\n\r\nBody\r\n"));
    }

    [Fact]
    public void SameSubjectDifferentBody_AsksQuestion()
    {
        Assert.True(CommitMessageReplace.NeedsConfirmation("Fix bug", "Fix bug\n\nBody"));
    }

    [Fact]
    public void DifferentSubject_AsksQuestion()
    {
        Assert.True(CommitMessageReplace.NeedsConfirmation("Add feature", "Fix bug"));
    }
}
