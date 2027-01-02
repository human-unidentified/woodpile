namespace Woodpile.Tests.Fixtures;

[Trait("Category", "Integration")]
public sealed class GitTestEnvironmentTests
{
    [Fact]
    public void PersonalIgnoreAndAttributes_AreNotRead()
    {
        using var repo = new TempRepo();

        Assert.EndsWith("/no-ignore", repo.Run("config", "--get", "core.excludesFile").StandardOutput.Trim(), StringComparison.Ordinal);
        Assert.EndsWith("/no-attributes", repo.Run("config", "--get", "core.attributesFile").StandardOutput.Trim(), StringComparison.Ordinal);
    }
}
