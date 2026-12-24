using Woodpile.Git.Model;

namespace Woodpile.Git.Running;

public static class DiffArgs
{
    public static readonly IReadOnlyList<string> Patch =
    [
        "--no-color",
        // "git apply" can put a patch without context lines in another place, so "diff.context" must not decide.
        "--unified=3",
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
