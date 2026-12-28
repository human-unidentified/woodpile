namespace Woodpile.App.ViewModels;

/// <summary>The result of a safe check of a repository-relative file in the working tree.</summary>
public sealed record WorkingFileCheck(bool IsSafe, string? Reason, string? FullPath)
{
    public static WorkingFileCheck Ok(string fullPath) => new(true, null, fullPath);

    public static WorkingFileCheck Fail(string reason) => new(false, reason, null);
}
