using Avalonia.Controls;
using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Dialogs;
using Woodpile.Git.Running;

namespace Woodpile.App.Views;

/// <summary>Opens the Browse files windows. One window shows one repository at one ref.</summary>
internal sealed class RepoBrowserWindows
{
    private readonly MainWindowViewModel _settingsOwner;
    private readonly Func<RepoTabViewModel, Task> _optimizeAsync;
    private readonly BrowserWindowRegistry<RepoBrowserWindow> _registry = new();
    private readonly Dictionary<RepoBrowserWindow, BrowserNavigationQueue> _navigation = [];
    private readonly BrowserRequestVersions _versions = new();

    /// <summary>Creates the dialogs of one Browse files window so its dialogs are owned by that window.</summary>
    internal Func<Func<Window>, IDialogs> DialogsFactory { get; set; } = window => new AvaloniaDialogs(window);

    public RepoBrowserWindows(MainWindowViewModel settingsOwner, Func<RepoTabViewModel, Task> optimizeAsync)
    {
        _settingsOwner = settingsOwner;
        _optimizeAsync = optimizeAsync;
    }

    public long ReserveVersion() => _versions.Reserve();

    public void Open(RepoTabViewModel tab, string? reference = null) =>
        App.FireAndForget(OpenAsync(tab, reference), "Browse files");

    public void Open(RepoTabViewModel tab, BrowserOpenRequest request) =>
        Open(tab, request, _versions.Reserve());

    public void Open(RepoTabViewModel tab, BrowserOpenRequest request, long version) =>
        App.FireAndForget(OpenRequestAsync(tab, request, version), "Browse files");

    private async Task OpenAsync(RepoTabViewModel tab, string? reference)
    {
        if (tab.IsClosed)
        {
            return;
        }

        var version = _versions.Reserve();
        var closed = false;
        void OnClosed() => closed = true;
        tab.Closed += OnClosed;
        BrowserReference identity;
        try
        {
            if (reference is null || reference == "HEAD")
            {
                var head = await tab.Session.ReadHeadAsync();
                if (closed || tab.IsClosed)
                {
                    return;
                }

                identity = BrowserReference.FromHead(head);
            }
            else
            {
                identity = BrowserReference.FromInitialReference(reference);
            }
        }
        finally
        {
            tab.Closed -= OnClosed;
        }

        if (closed || tab.IsClosed || !_versions.TryAccept(tab.RepoPath, identity.Value, version))
        {
            return;
        }

        OpenResolved(tab, identity, navigation: null);
    }

    private Task OpenRequestAsync(RepoTabViewModel tab, BrowserOpenRequest request, long version)
    {
        try
        {
            OpenRequest(tab, request, version);
            return Task.CompletedTask;
        }
        catch (Exception exception)
        {
            return Task.FromException(exception);
        }
    }

    private void OpenRequest(RepoTabViewModel tab, BrowserOpenRequest request, long version)
    {
        if (tab.IsClosed || !_versions.TryAccept(tab.RepoPath, request.Reference.Value, version))
        {
            return;
        }

        if (request.Path is { } path)
        {
            OpenResolved(
                tab,
                request.Reference,
                new BrowserNavigationRequest(request.Reference, path, request.Kind, request.Mode, version));
        }
        else
        {
            OpenResolved(tab, request.Reference, navigation: null);
        }
    }

    private void OpenResolved(RepoTabViewModel tab, BrowserReference reference, BrowserNavigationRequest? navigation)
    {
        if (tab.IsClosed)
        {
            return;
        }

        var repoPath = tab.RepoPath;
        if (_registry.TryGet(repoPath, reference.Value, out var existing))
        {
            Activate(existing);
            if (navigation is not null)
            {
                PostNavigation(tab, existing, navigation);
            }

            return;
        }

        RepoBrowserViewModel? viewModel = null;
        RepoBrowserWindow? window = null;
        window = _registry.Add(repoPath, reference.Value, (cache, index) =>
        {
            var dialogs = DialogsFactory(() => window!);
            viewModel = new RepoBrowserViewModel(
                tab.Session, cache, tab, tab.Title, reference, ViewErrors.Failed,
                task => App.FireAndForget(task, "Browse files refresh"),
                target => _registry.TryRekey(window!, target.Value, out _),
                dependencies: _settingsOwner.CreateBrowserDependencies(
                    () => _optimizeAsync(tab),
                    dialogs,
                    text => viewModel?.SetFileActionStatus(text)) with
                    { SupportsLastModified = GitVersionRequirement.SupportsLastModified(tab.Session.Runner.Version) },
                openRequest: next => Open(tab, next),
                activateExistingVersioned: (target, version) =>
                {
                    if (_registry.TryGet(repoPath, target.Value, out var occupied)
                        && _versions.TryAccept(tab.RepoPath, target.Value, version))
                    {
                        Activate(occupied);
                        if (viewModel!.SelectedPath is { } path)
                        {
                            PostNavigation(
                                tab,
                                occupied,
                                new BrowserNavigationRequest(
                                    target, path, viewModel.SelectedKind, viewModel.DetailMode, version));
                        }
                    }
                },
                reserveRequestVersion: () => _versions.Reserve());
            try
            {
                return new RepoBrowserWindow(viewModel, _settingsOwner.BrowserWindow, index, _settingsOwner.SaveBrowserWindow);
            }
            catch
            {
                viewModel.Dispose();
                throw;
            }
        });
        window.Closed += (_, _) =>
        {
            _registry.Remove(window);
            if (_navigation.Remove(window, out var closed))
            {
                closed.Close();
            }
        };
        try
        {
            window.Show();
        }
        catch
        {
            _registry.Remove(window);
            viewModel!.Dispose();
            throw;
        }

        if (!_registry.TryGet(repoPath, reference.Value, out var opened) || !ReferenceEquals(opened, window))
        {
            return;
        }

        var queue = new BrowserNavigationQueue(
            () => viewModel!.InitializeAsync(),
            (next, token) => window.SelectRequestAsync(next, token));
        _navigation[window] = queue;
        queue.Start();
        App.FireAndForget(queue.Completion, "Browse files");
        if (navigation is not null)
        {
            PostNavigation(tab, window, navigation);
        }
    }

    private void PostNavigation(
        RepoTabViewModel tab,
        RepoBrowserWindow window,
        BrowserNavigationRequest request)
    {
        if (_navigation.TryGetValue(window, out var queue))
        {
            App.FireAndForget(RouteNavigationAsync(tab, window, queue, request), "Browse files selection");
        }
    }

    private async Task RouteNavigationAsync(
        RepoTabViewModel tab,
        RepoBrowserWindow sourceWindow,
        BrowserNavigationQueue queue,
        BrowserNavigationRequest request)
    {
        var result = await queue.Post(request);
        if (result != BrowserPathSelection.ReferenceChanged)
        {
            return;
        }

        if (!_versions.CanReroute(
                tab.RepoPath,
                request.Reference.Value,
                request.Version,
                sourceWindowOpen: _navigation.ContainsKey(sourceWindow),
                tabClosed: tab.IsClosed))
        {
            return;
        }

        OpenResolved(tab, request.Reference, request);
    }

    private static void Activate(RepoBrowserWindow window)
    {
        if (window.WindowState == WindowState.Minimized)
        {
            window.WindowState = WindowState.Normal;
        }

        window.Activate();
    }

    public void CloseAll()
    {
        foreach (var window in _registry.Snapshot())
        {
            window.CloseWithoutConfirmation();
        }
    }
}
