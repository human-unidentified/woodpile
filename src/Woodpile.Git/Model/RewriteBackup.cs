namespace Woodpile.Git.Model;

public sealed record RewriteBackup(
    string RefName,
    string Sha,
    DateTimeOffset CreatedAt,
    string Branch,
    string Subject,
    BackupKind Kind = BackupKind.Head)
{
    public string ShortSha => Sha.Length > 7 ? Sha[..7] : Sha;
}
