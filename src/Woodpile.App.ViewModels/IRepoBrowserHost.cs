using Woodpile.Git.Model;

namespace Woodpile.App.ViewModels;

/// <summary>The events of a repository tab that a Browse files window listens to.</summary>
public interface IRepoBrowserHost
{
    event Action? RefsChanged;

    event Action? Closed;

    IReadOnlyList<RefInfo>? GetBrowserRefs() => null;
}
