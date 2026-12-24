using System.Runtime.ExceptionServices;
using TextMateSharp.Grammars;
using TextMateSharp.Registry;

namespace Woodpile.App.Highlighting.TextMate;

public sealed class TextMateHighlighter : ISyntaxHighlighter
{
    internal const int Attempts = 3;
    private const int ColdTryFactor = 10;

    // The library parses captured text again by recursion, with no depth limit and no time limit. A short
    // line can need more than the stack of a thread pool thread, and a stack overflow ends the process.
    private const int ParseStackSize = 16 * 1024 * 1024;

    // Thread safety: the public methods are safe on any thread. The TextMateSharp registry and its
    // grammars are not (a load changes dictionaries that a parse reads), so each use holds _gate.
    private readonly object _gate = new();
    private readonly Dictionary<string, IGrammar?> _grammars = new(StringComparer.Ordinal);
    private readonly HashSet<string> _failed = new(StringComparer.Ordinal);
    private readonly Lazy<Library?> _library;
    private readonly Action<string> _warn;
    private volatile SyntaxLimits _limits;
    private readonly TimeProvider _time;
    private long _cachedScopeData;

    public TextMateHighlighter(Action<string> warn, SyntaxLimits? limits = null, TimeProvider? time = null)
        : this(warn, limits, time, extraGrammarPackage: null)
    {
    }

    /// <param name="extraGrammarPackage">A package.json of one more grammar, for tests with a broken grammar.</param>
    internal TextMateHighlighter(Action<string> warn, SyntaxLimits? limits, TimeProvider? time, string? extraGrammarPackage)
    {
        _warn = warn;
        _limits = limits ?? new SyntaxLimits();
        _time = time ?? TimeProvider.System;
        _library = new Lazy<Library?>(() => Load(extraGrammarPackage));
    }

    /// <summary>How often the grammars were dropped, for tests.</summary>
    internal int GrammarResets { get; private set; }

    public int MaxFileBytes
    {
        get => _limits.MaxFileBytes;
        set => _limits = _limits with { MaxFileBytes = value };
    }

    public bool CanHighlight(string path) => LanguageOf(path) is not null;

    public string? LanguageOf(string path) => _library.Value?.Languages.ScopeFor(path);

    public HighlightedFile Highlight(string path, IReadOnlyList<string> lines, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (lines.Count == 0 || lines.Count > _limits.MaxLines)
        {
            return HighlightedFile.Plain;
        }

        if (_library.Value is not { } library || library.Languages.ScopeFor(path) is not { } scope)
        {
            return HighlightedFile.Plain;
        }

        try
        {
            return OnLargeStack(() => LoadGrammar(library, scope) is { } grammar
                ? Parse(library, grammar, lines, cancellationToken)
                : HighlightedFile.Plain);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // One log line for each grammar: a broken rule fails for every file of the language.
            lock (_gate)
            {
                if (_failed.Add(scope))
                {
                    Warn($"No syntax colors for {Path.GetFileName(path)} ({scope})", exception);
                }
            }

            return HighlightedFile.Plain;
        }
    }

    /// <summary>Runs the work on a new thread and gives its result or its exception to the caller.</summary>
    private static HighlightedFile OnLargeStack(Func<HighlightedFile> work)
    {
        var result = HighlightedFile.Plain;
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(
            () =>
            {
                try
                {
                    result = work();
                }
                catch (Exception exception)
                {
                    failure = ExceptionDispatchInfo.Capture(exception);
                }
            },
            ParseStackSize)
        {
            IsBackground = true,
            Name = "Syntax highlighting",
        };
        thread.Start();
        thread.Join();
        failure?.Throw();
        return result;
    }

    private IGrammar? LoadGrammar(Library library, string scope)
    {
        lock (_gate)
        {
            if (!_grammars.TryGetValue(scope, out var grammar))
            {
                // A grammar that fails to load stays null until the next reset, and it logs only once.
                try
                {
                    grammar = library.Registry.LoadGrammar(scope)
                        ?? throw new InvalidOperationException("The grammar is missing.");
                }
                catch (Exception exception)
                {
                    if (_failed.Add(scope))
                    {
                        Warn($"Cannot load the syntax grammar {scope}", exception);
                    }
                }

                _grammars.Add(scope, grammar);
            }

            return grammar;
        }
    }

