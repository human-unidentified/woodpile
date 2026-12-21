using Woodpile.Core.Git;
using Woodpile.Core.Infra;

namespace Woodpile.Core.Tests.Git;

public sealed class GitLocatorTests
{
    [Fact]
    public void FindExecutable_PrefersConfiguredPath()
    {
        var fs = new FakeFileSystem(@"C:\custom\git.exe", @"C:\tools\git.exe");
        var env = new FakeEnvironment { IsWindows = true, PathDirectories = [@"C:\tools"] };
        var locator = new GitLocator(fs, env);

        var result = locator.FindExecutable(@"C:\custom\git.exe");

        Assert.Equal(@"C:\custom\git.exe", result);
    }

    [Fact]
    public void FindExecutable_SearchesPathBeforePlatformCandidates()
    {
        var fs = new FakeFileSystem(@"C:\Program Files\Git\cmd\git.exe", @"C:\tools\git.exe");
        var env = new FakeEnvironment
        {
            IsWindows = true,
            PathDirectories = [@"C:\missing", @"C:\tools"],
            Variables = { ["ProgramFiles"] = @"C:\Program Files" },
        };
        var locator = new GitLocator(fs, env);

        var result = locator.FindExecutable();

        Assert.Equal(@"C:\tools\git.exe", result);
    }

    [Fact]
    public void FindExecutable_ChecksWindowsProgramLocations()
    {
        var fs = new FakeFileSystem(@"C:\Users\test\AppData\Local\Programs\Git\cmd\git.exe");
        var env = new FakeEnvironment
        {
            IsWindows = true,
            Variables =
            {
                ["ProgramFiles"] = @"C:\Program Files",
                ["ProgramFiles(x86)"] = @"C:\Program Files (x86)",
                ["LOCALAPPDATA"] = @"C:\Users\test\AppData\Local",
            },
        };
        var locator = new GitLocator(fs, env);

        var result = locator.FindExecutable();

        Assert.Equal(@"C:\Users\test\AppData\Local\Programs\Git\cmd\git.exe", result);
    }

    [Fact]
    public void FindExecutable_ChecksUnixLocations()
    {
        var fs = new FakeFileSystem("/opt/homebrew/bin/git");
        var env = new FakeEnvironment { IsMacOS = true };
        var locator = new GitLocator(fs, env);

        var result = locator.FindExecutable();

        Assert.Equal("/opt/homebrew/bin/git", result);
    }

    [Fact]
    public async Task LocateAsync_WhenMissing_ThrowsClearError()
    {
        var locator = new GitLocator(new FakeFileSystem(), new FakeEnvironment { IsLinux = true });

        var error = await Assert.ThrowsAsync<GitNotFoundException>(() => locator.LocateAsync());

        Assert.Contains("not found", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class FakeFileSystem : IFileSystem
    {
        private readonly HashSet<string> _files;

        public FakeFileSystem(params string[] files)
        {
            _files = new HashSet<string>(files, StringComparer.OrdinalIgnoreCase);
        }

        public bool FileExists(string path) => _files.Contains(path);
    }

    private sealed class FakeEnvironment : IEnvironment
    {
        public bool IsWindows { get; init; }

        public bool IsLinux { get; init; }

        public bool IsMacOS { get; init; }

        public IReadOnlyList<string> PathDirectories { get; init; } = [];

        public Dictionary<string, string> Variables { get; } = new(StringComparer.OrdinalIgnoreCase);

        public string? GetEnvironmentVariable(string name) =>
            Variables.TryGetValue(name, out var value) ? value : null;

        public IReadOnlyList<string> GetPathDirectories() => PathDirectories;
    }
}
