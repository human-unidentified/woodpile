namespace Woodpile.Core.Model;

public sealed record HeadInfo(
    bool IsDetached,
    string? Branch,
    string? Sha);
