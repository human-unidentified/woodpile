namespace Woodpile.Git.Model;

/// <param name="Sha">The full id of the commit.</param>
/// <param name="Message">The commit that exists after this step gets this message. Null keeps the message.</param>
public sealed record RebaseStep(string Sha, RebaseAction Action, string? Message = null);
