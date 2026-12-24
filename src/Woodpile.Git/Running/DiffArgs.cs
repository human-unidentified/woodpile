using Woodpile.Git.Model;

namespace Woodpile.Git.Running;

public static class DiffArgs
{
    public static readonly IReadOnlyList<string> Patch =
    [
        "--no-color",
        "--full-index",
        "--no-ext-diff",
        "--no-textconv",
        "--src-prefix=a/",
        "--dst-prefix=b/",
    ];

    public static IReadOnlyList<string> Whitespace(DiffWhitespace whitespace) => whitespace switch
    {
        DiffWhitespace.IgnoreLineEndings => ["--ignore-cr-at-eol"],
        DiffWhitespace.IgnoreAll => ["-w"],
        _ => [],
    };
}
