using System.Text.RegularExpressions;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

public sealed class AsyncVoidGuardTests
{
    private static readonly Regex[] GuardPatterns =
    [
        new(@"\bRunUiAsync\s*\("),
        new(@"\bUiErrorBoundary\.RunUiAsync\s*\("),
        new(@"\bRunDialogCommandAsync\s*\("),
        new(@"\bRunShellActionAsync\s*\("),
    ];

    // Methods that have no guard call in their own body. An error is still safe, because each one
    // gives the work to a method that calls RunUiAsync. Remove an entry when the method gets a
    // guard call of its own. The test fails for an entry that is not needed any more.
    private static readonly IndirectEntry[] IndirectlyGuarded =
    [
        new("src/Woodpile.App/Views/MainWindow.Appearance.cs", "OnSettingsClick",
            "It calls ShowSettingsDialogAsync, and that method calls RunUiAsync."),
        new("src/Woodpile.App/Views/MainWindow.Rewrite.cs", "OnHistoryEditsClick",
            "It calls OpenHistoryEditsAsync, and that method calls RunUiAsync."),
        new("src/Woodpile.App/Views/MainWindow.Rewrite.cs", "OnRewordCommitClick",
            "It calls RewordCommitAsync, and that method calls RunUiAsync."),
        new("src/Woodpile.App/Views/MainWindow.Rewrite.cs", "OnFixupCommitClick",
            "It calls FixupCommitAsync, and that method calls RunUiAsync."),
        new("src/Woodpile.App/Views/MainWindow.Rewrite.cs", "OnDropCommitClick",
            "It calls DropCommitAsync, and that method calls RunUiAsync."),
    ];

    [Fact]
    public void EveryAsyncVoidMethod_UsesAGuardOrIsListedAsIndirect()
    {
        var root = RepositoryRoot.Locate();
        var appRoot = Path.Combine(root, "src", "Woodpile.App");
        var found = new List<(string File, AsyncVoidMethod Method)>();
        foreach (var file in Directory.EnumerateFiles(appRoot, "*.cs", SearchOption.AllDirectories)
                     .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                                 && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                                 && !f.Contains("/bin/", StringComparison.Ordinal)
                                 && !f.Contains("/obj/", StringComparison.Ordinal)))
        {
            var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            foreach (var method in FindAsyncVoidMethods(File.ReadAllText(file)))
            {
                found.Add((relative, method));
            }
        }

        var problems = new List<string>();
        foreach (var (file, method) in found)
        {
            if (HasGuard(method.Body))
            {
                continue;
            }

            if (IndirectlyGuarded.Any(entry => entry.File == file && entry.Method == method.Name))
            {
                continue;
            }

            problems.Add(
                $"{file}:{method.Line}: {method.Name} is 'async void' without RunUiAsync(, "
                + "UiErrorBoundary.RunUiAsync(, RunDialogCommandAsync( or RunShellActionAsync( in its body.");
        }

        foreach (var entry in IndirectlyGuarded)
        {
            var match = found.Where(x => x.File == entry.File && x.Method.Name == entry.Method).ToList();
            if (match.Count == 0)
            {
                problems.Add(
                    $"Listed indirect method does not exist: {entry.File}: {entry.Method}. {entry.Reason} "
                    + "Remove the entry from IndirectlyGuarded.");
            }
            else if (match.Any(x => HasGuard(x.Method.Body)))
            {
                problems.Add(
                    $"Listed indirect method has a guard call of its own and is no longer indirect: "
                    + $"{entry.File}: {entry.Method}. Remove the entry from IndirectlyGuarded.");
            }
        }

