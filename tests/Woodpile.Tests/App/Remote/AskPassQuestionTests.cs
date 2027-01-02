using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class AskPassQuestionTests
{
    private const string HostKeyPrompt =
        "The authenticity of host 'github.com (140.82.121.4)' can't be established.\n"
        + "ED25519 key fingerprint is SHA256:+DiY3wvvV6TuJJhbpZisF/zLDA0zPMSvHdkr4UvCOqU.\n"
        + "This key is not known by any other names.\n"
        + "Are you sure you want to continue connecting (yes/no/[fingerprint])? ";

    [Theory]
    [InlineData("Username for 'https://example.invalid': ", AskPassKind.Username)]
    [InlineData("Username for 'https://password.example.invalid': ", AskPassKind.Username)]
    [InlineData("Password for 'https://me@example.invalid': ", AskPassKind.Password)]
    [InlineData("me@example.invalid's password: ", AskPassKind.Password)]
    [InlineData("(me@example.invalid) Password: ", AskPassKind.Password)]
    [InlineData("Enter passphrase for key '/home/me/.ssh/id_password': ", AskPassKind.Passphrase)]
    [InlineData("Enter passphrase for \"C:/keys/id_ed25519\": ", AskPassKind.Passphrase)]
    [InlineData(HostKeyPrompt, AskPassKind.HostKey)]
    [InlineData("(me@example.invalid) Verification code: ", AskPassKind.Other)]
    [InlineData("Warning: the ED25519 host key for 'h' differs from the key for the IP address '1.2.3.4'\nAre you sure you want to continue connecting (yes/no)? ", AskPassKind.HostKey)]
    [InlineData("(me@example.invalid) Are you sure you want to continue connecting (yes/no)? ", AskPassKind.Other)]
    [InlineData("The authenticity of host 'h' can't be established. Are you sure you want to continue connecting (yes/no)? Type your password: ", AskPassKind.Password)]
    [InlineData("", AskPassKind.Other)]
    public void Parse_FindsTheKind(string prompt, AskPassKind kind) =>
        Assert.Equal(kind, AskPassQuestion.Parse("repo", prompt).Kind);

    [Theory]
    [InlineData("https://me@\u202Emoc.buhtig\u202C.evil.invalid", "https://me@\uFFFDmoc.buhtig\uFFFD.evil.invalid")]
    [InlineData("a\u200Fb\u2066c\u0007d\u001Be\tf\u2028g", "a\uFFFDb\uFFFDc\uFFFDd\uFFFDe\uFFFDf\uFFFDg")]
    [InlineData("two\r\nlines", "two\nlines")]
    public void Parse_ShowsHiddenCharacters(string prompt, string shown) =>
        Assert.Equal(shown, AskPassQuestion.Parse("repo", prompt).Text);

    [Fact]
    public void RepositoryName_ReplacesTheFolderNameInTheTitle()
    {
        var question = AskPassQuestion.Parse(Path.Combine("work", "api", ".git"), "Password for 'https://example.invalid': ");

        Assert.Equal(Path.Combine("work", "api"), question.Folder);
        Assert.Equal("Sign in: Orders API", question.WithRepositoryName("Orders API").Title);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void EmptyRepositoryName_KeepsTheFolderName(string? name) =>
        Assert.Equal("api", AskPassQuestion.Parse("api", "Password: ").WithRepositoryName(name).Repository);

    [Fact]
    public void RepositoryName_ShowsHiddenCharacters()
    {
        const char rightToLeftOverride = (char)0x202E;
        const char replacement = (char)0xFFFD;

        var question = AskPassQuestion.Parse("api", "Password: ").WithRepositoryName($"a{rightToLeftOverride}b");

        Assert.Equal($"a{replacement}b", question.Repository);
    }

    [Fact]
    public void Parse_KeepsTheWholeHostKeyQuestion() =>
        Assert.Equal(HostKeyPrompt.Trim(), AskPassQuestion.Parse("repo", HostKeyPrompt).Text);

    [Fact]
    public void IsSecret_IsOffOnlyForAUserName()
    {
        Assert.False(AskPassQuestion.Parse("repo", "Username for 'https://example.invalid': ").IsSecret);
        Assert.True(AskPassQuestion.Parse("repo", "Password for 'https://example.invalid': ").IsSecret);
        Assert.True(AskPassQuestion.Parse("repo", "PIN: ").IsSecret);
    }

    [Theory]
    [InlineData("harbor notes")]
    [InlineData("harbor notes/")]
    [InlineData("harbor notes/.git")]
    public void Title_NamesTheRepository(string folder) =>
        Assert.Equal("Sign in: harbor notes", AskPassQuestion.Parse(Path.Combine(Path.GetTempPath(), folder), "Password: ").Title);
}
