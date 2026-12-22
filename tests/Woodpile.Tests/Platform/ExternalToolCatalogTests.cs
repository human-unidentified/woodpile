using Woodpile.Platform.Shell;
using Woodpile.Platform.Tools;

namespace Woodpile.Tests.Platform;

public sealed class ExternalToolCatalogTests
{
    [Fact]
    public void Tools_HaveUniqueIdsAndBothArgumentTemplates()
    {
        Assert.Equal(ExternalToolCatalog.Tools.Count, ExternalToolCatalog.Tools.Select(tool => tool.Id).Distinct().Count());
        foreach (var tool in ExternalToolCatalog.Tools)
        {
            Assert.Contains("$LOCAL", tool.DiffArguments);
            Assert.Contains("$REMOTE", tool.DiffArguments);
            Assert.Contains("$MERGED", tool.MergeArguments);
        }
    }

    [Fact]
    public void Resolve_NoTool_ReturnsNullWithMessage()
    {
        var tool = ExternalToolCatalog.Resolve(ExternalToolChoice.None, ExternalToolKind.Diff, new FakeEnvironment(), new FakeFiles(), out var error);

        Assert.Null(tool);
        Assert.Contains("Settings", error);
    }

    [Fact]
    public void Resolve_KnownToolInKnownFolder_UsesItsArguments()
    {
        // Known folders are Windows paths with backslashes.
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var environment = new FakeEnvironment(programFiles: @"C:\PF");
        var files = new FakeFiles(@"C:\PF\KDiff3\kdiff3.exe");

        var tool = ExternalToolCatalog.Resolve(new ExternalToolChoice("kdiff3", string.Empty, string.Empty), ExternalToolKind.Merge, environment, files, out _);

        Assert.NotNull(tool);
        Assert.Equal(@"C:\PF\KDiff3\kdiff3.exe", tool.Program);
        Assert.Equal(ExternalToolCatalog.Find("kdiff3")!.MergeArguments, tool.ArgumentTemplate);
    }

    [Fact]
    public void Resolve_KnownToolOnPath_FindsCmdFileOnWindows()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var environment = new FakeEnvironment(path: [@"C:\Tools"]);
        var files = new FakeFiles(@"C:\Tools\code.cmd");

        var tool = ExternalToolCatalog.Resolve(new ExternalToolChoice("vscode", string.Empty, string.Empty), ExternalToolKind.Diff, environment, files, out _);

        Assert.Equal(@"C:\Tools\code.cmd", tool?.Program);
    }

    [Fact]
    public void Resolve_KnownToolMissing_ReturnsNullWithToolName()
    {
        var tool = ExternalToolCatalog.Resolve(new ExternalToolChoice("winmerge", string.Empty, string.Empty), ExternalToolKind.Diff, new FakeEnvironment(), new FakeFiles(), out var error);

        Assert.Null(tool);
        Assert.Contains("WinMerge", error);
    }

    [Fact]
    public void Resolve_ConfiguredPath_OverridesTheSearch()
    {
        var files = new FakeFiles(Rooted("My", "diff.exe"));

        var tool = ExternalToolCatalog.Resolve(new ExternalToolChoice("winmerge", Rooted("My", "diff.exe"), string.Empty), ExternalToolKind.Diff, new FakeEnvironment(), files, out _);

        Assert.Equal(Rooted("My", "diff.exe"), tool?.Program);
    }

    [Fact]
    public void Resolve_ConfiguredPathMissing_ReturnsNullWithPath()
    {
        var tool = ExternalToolCatalog.Resolve(new ExternalToolChoice("winmerge", Rooted("No", "diff.exe"), string.Empty), ExternalToolKind.Diff, new FakeEnvironment(), new FakeFiles(), out var error);

        Assert.Null(tool);
        Assert.Contains(Rooted("No", "diff.exe"), error);
    }

    [Fact]
    public void Resolve_CustomToolWithoutArguments_UsesDefaultsForTheKind()
    {
        var files = new FakeFiles(Rooted("My", "tool.exe"));
        var choice = new ExternalToolChoice(ExternalToolCatalog.CustomId, Rooted("My", "tool.exe"), string.Empty);

        var diff = ExternalToolCatalog.Resolve(choice, ExternalToolKind.Diff, new FakeEnvironment(), files, out _);
        var merge = ExternalToolCatalog.Resolve(choice, ExternalToolKind.Merge, new FakeEnvironment(), files, out _);

        Assert.Equal(ExternalToolCatalog.DefaultCustomDiffArguments, diff?.ArgumentTemplate);
        Assert.Equal(ExternalToolCatalog.DefaultCustomMergeArguments, merge?.ArgumentTemplate);
    }

    [Fact]
    public void Resolve_CustomToolWithoutPath_ReturnsNull()
    {
        var choice = new ExternalToolChoice(ExternalToolCatalog.CustomId, string.Empty, "$LOCAL");

        Assert.Null(ExternalToolCatalog.Resolve(choice, ExternalToolKind.Diff, new FakeEnvironment(), new FakeFiles(), out var error));
        Assert.Contains("path", error);
    }

    private static string Rooted(params string[] parts) =>
        Path.Combine([OperatingSystem.IsWindows() ? @"D:\" : "/", .. parts]);

    private sealed class FakeFiles(params string[] existing) : IFileSystem
    {
        public bool FileExists(string path) => existing.Contains(path, StringComparer.OrdinalIgnoreCase);

        public bool DirectoryExists(string path) => false;
    }

    private sealed class FakeEnvironment(string programFiles = @"C:\PF", string[]? path = null) : IEnvironment
    {
        public bool IsWindows => true;

        public bool IsLinux => false;

        public bool IsMacOS => false;

        public string? GetEnvironmentVariable(string name) => name == "ProgramFiles" ? programFiles : null;

        public IReadOnlyList<string> GetPathDirectories() => path ?? [];
    }
}
