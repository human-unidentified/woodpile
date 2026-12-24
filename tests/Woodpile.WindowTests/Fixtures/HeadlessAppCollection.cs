namespace Woodpile.WindowTests.Fixtures;

/// <summary>All window tests are in this collection: they share one UI thread, so they run one after another.</summary>
[CollectionDefinition(Name)]
public sealed class HeadlessAppCollection : ICollectionFixture<HeadlessApp>
{
    public const string Name = "Headless app";
}
