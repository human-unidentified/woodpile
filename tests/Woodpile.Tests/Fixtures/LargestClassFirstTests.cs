namespace Woodpile.Tests.Fixtures;

public sealed class LargestClassFirstTests
{
    [Fact]
    public void CollectionNameOfThisRun_GivesTheTestsOfTheClass()
    {
        var collection = TestContext.Current.TestCollection
            ?? throw new InvalidOperationException("The test runs outside a test collection.");

        Assert.Equal(3, LargestClassFirst.CountTests(collection.TestCollectionDisplayName));
    }

    [Theory]
    [InlineData("Shared collection")]
    [InlineData("Test collection for No.Such.Class (id: 1)")]
    public void OtherCollection_GoesLast(string name) => Assert.Equal(0, LargestClassFirst.CountTests(name));
}
