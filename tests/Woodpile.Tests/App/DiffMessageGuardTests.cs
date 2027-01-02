using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

public sealed class DiffMessageGuardTests
{
    // Side by side shows a context line in both columns, so a message would be there twice.
    [Fact]
    public void Messages_AreNotContextLines()
    {
        var found = Directory.EnumerateFiles(Path.Combine(RepositoryRoot.Locate(), "src"), "*.cs", SearchOption.AllDirectories)
            .Where(file => File.ReadAllText(file).Contains("DiffLineKind.Context, null, null", StringComparison.Ordinal))
            .Select(Path.GetFileName);

        Assert.Empty(found);
    }
}
