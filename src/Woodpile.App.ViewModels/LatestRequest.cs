namespace Woodpile.App.ViewModels;

/// <summary>Drops the answer of a request when a newer one started. Use it on the UI thread.</summary>
public sealed class LatestRequest
{
    private int _version;

    /// <returns>Null when a newer request started before the answer came.</returns>
    public async Task<T?> RunAsync<T>(Func<Task<T>> load)
        where T : class
    {
        var version = ++_version;
        var answer = await load();
        return version == _version ? answer : null;
    }
}
