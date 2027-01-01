using Woodpile.Git.Running;
using Woodpile.Platform.Shell;

namespace Woodpile.Tests.Git.Running;

public sealed class GitLocatorTests
{
    // Paths are built with Path.Combine, because the locator does the same on every OS.
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "woodpile-locator-test");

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
        var programFiles = Path.Combine(Root, "Program Files");
        var tools = Path.Combine(Root, "tools");
        var toolsGit = Path.Combine(tools, "git.exe");
        var fs = new FakeFileSystem(Path.Combine(programFiles, "Git", "cmd", "git.exe"), toolsGit);
        var env = new FakeEnvironment
        {
            IsWindows = true,
            PathDirectories = [Path.Combine(Root, "missing"), tools],
            Variables = { ["ProgramFiles"] = programFiles },
        };
        var locator = new GitLocator(fs, env);

        var result = locator.FindExecutable();

        Assert.Equal(toolsGit, result);
    }

    [Fact]
    public void FindExecutable_ChecksWindowsProgramLocations()
    {
        var localAppData = Path.Combine(Root, "local");
        var expected = Path.Combine(localAppData, "Programs", "Git", "cmd", "git.exe");
        var fs = new FakeFileSystem(expected);
        var env = new FakeEnvironment
        {
            IsWindows = true,
            Variables =
            {
                ["ProgramFiles"] = Path.Combine(Root, "Program Files"),
                ["ProgramFiles(x86)"] = Path.Combine(Root, "Program Files (x86)"),
                ["LOCALAPPDATA"] = localAppData,
            },
        };
        var locator = new GitLocator(fs, env);

        var result = locator.FindExecutable();

        Assert.Equal(expected, result);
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
    public void FindConfiguredExecutable_WhenFileIsMissing_ReturnsNull()
    {
        var fs = new FakeFileSystem(@"C:\tools\git.exe");
        var env = new FakeEnvironment { IsWindows = true, PathDirectories = [@"C:\tools"] };

        Assert.Null(new GitLocator(fs, env).FindConfiguredExecutable(@"C:\missing\git.exe"));
    }

    [Fact]
    public void FindConfiguredExecutable_WhenFolderHasGit_ReturnsExecutable()
    {
        var folder = Path.Combine(Root, "Git", "cmd");
        var expected = Path.Combine(folder, "git.exe");
        var fs = new FakeFileSystem(expected) { Directories = { folder } };
        var env = new FakeEnvironment { IsWindows = true };

        Assert.Equal(expected, new GitLocator(fs, env).FindConfiguredExecutable(folder));
    }

    [Fact]
    public void FindConfiguredExecutable_WhenFolderHasNoGit_ReturnsNull()
    {
        var fs = new FakeFileSystem(Path.Combine(Root, "tools", "git.exe")) { Directories = { @"C:\" } };
        var env = new FakeEnvironment { IsWindows = true, PathDirectories = [Path.Combine(Root, "tools")] };

        Assert.Null(new GitLocator(fs, env).FindConfiguredExecutable(@"C:\"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void FindConfiguredExecutable_WhenEmpty_ReturnsNull(string path)
    {
        Assert.Null(new GitLocator(new FakeFileSystem(), new FakeEnvironment { IsWindows = true }).FindConfiguredExecutable(path));
    }

    [Fact]
    public void FindExecutable_WhenConfiguredPathIsMissing_FallsBackToPathAndWarns()
    {
        var tools = Path.Combine(Root, "tools");
        var toolsGit = Path.Combine(tools, "git.exe");
        var fs = new FakeFileSystem(toolsGit);
        var env = new FakeEnvironment { IsWindows = true, PathDirectories = [tools] };
        var warnings = new List<string>();

        var result = new GitLocator(fs, env, warnings.Add).FindExecutable(@"C:\gone\git.exe");

        Assert.Equal(toolsGit, result);
        var warning = Assert.Single(warnings);
        Assert.Contains(@"C:\gone\git.exe", warning);
        Assert.Contains(toolsGit, warning);
    }

    [Fact]
    public void FindExecutable_WhenConfiguredPathIsEmpty_DoesNotWarn()
    {
        var tools = Path.Combine(Root, "tools");
        var fs = new FakeFileSystem(Path.Combine(tools, "git.exe"));
        var env = new FakeEnvironment { IsWindows = true, PathDirectories = [tools] };
        var warnings = new List<string>();

        new GitLocator(fs, env, warnings.Add).FindExecutable("");

        Assert.Empty(warnings);
    }

    [Fact]
    public async Task LocateConfiguredAsync_WhenFileIsMissing_ThrowsFileNotFound()
    {
        var locator = new GitLocator(new FakeFileSystem(), new FakeEnvironment { IsWindows = true });

        var error = await Assert.ThrowsAsync<GitNotFoundException>(() => locator.LocateConfiguredAsync(@"c:\", TestContext.Current.CancellationToken));

        Assert.Equal(@"File not found: c:\", error.Message);
    }

    [Fact]
    public async Task LocateAsync_WhenMissing_ThrowsClearError()
    {
        var locator = new GitLocator(new FakeFileSystem(), new FakeEnvironment { IsLinux = true });

        var error = await Assert.ThrowsAsync<GitNotFoundException>(() => locator.LocateAsync(cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("not found", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class FakeFileSystem : IFileSystem
    {
        private readonly HashSet<string> _files;

        public FakeFileSystem(params string[] files)
        {
            _files = new HashSet<string>(files, StringComparer.OrdinalIgnoreCase);
        }

        public HashSet<string> Directories { get; } = new(StringComparer.OrdinalIgnoreCase);

        public bool FileExists(string path) => _files.Contains(path);

        public bool DirectoryExists(string path) => Directories.Contains(path);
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
