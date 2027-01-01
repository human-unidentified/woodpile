using System.Reflection;
using Woodpile.Tests.Fixtures;
using Xunit.Sdk;
using Xunit.v3;

[assembly: TestCollectionOrderer(typeof(LargestClassFirst))]

namespace Woodpile.Tests.Fixtures;

/// <summary>
/// Starts the classes with the most tests first. The tests of one class run one after another, so a large class that
/// starts late runs alone at the end while the other threads wait.
/// </summary>
public sealed class LargestClassFirst : ITestCollectionOrderer
{
    private const string ClassPrefix = "Test collection for ";

    public IReadOnlyCollection<TTestCollection> OrderTestCollections<TTestCollection>(
        IReadOnlyCollection<TTestCollection> testCollections)
        where TTestCollection : ITestCollection =>
        testCollections
            .OrderByDescending(collection => CountTests(collection.TestCollectionDisplayName))
            .ThenBy(collection => collection.TestCollectionDisplayName, StringComparer.Ordinal)
            .ToList();

    internal static int CountTests(string collectionName)
    {
        if (!collectionName.StartsWith(ClassPrefix, StringComparison.Ordinal))
        {
            return 0;
        }

        // xUnit adds an id after the class name: "Test collection for <class> (id: <hash>)".
        var className = collectionName[ClassPrefix.Length..].Split(' ')[0];
        var testClass = typeof(LargestClassFirst).Assembly.GetType(className);
        return testClass?.GetMethods()
            .Where(method => method.GetCustomAttributes<FactAttribute>().Any())
            .Sum(method => Math.Max(1, method.GetCustomAttributes<InlineDataAttribute>().Count())) ?? 0;
    }
}
