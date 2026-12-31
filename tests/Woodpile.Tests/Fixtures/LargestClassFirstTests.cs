using Xunit.Abstractions;

namespace Woodpile.Tests.Fixtures;

public sealed class LargestClassFirstTests(ITestOutputHelper output)
{
    [Fact]
    public void CollectionNameOfThisRun_GivesTheTestsOfTheClass()
    {
        var test = (ITest)output.GetType()
            .GetField("test", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .GetValue(output)!;

        Assert.Equal(3, LargestClassFirst.CountTests(test.TestCase.TestMethod.TestClass.TestCollection.DisplayName));
    }

    [Theory]
    [InlineData("Shared collection")]
    [InlineData("Test collection for No.Such.Class (id: 1)")]
    public void OtherCollection_GoesLast(string name) => Assert.Equal(0, LargestClassFirst.CountTests(name));
}