        Assert.True(problems.Count == 0, Environment.NewLine + string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void Reader_BraceMethodWithGuard_IsGuarded()
    {
        var method = SingleMethod("""
            private async void OnClick(object? sender, EventArgs e)
            {
                await RunUiAsync(() => DoWorkAsync(), "Work");
            }
            """);

        Assert.Equal("OnClick", method.Name);
        Assert.True(HasGuard(method.Body));
    }

    [Fact]
    public void Reader_BraceMethodWithoutGuard_IsNotGuarded()
    {
        var method = SingleMethod("""
            private async void OnClick(object? sender, EventArgs e)
            {
                await DoWorkAsync();
            }
            """);

        Assert.False(HasGuard(method.Body));
    }

    [Fact]
    public void Reader_ExpressionMethodWithGuard_IsGuarded()
    {
        var method = SingleMethod("""
            private async void OnClick(object? sender, EventArgs e) =>
                await UiErrorBoundary.RunUiAsync(this, () => DoWorkAsync(), "Work");
            """);

        Assert.Equal("OnClick", method.Name);
        Assert.True(HasGuard(method.Body));
    }

    [Fact]
    public void Reader_ExpressionMethodWithoutGuard_IsNotGuarded()
    {
        var method = SingleMethod("""
            private async void OnClick(object? sender, EventArgs e) => await DoWorkAsync();
            """);

        Assert.False(HasGuard(method.Body));
    }

    [Fact]
    public void Reader_LocalFunctionWithGuard_IsGuarded()
    {
        var method = SingleMethod("""
            void Outer()
            {
                async void Inner()
                {
                    await RunDialogCommandAsync(() => DoWorkAsync(), "Work");
                }
            }
            """);

        Assert.Equal("Inner", method.Name);
        Assert.True(HasGuard(method.Body));
    }

    [Fact]
    public void Reader_LocalFunctionWithoutGuard_IsNotGuarded()
    {
        var method = SingleMethod("""
            void Outer()
            {
                async void Inner()
                {
                    await DoWorkAsync();
                }
            }
            """);

        Assert.Equal("Inner", method.Name);
        Assert.False(HasGuard(method.Body));
    }

    [Fact]
    public void Reader_GuardInLineCommentOnly_IsNotGuarded()
    {
        var method = SingleMethod("""
            private async void OnClick(object? sender, EventArgs e)
            {
                // await RunUiAsync(() => DoWorkAsync(), "Work");
                await DoWorkAsync();
            }
            """);

        Assert.False(HasGuard(method.Body));
    }

    [Fact]
    public void Reader_GuardInBlockCommentOnly_IsNotGuarded()
    {
        var method = SingleMethod("""
            private async void OnClick(object? sender, EventArgs e)
            {
                /* await RunUiAsync(() => DoWorkAsync(), "Work"); */
                await DoWorkAsync();
            }
            """);

        Assert.False(HasGuard(method.Body));
    }

    [Fact]
    public void Reader_ExpressionBodyEndsAtTheSemicolonAfterALambdaBlock()
    {
        var methods = FindAsyncVoidMethods("""
            private async void OnClick(object? sender, EventArgs e) =>
                await RunUiAsync(async () =>
                {
                    await DoWorkAsync();
                }, "Work");
            private async void OnOther(object? sender, EventArgs e) => await DoWorkAsync();
            """);

        Assert.Equal(2, methods.Count);
        Assert.True(HasGuard(methods[0].Body));
        Assert.False(HasGuard(methods[1].Body));
    }

    private static AsyncVoidMethod SingleMethod(string source)
    {
        var methods = FindAsyncVoidMethods(source);
        Assert.Single(methods);
        return methods[0];
    }

    private static bool HasGuard(string body) => GuardPatterns.Any(pattern => pattern.IsMatch(body));

    private static List<AsyncVoidMethod> FindAsyncVoidMethods(string source)
    {
        var clean = BlankCommentsAndStrings(source);
        var methods = new List<AsyncVoidMethod>();
        foreach (Match match in Regex.Matches(clean, @"\basync\s+void\s+([A-Za-z_]\w*)\s*\("))
        {
            var openParen = match.Index + match.Length - 1;
            var closeParen = FindMatching(clean, openParen, '(', ')');
            if (closeParen < 0)
            {
                continue;
            }

            var index = closeParen + 1;
            while (index < clean.Length && char.IsWhiteSpace(clean[index]))
            {
                index++;
            }

            string body;
            if (index < clean.Length && clean[index] == '{')
            {
                var closeBrace = FindMatching(clean, index, '{', '}');
                body = closeBrace < 0
                    ? clean[index..]
                    : clean[index..(closeBrace + 1)];
            }
            else if (index + 1 < clean.Length && clean[index] == '=' && clean[index + 1] == '>')
            {
                var start = index + 2;
                var end = FindExpressionBodyEnd(clean, start);
                body = clean[start..end];
            }
            else
            {
                body = string.Empty;
            }

            var line = clean.AsSpan(0, match.Index).Count('\n') + 1;
            methods.Add(new AsyncVoidMethod(match.Groups[1].Value, line, body));
        }

        return methods;
    }

    private static int FindMatching(string text, int openIndex, char open, char close)
    {
        var depth = 0;
        for (var i = openIndex; i < text.Length; i++)
        {
            if (text[i] == open)
            {
                depth++;
            }
            else if (text[i] == close)
            {
                depth--;
                if (depth == 0)
                {
                    return i;
                }
            }
        }

        return -1;
    }

    private static int FindExpressionBodyEnd(string text, int start)
    {
        var braces = 0;
        var parens = 0;
        var brackets = 0;
        for (var i = start; i < text.Length; i++)
        {
            switch (text[i])
            {
                case '{':
                    braces++;
                    break;
                case '}':
                    braces--;
                    break;
                case '(':
                    parens++;
                    break;
                case ')':
                    parens--;
                    break;
                case '[':
                    brackets++;
                    break;
                case ']':
                    brackets--;
                    break;
                case ';' when braces == 0 && parens == 0 && brackets == 0:
                    return i + 1;
            }
        }

        return text.Length;
    }

    // Replaces comments and string and character literals with spaces. The length and the line
    // breaks stay, so a guard call in a comment or a string does not count and braces stay balanced.
    private static string BlankCommentsAndStrings(string source)
    {
        var result = source.ToCharArray();

        void Blank(int from, int to)
        {
            for (var i = from; i < to && i < result.Length; i++)
            {
                if (result[i] is not ('\n' or '\r'))
                {
                    result[i] = ' ';
                }
            }
        }

        var i = 0;
        while (i < source.Length)
        {
            var current = source[i];
            var next = i + 1 < source.Length ? source[i + 1] : '\0';
            if (current == '/' && next == '/')
            {
                var start = i;
                while (i < source.Length && source[i] != '\n')
                {
                    i++;
                }

                Blank(start, i);
            }
            else if (current == '/' && next == '*')
            {
                var start = i;
                i += 2;
                while (i < source.Length && !(source[i] == '*' && i + 1 < source.Length && source[i + 1] == '/'))
                {
                    i++;
                }

                i = Math.Min(source.Length, i + 2);
                Blank(start, i);
            }
            else if (current == '@' && next == '"'
                     || current == '@' && next == '$' && i + 2 < source.Length && source[i + 2] == '"'
                     || current == '$' && next == '@' && i + 2 < source.Length && source[i + 2] == '"')
            {
                var start = i;
                i += current == '@' && next == '"' ? 2 : 3;
                while (i < source.Length)
                {
                    if (source[i] == '"')
                    {
                        if (i + 1 < source.Length && source[i + 1] == '"')
                        {
                            i += 2;
                            continue;
                        }

                        i++;
                        break;
                    }

                    i++;
                }

                Blank(start, i);
            }
            else if (current == '"')
            {
                var start = i;
                i++;
                while (i < source.Length)
                {
                    if (source[i] == '\\')
                    {
                        i += 2;
                        continue;
                    }

                    if (source[i] == '"')
                    {
                        i++;
                        break;
                    }

                    i++;
                }

                Blank(start, i);
            }
            else if (current == '\'')
            {
                var start = i;
                i++;
                while (i < source.Length)
                {
                    if (source[i] == '\\')
                    {
                        i += 2;
                        continue;
                    }

                    if (source[i] == '\'')
                    {
                        i++;
                        break;
                    }

                    if (source[i] == '\n')
                    {
                        break;
                    }

                    i++;
                }

                Blank(start, i);
            }
            else
            {
                i++;
            }
        }

        return new string(result);
    }

    private sealed record IndirectEntry(string File, string Method, string Reason);

    private sealed record AsyncVoidMethod(string Name, int Line, string Body);
}
