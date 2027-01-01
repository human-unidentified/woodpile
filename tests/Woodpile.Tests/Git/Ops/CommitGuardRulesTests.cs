using Woodpile.Git.Ops;

namespace Woodpile.Tests.Git.Ops;

public sealed class CommitGuardRulesTests
{
    // The fake secrets are built from parts, so no scanner reads them from this file.
    private const string Body = "MIIEvQIBADANBgkqhkiG9w0BAQEFAASCBKcwggSjAgEAAoIBAQ";
    private static readonly string AwsKey = "AKIA" + "Q7F3ZK9PLM2XWVTB";
    private static readonly string GitHubToken = "ghp_" + "a1B2c3D4e5F6g7H8i9J0k1L2m3N4o5P6q7R8";
    private static readonly string FineGrainedToken = "github_pat_" + new string('a', 30) + new string('7', 40);
    private static readonly string SlackToken = "xoxb-" + "1234567890-0987654321-AbCdEfGhIjKl";

    [Theory]
    [InlineData(".env", true)]
    [InlineData("app/.env.production", true)]
    [InlineData(".ENV.local", true)]
    [InlineData(".env.example", false)]
    [InlineData(".env.sample", false)]
    [InlineData(".env.template", false)]
    [InlineData(".env.local.dist", false)]
    [InlineData(".envrc", false)]
    [InlineData("environment.env.cs", false)]
    public void EnvFile_IsFoundByItsName(string path, bool expected) =>
        Assert.Equal(expected, CommitGuardRules.IsEnvFile(path));

    [Theory]
    [InlineData("id_rsa", true)]
    [InlineData("keys/id_ed25519", true)]
    [InlineData("server.PEM", true)]
    [InlineData("tls.key", true)]
    [InlineData("release.keystore", true)]
    [InlineData("client.pfx", true)]
    [InlineData("id_rsa.pub", false)]
    [InlineData("keys.cs", false)]
    public void KeyFile_IsFoundByItsName(string path, bool expected) =>
        Assert.Equal(expected, CommitGuardRules.IsKeyFile(path));

    public static TheoryData<string, string> Secrets => new()
    {
        { $"-----BEGIN RSA PRIVATE KEY-----\n{Body}\n-----END RSA PRIVATE KEY-----\n", CommitGuardRules.PrivateKey },
        { $"-----BEGIN PRIVATE KEY-----\r\n{Body}\r\n", CommitGuardRules.PrivateKey },
        { $"{{\"private_key\": \"-----BEGIN PRIVATE KEY-----\\n{Body}\\n\"}}", CommitGuardRules.PrivateKey },
        { $"-----BEGIN RSA PRIVATE KEY-----\nProc-Type: 4,ENCRYPTED\nDEK-Info: AES-128-CBC,0123\n\n{Body}\n", CommitGuardRules.PrivateKey },
        { $"-----BEGIN CERTIFICATE-----\n{Body}\n-----END CERTIFICATE-----\n", CommitGuardRules.Certificate },
        { $"id = {AwsKey}", CommitGuardRules.AwsAccessKey },
        { $"GH={GitHubToken}", CommitGuardRules.GitHubToken },
        { FineGrainedToken, CommitGuardRules.GitHubToken },
        { $"token = \"{GitHubToken}\"", CommitGuardRules.GitHubToken },
        { $"hook: {SlackToken}", CommitGuardRules.SlackToken },
        { "var apiKey = \"q8Zr2LmX0vTnB7sKdW4y\";", CommitGuardRules.SecretAssignment },
        { "\"client_secret\": \"q8Zr2LmX0vTnB7sKdW4y\"", CommitGuardRules.SecretAssignment },
        { "PASSWORD: 'Zr2LmX0vTnB7sKdW4y!'", CommitGuardRules.SecretAssignment },
        { "token = \"9f8a-Xk2LmQ0vTnB7\"", CommitGuardRules.SecretAssignment },
        { "privateKeyToken = \"30ad4fe6b2a6aeed\"", CommitGuardRules.SecretAssignment },
    };

    [Theory]
    [MemberData(nameof(Secrets))]
    public void Secret_IsFoundOnce(string text, string rule) =>
        Assert.Equal(rule, Assert.Single(CommitGuardRules.FindSecrets(text, cancellationToken: TestContext.Current.CancellationToken)).RuleId);

    [Theory]
    [InlineData("A key starts with -----BEGIN PRIVATE KEY----- and ends with a second line.")]
    [InlineData("Set AKIAIOSFODNN7EXAMPLE as the key.")]
    [InlineData("password = \"\"")]
    [InlineData("password = \"short1\"")]
    [InlineData("password = GetPasswordFromTheVault2()")]
    [InlineData("token = \"${API_TOKEN_FROM_THE_CI_2}\"")]
    [InlineData("secret = \"your-secret-goes-here-1234\"")]
    [InlineData("token: \"kubernetes.io/service-account-token\"")]
    [InlineData("TokenName = \"q8Zr2LmX0vTnB7sKdW4y\"")]
    [InlineData("token = \"https://host.invalid/oauth2/v2\"")]
    [InlineData("ghp_tooShort123")]
    [InlineData("<assemblyIdentity name=\"System.Memory\" publicKeyToken=\"cc7b13ffcd2ddd51\" />")]
    [InlineData("PublicKeyToken = \"30ad4fe6b2a6aeed\"")]
    [InlineData("token: \"auth/refreshToken/v2/set\"")]
    [InlineData("secret = \"my-app.database-credentials.v2\"")]
    public void OrdinaryText_HasNoMatch(string text) =>
        Assert.Empty(CommitGuardRules.FindSecrets(text, cancellationToken: TestContext.Current.CancellationToken));

    [Fact]
    public void Match_HasTheLineAndARepeatedValueComesOnce()
    {
        var matches = CommitGuardRules.FindSecrets($"one\ntwo {AwsKey}\nthree {AwsKey}\n", cancellationToken: TestContext.Current.CancellationToken).ToList();

        Assert.Equal(2, Assert.Single(matches).Line);
        Assert.DoesNotContain(AwsKey, matches[0].ToString());
    }

    [Theory]
    [InlineData("q8Zr2LmX0vTnB7sKdW4y", "q8Zr••••4y")]
    [InlineData("Zr2LmX0vTnB7", "••••••")]
    public void Mask_NeverShowsTheWholeValue(string value, string expected) =>
        Assert.Equal(expected, CommitGuardRules.Mask(value));

    [Fact]
    public void Fingerprint_ChangesWithTheRuleThePathAndTheValue()
    {
        var first = CommitGuardRules.Fingerprint("rule", "a.txt", "value");

        Assert.Equal(first, CommitGuardRules.Fingerprint("rule", "a.txt", "value"));
        Assert.DoesNotContain("value", first);
        Assert.NotEqual(first, CommitGuardRules.Fingerprint("other", "a.txt", "value"));
        Assert.NotEqual(first, CommitGuardRules.Fingerprint("rule", "b.txt", "value"));
        Assert.NotEqual(first, CommitGuardRules.Fingerprint("rule", "a.txt", "value2"));
    }
}