    private HighlightedFile Parse(Library library, IGrammar grammar, IReadOnlyList<string> lines, CancellationToken cancellationToken)
    {
        var spans = new List<SyntaxSpan>();
        var lineStarts = new List<int>(lines.Count + 1) { 0 };
        var scopes = new ScopeTable();
        var spent = TimeSpan.Zero;
        var dropGrammars = false;
        IStateStack? state = null;

        try
        {
            for (var index = 0; index < lines.Count && spent < _limits.FileTime; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                // A byte order mark hides the line start from the grammar. It still counts in the offsets.
                var offset = index == 0 && lines[0].StartsWith('\uFEFF') ? 1 : 0;
                var text = lines[index].AsMemory(offset).TrimEnd("\r\n".AsSpan());

                // The library must not see a long line: its time and stack use have no useful bound.
                if (offset + text.Length <= _limits.MaxLineLength)
                {
                    var result = ParseLine(grammar, text, state, ref spent);

                    // A stopped or very deep line can leave a lot of data in the grammar.
                    if (result is null || IsTooDeep(result))
                    {
                        dropGrammars = true;
                        break;
                    }

                    state = result.RuleStack;
                    AddSpans(spans, result.Tokens, text.Span, offset, scopes);
                }

                lineStarts.Add(spans.Count);
                if (scopes.DataSize > _limits.MaxScopeData)
                {
                    break;
                }
            }
        }
        finally
        {
            Forget(library, scopes.DataSize, dropGrammars);
        }

        return new HighlightedFile(spans.ToArray(), lineStarts.ToArray(), scopes.Stacks);
    }

    /// <returns>Null when the line is over the time limit.</returns>
    private ITokenizeLineResult? ParseLine(IGrammar grammar, ReadOnlyMemory<char> text, IStateStack? state, ref TimeSpan spent)
    {
        // The library compiles a rule when a line first needs it, inside the time limit. A cold first
        // line can take more than 50 ms, so only a line that stays slow ends the work.
        for (var attempt = 0; attempt < Attempts && spent < _limits.FileTime; attempt++)
        {
            lock (_gate)
            {
                var started = _time.GetTimestamp();
                var result = grammar.TokenizeLine(text, state, _limits.LineTime);
                var elapsed = _time.GetElapsedTime(started);
                spent += elapsed;

                // The library does not say that it stopped early, so the clock says it.
                if (elapsed < _limits.LineTime)
                {
                    return result;
                }

                // Far over the limit is not the compile of some rules. Another try costs the same.
                if (elapsed / ColdTryFactor >= _limits.LineTime)
                {
                    break;
                }
            }
        }

        return null;
    }

    // Scopes and state are separate: a rule with no name adds to the state only.
    private bool IsTooDeep(ITokenizeLineResult result) =>
        result.RuleStack.Depth > _limits.MaxDepth ||
        result.Tokens.Any(token => token.Scopes.Count > _limits.MaxDepth);

    /// <summary>
    /// The grammars keep every scope stack that they made, so their memory only grows. A new registry
    /// starts empty, and each grammar loads again when a file needs it.
    /// </summary>
    private void Forget(Library library, long scopeData, bool now)
    {
        lock (_gate)
        {
            _cachedScopeData += scopeData;
            if (now || _cachedScopeData > _limits.MaxScopeData)
            {
                library.Registry = new Registry(library.Options);
                _grammars.Clear();
                _cachedScopeData = 0;
                GrammarResets++;
            }
        }
    }

    private static void AddSpans(List<SyntaxSpan> spans, IToken[] tokens, ReadOnlySpan<char> text, int offset, ScopeTable scopes)
    {
        var first = spans.Count;
        foreach (var token in tokens)
        {
            // The library adds a line break to the text, so the last token can end after it.
            var end = Math.Min(token.EndIndex, text.Length);
            // Blank tokens get an id too: the library keeps their stack, so it counts in the data size.
            var id = scopes.IdOf(token.Scopes);
            if (end <= token.StartIndex || text[token.StartIndex..end].IsWhiteSpace())
            {
                continue;
            }

            var start = token.StartIndex + offset;
            end += offset;

            // Only blank tokens are left out, so one span can cover two tokens of the same scope.
            if (spans.Count > first && spans[^1] is var last && last.ScopeId == id)
            {
                spans[^1] = last with { Length = (ushort)(end - last.Start) };
            }
            else
            {
                spans.Add(new SyntaxSpan((ushort)start, (ushort)(end - start), id));
            }
        }
    }

    private Library? Load(string? extraGrammarPackage)
    {
        try
        {
            // The registry needs a theme, but the parse gives scopes and no colors.
            var options = new RegistryOptions(ThemeName.LightPlus);
            if (extraGrammarPackage is not null)
            {
                options.LoadFromLocalFile("WoodpileExtra", extraGrammarPackage);
            }

            return new Library(options, new LanguageFileNames(options)) { Registry = new Registry(options) };
        }
        catch (Exception exception)
        {
            Warn("Cannot load the syntax highlighting", exception);
            return null;
        }
    }

    private void Warn(string what, Exception exception)
    {
        var message = $"{what}: {exception.GetType().Name}: {exception.GetBaseException().Message}";
        _warn(message.ReplaceLineEndings(" "));
    }

    private sealed record Library(RegistryOptions Options, LanguageFileNames Languages)
    {
        public required Registry Registry { get; set; }
    }
}
