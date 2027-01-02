using System.Text.RegularExpressions;
using Woodpile.App;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

public sealed class UiTimerTests
{
    [Fact]
    public void Guard_AnErrorInATick_IsReportedAndDoesNotReachTheTimer()
    {
        var errors = new List<Exception>();
        var ticks = 0;
        var tick = UiTimer.Guard(
            () =>
            {
                ticks++;
                throw new InvalidOperationException("tick");
            },
            errors.Add);

        tick();
        tick();

        Assert.Equal(2, ticks);
        Assert.Equal(2, errors.Count);
    }

    [Fact]
    public void Sources_UseUiTimerForEveryTick()
    {
        var root = Path.Combine(RepositoryRoot.Locate(), "src");
        var rawTick = new Regex(@"\.Tick\s*\+=|\bTick\s*=|\bDispatcherTimer\.Run(Once)?\s*\(|\bnew DispatcherTimer\s*\(\s*[^)\s]");
        var found = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(root, file).Replace('\\', '/'))
            .Where(file => !file.Contains("/obj/", StringComparison.Ordinal) && !file.EndsWith("/UiTimer.cs", StringComparison.Ordinal))
            .Where(file => rawTick.IsMatch(File.ReadAllText(Path.Combine(root, file))))
            .ToList();

        Assert.True(
            found.Count == 0,
            "An error in a raw tick stops the timer and shows no dialog. Use UiTimer.OnTick or UiTimer.RunOnce. Files: " + string.Join(", ", found));
    }
}
