namespace Woodpile.Git.Model;

public sealed record HeadInfo(
    bool IsDetached,
    string? Branch,
    string? Sha);
