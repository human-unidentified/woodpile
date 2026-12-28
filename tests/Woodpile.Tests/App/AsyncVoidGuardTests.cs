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

    // Woodpile.Git has no UI: a timer callback catches its error and passes it to the log.
    private static readonly Regex[] GitGuardPatterns =
    [
        new(@"\bReportError\s*\("),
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
        var found = FindAsyncVoidMethodsIn(root, ["Woodpile.App", "Woodpile.App.ViewModels"]);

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
    public void EveryGitAsyncVoidMethod_UsesAGuard()
    {
        var root = RepositoryRoot.Locate();
        var problems = FindAsyncVoidMethodsIn(root, ["Woodpile.Git"])
            .Where(entry => !HasGuard(entry.Method.Body, GitGuardPatterns))
            .Select(entry =>
                $"{entry.File}:{entry.Method.Line}: {entry.Method.Name} is 'async void' without ReportError( in its body.")
            .ToList();

        Assert.True(problems.Count == 0, Environment.NewLine + string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void Reader_GitMethodWithReportError_IsGuarded()
    {
        var method = SingleMethod("""
            private async void OnTimer(object? state)
            {
                try
                {
                    await DoWorkAsync();
                }
                catch (Exception exception)
                {
                    ReportError(exception);
                }
            }
            """);

        Assert.True(HasGuard(method.Body, GitGuardPatterns));
    }

    [Fact]
    public void Reader_GitMethodWithoutReportError_IsNotGuarded()
    {
        var method = SingleMethod("""
            private async void OnTimer(object? state) => await DoWorkAsync();
            """);

        Assert.False(HasGuard(method.Body, GitGuardPatterns));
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
    public void Reader_GuardInRawStringOnly_IsNotGuarded()
    {
        var method = SingleMethod("private async void OnClick(object? sender, EventArgs e)\n{\n    var s = \"\"\"literal \"RunUiAsync(\" text\"\"\";\n    await DoWorkAsync();\n}\n");

        Assert.False(HasGuard(method.Body));
    }

    [Fact]
    public void Reader_GuardInStringInsideInterpolationHoleOnly_IsNotGuarded()
    {
        var method = SingleMethod("""
            private async void OnClick(object? sender, EventArgs e)
            {
                var s = $"{GetName("RunUiAsync(")}";
                await DoWorkAsync();
            }
            """);

        Assert.False(HasGuard(method.Body));
    }

    [Fact]
    public void Reader_GuardInInterpolatedStringTextOnly_IsNotGuarded()
    {
        var method = SingleMethod("""
            private async void OnClick(object? sender, EventArgs e)
            {
                var s = $"RunUiAsync( text";
                await DoWorkAsync();
            }
            """);

        Assert.False(HasGuard(method.Body));
    }

    [Fact]
    public void Reader_GuardInDoubleDollarRawStringOnly_IsNotGuarded()
    {
        var method = SingleMethod("private async void OnClick(object? sender, EventArgs e)\n{\n    var s = $$\"\"\"{{GetName(\"RunUiAsync(\")}} {RunUiAsync(} \"\"\";\n    await DoWorkAsync();\n}\n");

        Assert.False(HasGuard(method.Body));
    }

    [Fact]
    public void Reader_GuardInRawDoubleDollarLiteralBraceFormat_IsNotGuarded()
    {
        var method = SingleMethod("private async void OnClick(object? sender, EventArgs e)\n{\n    var s = $$\"\"\"{{{123:RunUiAsync(}}}\"\"\";\n    await DoWorkAsync();\n}\n");

        Assert.False(HasGuard(method.Body));
    }

    [Fact]
    public void Reader_GuardCallInRawDoubleDollarHoleWithLiteralBraces_IsGuarded()
    {
        var method = SingleMethod("private async void OnClick(object? sender, EventArgs e)\n{\n    var s = $$\"\"\"{{{RunUiAsync(Work)}}}\"\"\";\n    await DoWorkAsync();\n}\n");

        Assert.True(HasGuard(method.Body));
    }

    [Fact]
    public void Reader_GuardInRawDoubleDollarLiteralBracesOnly_IsNotGuarded()
    {
        var method = SingleMethod("private async void OnClick(object? sender, EventArgs e)\n{\n    var s = $$\"\"\" { RunUiAsync( } \"\"\";\n    await DoWorkAsync();\n}\n");

        Assert.False(HasGuard(method.Body));
    }

    [Fact]
    public void Reader_GuardInInterpolatedLiteralBraceFormat_IsNotGuarded()
    {
        var method = SingleMethod("""
            private async void OnClick(object? sender, EventArgs e)
            {
                var s = $"{{{123:RunUiAsync(}}}";
                await DoWorkAsync();
            }
            """);

        Assert.False(HasGuard(method.Body));
    }

    [Fact]
    public void Reader_GuardCallInInterpolationHole_IsGuarded()
    {
        var method = SingleMethod("""
            private async void OnClick(object? sender, EventArgs e)
            {
                var s = $"{RunUiAsync("Work")}";
                await DoWorkAsync();
            }
            """);

        Assert.True(HasGuard(method.Body));
    }

    [Fact]
    public void Reader_GuardInVerbatimInterpolatedStringOnly_IsNotGuarded()
    {
        var method = SingleMethod("""
            private async void OnClick(object? sender, EventArgs e)
            {
                var s = @$"RunUiAsync( {GetName("RunUiAsync(")}";
                await DoWorkAsync();
            }
            """);

        Assert.False(HasGuard(method.Body));
    }

    [Fact]
    public void Reader_GuardInStringInNestedBracesInHole_IsNotGuarded()
    {
        var method = SingleMethod("""
            private async void OnClick(object? sender, EventArgs e)
            {
                var s = $"{new[] { "RunUiAsync(" }.Length}";
                await DoWorkAsync();
            }
            """);

        Assert.False(HasGuard(method.Body));
    }

    [Fact]
    public void Reader_GuardInFourQuoteRawStringOnly_IsNotGuarded()
    {
        var method = SingleMethod("private async void OnClick(object? sender, EventArgs e)\n{\n    var s = \"\"\"\"literal \"\"\" RunUiAsync( \"\"\" text\"\"\"\";\n    await DoWorkAsync();\n}\n");

        Assert.False(HasGuard(method.Body));
    }

    [Fact]
    public void Reader_EscapedIdentifier_IsDiscovered()
    {
        var method = SingleMethod("""
            private async void @OnClick(object? sender, EventArgs e)
            {
                await RunUiAsync(() => DoWorkAsync(), "Work");
            }
            """);

        Assert.Equal("OnClick", method.Name);
        Assert.True(HasGuard(method.Body));
    }

    [Fact]
    public void Reader_GenericLocalFunction_IsDiscovered()
    {
        var method = SingleMethod("""
            void Outer()
            {
                async void Inner<T>()
                {
                    await RunUiAsync(() => DoWorkAsync(), "Work");
                }
            }
            """);

        Assert.Equal("Inner", method.Name);
        Assert.True(HasGuard(method.Body));
    }

    [Fact]
    public void Reader_GuardInNestedLocalFunctionOnly_IsNotGuarded()
    {
        var method = SingleMethod("""
            private async void OnClick(object? sender, EventArgs e)
            {
                void Unused()
                {
                    RunUiAsync(() => DoWorkAsync(), "Work");
                }

                await DoWorkAsync();
            }
            """);

        Assert.False(HasGuard(method.Body));
    }

    [Fact]
    public void Reader_GuardInNestedAsyncVoidLocalFunctionOnly_IsNotGuarded()
    {
        var methods = FindAsyncVoidMethods("""
            private async void OnClick(object? sender, EventArgs e)
            {
                async void Inner()
                {
                    await RunUiAsync(() => DoWorkAsync(), "Work");
                }

                await DoWorkAsync();
            }
            """);

        Assert.Equal(2, methods.Count);
        Assert.False(HasGuard(methods[0].Body));
        Assert.True(HasGuard(methods[1].Body));
    }

    [Fact]
    public void Reader_GuardInInterpolationFormatOnly_IsNotGuarded()
    {
        var method = SingleMethod("""
            private async void OnClick(object? sender, EventArgs e)
            {
                var s = $"{123:RunUiAsync(}";
                await DoWorkAsync();
            }
            """);

        Assert.False(HasGuard(method.Body));
    }

    [Fact]
    public void Reader_GuardCallBeforeInterpolationFormat_IsGuarded()
    {
        var method = SingleMethod("""
            private async void OnClick(object? sender, EventArgs e)
            {
                var s = $"{RunUiAsync("Work"):RunUiAsync(}";
                await DoWorkAsync();
            }
            """);

        Assert.True(HasGuard(method.Body));
    }

    [Fact]
    public void Reader_GuardAfterVerbatimEscapedQuote_IsGuarded()
    {
        var method = SingleMethod("private async void OnClick(object? sender, EventArgs e)\n{\n    var s = @\"\"\"hello\";\n    await RunUiAsync(Work);\n}\n");

        Assert.True(HasGuard(method.Body));
    }

    [Fact]
    public void Reader_GuardInNestedTupleLocalFunctionOnly_IsNotGuarded()
    {
        var method = SingleMethod("""
            private async void OnClick(object? sender, EventArgs e)
            {
                (int, int) Unused()
                {
                    RunUiAsync(Work);
                    return (1, 2);
                }

                await DoWorkAsync();
            }
            """);

        Assert.False(HasGuard(method.Body));
    }

    [Fact]
    public void Reader_GenericMethodWithConstraint_IsDiscovered()
    {
        var method = SingleMethod("""
            private async void OnClick<T>(object? sender, EventArgs e) where T : class
            {
                await RunUiAsync(Work);
            }
            """);

        Assert.Equal("OnClick", method.Name);
        Assert.True(HasGuard(method.Body));
    }

    [Fact]
    public void Reader_GenericMethodWithConstraintExpressionBody_IsDiscovered()
    {
        var method = SingleMethod("""
            private async void OnClick<T>(object? sender, EventArgs e) where T : class =>
                await RunUiAsync(Work);
            """);

        Assert.Equal("OnClick", method.Name);
        Assert.True(HasGuard(method.Body));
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

    private static List<(string File, AsyncVoidMethod Method)> FindAsyncVoidMethodsIn(string root, string[] projects)
    {
        var found = new List<(string File, AsyncVoidMethod Method)>();
        foreach (var file in projects
                     .Select(project => Path.Combine(root, "src", project))
                     .SelectMany(projectRoot => Directory.EnumerateFiles(projectRoot, "*.cs", SearchOption.AllDirectories))
                     .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                                    && !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                                    && !file.Contains("/bin/", StringComparison.Ordinal)
                                    && !file.Contains("/obj/", StringComparison.Ordinal)))
        {
            var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            foreach (var method in FindAsyncVoidMethods(File.ReadAllText(file)))
            {
                found.Add((relative, method));
            }
        }

        return found;
    }

    private static bool HasGuard(string body, Regex[]? guardPatterns = null)
    {
        // Only the handler's own code counts. A guard call in a nested local function does not
        // guard the outer handler: the local function may never be called. A nested async void
        // local function is checked on its own body.
        var ownBody = BlankNestedLocalFunctionBodies(body);
        return (guardPatterns ?? GuardPatterns).Any(pattern => pattern.IsMatch(ownBody));
    }

    // Blanks the bodies of local functions declared inside a method body. A candidate must have
    // a return type (also a parenthesized tuple type) and a name before '(' and '{' or '=>'
    // after ')', so a call or a control statement does not count as a local function.
    private static string BlankNestedLocalFunctionBodies(string body)
    {
        var result = body.ToCharArray();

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

        var pattern = @"(?<![A-Za-z0-9_])(?:async\s+|static\s+|unsafe\s+|extern\s+|partial\s+)*"
            + @"(?:(?<returnType>[A-Za-z_]\w*(?:\.[A-Za-z_]\w*)*(?:<[^<>;{}()]*>)?\??(?:\[\])?)"
            + @"|(?<tupleReturn>\((?:[^()]|\([^()]*\))*\))\??)\s+"
            + @"@?(?<name>[A-Za-z_]\w*)\s*(?:<[^<>;{}()]*>)?\s*\(";
        foreach (Match match in Regex.Matches(body, pattern))
        {
            var returnType = match.Groups["returnType"].Value;
            var name = match.Groups["name"].Value;
            if (returnType is "new" or "await" or "return" or "if" or "else" or "while" or "for"
                or "foreach" or "switch" or "catch" or "using" or "lock" or "throw" or "yield"
                or "checked" or "unchecked" or "fixed" or "case"
                || name is "if" or "while" or "for" or "foreach" or "switch" or "catch" or "using"
                or "lock" or "return" or "throw" or "new" or "await" or "yield")
            {
                continue;
            }

            var openParen = match.Index + match.Length - 1;
            var closeParen = FindMatching(body, openParen, '(', ')');
            if (closeParen < 0)
            {
                continue;
            }

            var index = closeParen + 1;
            while (index < body.Length && char.IsWhiteSpace(body[index]))
            {
                index++;
            }

            // Skip a where clause: it ends at the body, not at a semicolon.
            if (index + 5 <= body.Length && body.AsSpan(index, 5).SequenceEqual("where")
                && (index + 5 == body.Length || !char.IsLetterOrDigit(body[index + 5]) && body[index + 5] != '_'))
            {
                while (index < body.Length && body[index] != '{' && body[index] != ';'
                       && !(body[index] == '=' && index + 1 < body.Length && body[index + 1] == '>'))
                {
                    index++;
                }

                while (index < body.Length && char.IsWhiteSpace(body[index]))
                {
                    index++;
                }
            }

            if (index < body.Length && body[index] == '{')
            {
                var closeBrace = FindMatching(body, index, '{', '}');
                Blank(index, closeBrace < 0 ? body.Length : closeBrace + 1);
            }
            else if (index + 1 < body.Length && body[index] == '=' && body[index + 1] == '>')
            {
                Blank(index, FindExpressionBodyEnd(body, index + 2));
            }
        }

        return new string(result);
    }

    private static List<AsyncVoidMethod> FindAsyncVoidMethods(string source)
    {
        var clean = BlankCommentsAndStrings(source);
        var methods = new List<AsyncVoidMethod>();
        foreach (Match match in Regex.Matches(clean, @"\basync\s+void\s+@?([A-Za-z_]\w*)"))
        {
            var cursor = match.Index + match.Length;
            while (cursor < clean.Length && char.IsWhiteSpace(clean[cursor]))
            {
                cursor++;
            }

            // An optional type parameter list of a generic method or local function.
            if (cursor < clean.Length && clean[cursor] == '<')
            {
                var depth = 0;
                while (cursor < clean.Length)
                {
                    if (clean[cursor] == '<')
                    {
                        depth++;
                    }
                    else if (clean[cursor] == '>')
                    {
                        depth--;
                        cursor++;
                        if (depth == 0)
                        {
                            break;
                        }

                        continue;
                    }

                    cursor++;
                }

                if (depth != 0)
                {
                    continue;
                }

                while (cursor < clean.Length && char.IsWhiteSpace(clean[cursor]))
                {
                    cursor++;
                }
            }

            if (cursor >= clean.Length || clean[cursor] != '(')
            {
                continue;
            }

            var openParen = cursor;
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

            // Skip where constraint clauses: they end at the body, not at a semicolon.
            while (index + 5 <= clean.Length && clean.AsSpan(index, 5).SequenceEqual("where")
                   && (index + 5 == clean.Length
                       || !char.IsLetterOrDigit(clean[index + 5]) && clean[index + 5] != '_'))
            {
                while (index < clean.Length && clean[index] != '{' && clean[index] != ';'
                       && !(clean[index] == '=' && index + 1 < clean.Length && clean[index + 1] == '>'))
                {
                    index++;
                }

                while (index < clean.Length && char.IsWhiteSpace(clean[index]))
                {
                    index++;
                }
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
    // In an interpolated string the text parts are blanked and the code in a hole stays, with the
    // string literals in the hole blanked. The format component of a hole, from a top-level ':' to
    // the closing brace, is blanked too. A raw string needs as many closing quotes as opening
    // quotes. A hole needs as many braces as the prefix has '$' characters.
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

        int CountRun(int index, char c)
        {
            var count = 0;
            while (index + count < source.Length && source[index + count] == c)
            {
                count++;
            }

            return count;
        }

        bool IsStringStart(int index, out int dollarCount, out bool verbatim, out int quoteCount, out int headerLength)
        {
            dollarCount = 0;
            verbatim = false;
            quoteCount = 0;
            headerLength = 0;
            var i = index;
            while (i < source.Length && (source[i] == '$' || source[i] == '@'))
            {
                if (source[i] == '$')
                {
                    dollarCount++;
                }
                else
                {
                    verbatim = true;
                }

                i++;
            }

            if (i >= source.Length || source[i] != '"')
            {
                return false;
            }

            // A string with '@' is always verbatim: it opens with one quote, and a doubled quote
            // inside it is an escaped quote. A raw string never takes an '@' prefix, so a run of
            // quotes after '@' must not be read as a raw delimiter.
            quoteCount = verbatim ? 1 : CountRun(i, '"');
            headerLength = i - index + quoteCount;
            return true;
        }

        int ScanChar(int index)
        {
            var start = index;
            var i = index + 1;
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
            return i;
        }

        int ScanHoleStart(int index, int dollarCount)
        {
            var run = CountRun(index, '{');
            if (dollarCount == 1)
            {
                var pairs = run / 2;
                Blank(index, index + pairs * 2);
                index += pairs * 2;
                if (run % 2 == 1)
                {
                    Blank(index, index + 1);
                    return ScanCode(index + 1, dollarCount);
                }

                return index;
            }

            if (run < dollarCount)
            {
                Blank(index, index + run);
                return index + run;
            }

            // The final dollarCount braces of the run are the hole delimiter and the braces
            // before them are literal text, so the expression starts after the whole run.
            // (On the closing side the first dollarCount braces close the hole and the rest
            // are literal text, which the closing scan already does.)
            Blank(index, index + run);
            return ScanCode(index + run, dollarCount);
        }

        int ScanString(int index, int dollarCount, bool verbatim, int quoteCount, int headerLength)
        {
            var i = index + headerLength;
            Blank(index, i);
            if (quoteCount == 2)
            {
                // An empty regular or verbatim string: the two quotes are both delimiters.
                return i;
            }

            if (quoteCount >= 3 && !verbatim)
            {
                while (i < source.Length)
                {
                    if (source[i] == '"')
                    {
                        var run = CountRun(i, '"');
                        if (run >= quoteCount)
                        {
                            Blank(i, i + quoteCount);
                            return i + quoteCount;
                        }

                        Blank(i, i + run);
                        i += run;
                    }
                    else if (dollarCount > 0 && source[i] == '{')
                    {
                        i = ScanHoleStart(i, dollarCount);
                    }
                    else
                    {
                        Blank(i, i + 1);
                        i++;
                    }
                }

                return i;
            }

            if (verbatim)
            {
                while (i < source.Length)
                {
                    if (source[i] == '"')
                    {
                        if (i + 1 < source.Length && source[i + 1] == '"')
                        {
                            Blank(i, i + 2);
                            i += 2;
                        }
                        else
                        {
                            Blank(i, i + 1);
                            return i + 1;
                        }
                    }
                    else if (dollarCount > 0 && source[i] == '{')
                    {
                        i = ScanHoleStart(i, dollarCount);
                    }
                    else
                    {
                        Blank(i, i + 1);
                        i++;
                    }
                }

                return i;
            }

            while (i < source.Length)
            {
                if (source[i] == '\\')
                {
                    Blank(i, i + 2);
                    i += 2;
                }
                else if (source[i] == '"')
                {
                    Blank(i, i + 1);
                    return i + 1;
                }
                else if (source[i] == '\n')
                {
                    return i;
                }
                else if (dollarCount > 0 && source[i] == '{')
                {
                    i = ScanHoleStart(i, dollarCount);
                }
                else
                {
                    Blank(i, i + 1);
                    i++;
                }
            }

            return i;
        }

        int ScanCode(int index, int holeDollarCount)
        {
            var i = index;
            var braceDepth = 0;
            var parenDepth = 0;
            var bracketDepth = 0;
            while (i < source.Length)
            {
                var current = source[i];
                if (holeDollarCount > 0 && current == '{')
                {
                    braceDepth++;
                    i++;
                    continue;
                }

                if (holeDollarCount > 0 && current == '}')
                {
                    if (braceDepth > 0)
                    {
                        braceDepth--;
                        i++;
                        continue;
                    }

                    var run = CountRun(i, '}');
                    if (run >= holeDollarCount)
                    {
                        Blank(i, i + holeDollarCount);
                        return i + holeDollarCount;
                    }

                    i++;
                    continue;
                }

                if (holeDollarCount > 0 && current == '(')
                {
                    parenDepth++;
                    i++;
                    continue;
                }

                if (holeDollarCount > 0 && current == ')')
                {
                    if (parenDepth > 0)
                    {
                        parenDepth--;
                    }

                    i++;
                    continue;
                }

                if (holeDollarCount > 0 && current == '[')
                {
                    bracketDepth++;
                    i++;
                    continue;
                }

                if (holeDollarCount > 0 && current == ']')
                {
                    if (bracketDepth > 0)
                    {
                        bracketDepth--;
                    }

                    i++;
                    continue;
                }

                // A top-level ':' in a hole starts the format component: it is text, not code,
                // so everything from the colon to the closing brace is blanked.
                if (holeDollarCount > 0 && current == ':'
                    && braceDepth == 0 && parenDepth == 0 && bracketDepth == 0)
                {
                    Blank(i, i + 1);
                    i++;
                    var formatBraceDepth = 0;
                    while (i < source.Length)
                    {
                        var formatChar = source[i];
                        if (formatChar == '{')
                        {
                            formatBraceDepth++;
                            Blank(i, i + 1);
                            i++;
                        }
                        else if (formatChar == '}' && formatBraceDepth > 0)
                        {
                            formatBraceDepth--;
                            Blank(i, i + 1);
                            i++;
                        }
                        else if (formatChar == '}')
                        {
                            var run = CountRun(i, '}');
                            if (run >= holeDollarCount)
                            {
                                Blank(i, i + holeDollarCount);
                                return i + holeDollarCount;
                            }

                            Blank(i, i + 1);
                            i++;
                        }
                        else
                        {
                            Blank(i, i + 1);
                            i++;
                        }
                    }

                    return i;
                }

                if (current == '/' && i + 1 < source.Length && source[i + 1] == '/')
                {
                    var start = i;
                    while (i < source.Length && source[i] != '\n')
                    {
                        i++;
                    }

                    Blank(start, i);
                }
                else if (current == '/' && i + 1 < source.Length && source[i + 1] == '*')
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
                else if (current == '\'')
                {
                    i = ScanChar(i);
                }
                else if ((current == '"' || current == '$' || current == '@')
                         && IsStringStart(i, out var dollars, out var verbatim, out var quotes, out var header))
                {
                    i = ScanString(i, dollars, verbatim, quotes, header);
                }
                else
                {
                    i++;
                }
            }

            return i;
        }

        ScanCode(0, 0);
        return new string(result);
    }

    private sealed record IndirectEntry(string File, string Method, string Reason);

    private sealed record AsyncVoidMethod(string Name, int Line, string Body);
}
