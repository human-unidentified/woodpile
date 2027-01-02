using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.Git.Ops;

[Trait("Category", "Integration")]
public sealed class CommitGuardOpsGitTests : IDisposable
{
    private static readonly string AwsKey = "AKIA" + "Q7F3ZK9PLM2XWVTB";
    private static readonly string OtherAwsKey = "AKIA" + "M2XWVTBQ7F3ZK9PL";
    private static readonly string PrivateKey = "-----BEGIN " + "PRIVATE KEY-----\nMIIEvQIBADANBgkqhkiG9w0BAQEFAASC\n-----END " + "PRIVATE KEY-----\n";

    private readonly TempRepo _repo = new();
    private readonly HashSet<string> _allowed = [];

    public void Dispose() => _repo.Dispose();

    [Fact]
    public async Task OnlyStagedContentIsChecked_AndNothingChanges()
    {
        _repo.WriteFile("gone.txt", AwsKey);
        _repo.WriteFile("edited.txt", "clean");
        _repo.Commit("Start");
        _repo.Run("rm", "--quiet", "gone.txt");
        _repo.WriteFile("папка/-new file.txt", $"one\nkey = {AwsKey}\n");
        _repo.Run("add", "--", "папка/-new file.txt");
        // Unstaged and untracked content is not part of the commit.
        _repo.WriteFile("edited.txt", AwsKey);
        _repo.WriteFile(".env", "A=1");
        var before = Status();

        var report = await ScanAsync();

        var finding = Assert.Single(report.Findings);
        Assert.Equal(
            (CommitGuardRules.AwsAccessKey, "папка/-new file.txt", (int?)2, "AKIA••••TB"),
            (finding.RuleId, finding.Path, finding.Line, finding.Preview));
        Assert.Equal(before, Status());
        Assert.Equal(0, report.UncheckedFiles);
    }

    [Fact]
    public async Task FileRules_WorkBeforeTheFirstCommit()
    {
        _repo.WriteFile(".env", "A=1");
        _repo.WriteFile(".env.example", "A=");
        _repo.WriteFile("server.key", PrivateKey);
        _repo.WriteFile("public.pem", "-----BEGIN PUBLIC KEY-----\nMIIB\n-----END PUBLIC KEY-----\n");
        File.WriteAllBytes(Path.Combine(_repo.RepoPath, "store.p12"), [0, 1, 2]);
        _repo.Run("add", "-A");

        var report = await ScanAsync();

        Assert.Equal(
            [(".env", CommitGuardRules.EnvFile), ("server.key", CommitGuardRules.PrivateKey), ("store.p12", CommitGuardRules.KeyFile)],
            report.Findings.Select(finding => (finding.Path, finding.RuleId)));
        Assert.All(report.Findings, finding => Assert.Equal(string.Empty, finding.Preview));
    }

