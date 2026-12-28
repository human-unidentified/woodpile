namespace Woodpile.Git.Model;

public sealed record LastChange(string Oid, DateOnly AuthorDate, string Subject);