    [Fact]
    public async Task SecretThatTheOldVersionHas_IsNotReportedAgain()
    {
        _repo.WriteFile("a.txt", $"{AwsKey}\n");
        _repo.Commit("Start");
        _repo.WriteFile("a.txt", $"{AwsKey}\nmore\n");
        _repo.Run("add", "-A");

        Assert.True((await ScanAsync()).HasNothingToShow);

        _repo.WriteFile("a.txt", $"{AwsKey}\n{OtherAwsKey}\n");
        _repo.Run("add", "-A");

        Assert.Equal(2, Assert.Single((await ScanAsync()).Findings).Line);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NewSecretAfterTenKnownOnes_IsReported(bool knownFromTheOldVersion)
    {
        var known = string.Concat(Enumerable.Range(10, 10).Select(i => "AK" + $"IAQ7F3ZK9PLM2XWV{i}\n"));
        _repo.WriteFile("a.txt", known);
        _repo.Run("add", "-A");
        if (knownFromTheOldVersion)
        {
            _repo.Commit("Start");
        }
        else
        {
            _allowed.UnionWith((await ScanAsync()).Findings.Select(finding => finding.Fingerprint));
        }

        _repo.WriteFile("a.txt", known + AwsKey + "\n");
        _repo.Run("add", "-A");

        Assert.Equal(11, Assert.Single((await ScanAsync()).Findings).Line);
    }

    [Fact]
    public async Task AllowedPrivateKey_DoesNotComeBackAsAKeyFile()
    {
        _repo.WriteFile("server.key", PrivateKey);
        _repo.Run("add", "-A");
        _allowed.Add(Assert.Single((await ScanAsync()).Findings).Fingerprint);

        Assert.True((await ScanAsync()).HasNothingToShow);
    }

    [Fact]
    public async Task LargeAndBinaryFiles_AreReportedBySizeAndNotRead()
    {
        File.WriteAllBytes(Path.Combine(_repo.RepoPath, "big.bin"), new byte[2048]);
        _repo.WriteFile("big.txt", AwsKey + new string('a', 2048));
        _repo.WriteFile("blob.dat", "\0" + AwsKey);
        _repo.Run("add", "-A");

        var report = await new CommitGuardOps(_repo.Runner) { LargeFileBytes = 1024, MaxReadBytes = 1024 }.ScanAsync(_repo.RepoPath, _allowed, TestContext.Current.CancellationToken);

        Assert.Equal(
            [("big.bin", CommitGuardRules.LargeFile), ("big.txt", CommitGuardRules.LargeFile)],
            report.Findings.Select(finding => (finding.Path, finding.RuleId)));
        Assert.Equal(0, report.UncheckedFiles);
    }

    [Fact]
    public async Task Limits_GiveTheNumberOfUncheckedFiles()
    {
        _repo.WriteFile("a.txt", "a");
        _repo.WriteFile("b.txt", "b");
        _repo.WriteFile(".env", "c");
        _repo.Run("add", "-A");

        var files = await new CommitGuardOps(_repo.Runner) { MaxFiles = 1 }.ScanAsync(_repo.RepoPath, _allowed, TestContext.Current.CancellationToken);
        var bytes = await new CommitGuardOps(_repo.Runner) { MaxTotalBytes = 2 }.ScanAsync(_repo.RepoPath, _allowed, TestContext.Current.CancellationToken);
        var time = await new CommitGuardOps(_repo.Runner) { TimeLimit = TimeSpan.Zero }.ScanAsync(_repo.RepoPath, _allowed, TestContext.Current.CancellationToken);

        Assert.Equal((2, 1, 3), (files.UncheckedFiles, bytes.UncheckedFiles, time.UncheckedFiles));
        // The name rules need no content, so no limit hides them.
        Assert.Equal(".env", Assert.Single(time.Findings).Path);
    }

    [Fact]
    public async Task AllowedItem_ComesBackWhenItsContentChanges()
    {
        _repo.WriteFile(".env", "A=1");
        _repo.Run("add", "-A");
        _allowed.Add(Assert.Single((await ScanAsync()).Findings).Fingerprint);

        Assert.True((await ScanAsync()).HasNothingToShow);

        _repo.WriteFile(".env", "A=2");
        _repo.Run("add", "-A");

        Assert.Single((await ScanAsync()).Findings);
    }

    [Fact]
    public async Task Merge_ChecksOnlyWhatIsNewToBothSides()
    {
        _repo.WriteFile("a.txt", "a");
        _repo.Commit("Start");
        _repo.Run("switch", "--quiet", "-c", "other");
        _repo.WriteFile(".env", "A=1");
        _repo.Commit("Add settings");
        _repo.Run("switch", "--quiet", "main");
        _repo.WriteFile("b.txt", "b");
        _repo.Commit("Add b");
        _repo.Run("merge", "--quiet", "--no-ff", "--no-commit", "other");

        Assert.True((await ScanAsync()).HasNothingToShow);

        _repo.WriteFile("key.txt", AwsKey);
        _repo.Run("add", "-A");

        Assert.Equal("key.txt", Assert.Single((await ScanAsync()).Findings).Path);
    }

    [Fact]
    public async Task CancelledCheck_Throws() =>
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => new CommitGuardOps(_repo.Runner).ScanAsync(_repo.RepoPath, _allowed, new CancellationToken(canceled: true)));

    [Fact]
    public async Task UnreadableRepository_GivesAFailedReport()
    {
        _repo.WriteFile(".git/index", "not an index");

        Assert.Same(CommitGuardReport.Failed, await ScanAsync());
    }

    private Task<CommitGuardReport> ScanAsync() => new CommitGuardOps(_repo.Runner).ScanAsync(_repo.RepoPath, _allowed);

    private string Status() => _repo.Run("status", "--porcelain=v2", "-z", "--untracked-files=all").StandardOutput
        + _repo.Run("ls-files", "--stage", "-z").StandardOutput;
}
