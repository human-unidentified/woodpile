using System.Globalization;
using System.Text;
using Woodpile.Git.Model;

namespace Woodpile.Git.Ops;

/// <summary>Finds the changed words of the lines of one diff block. The work is bounded for any input.</summary>
public static class ChangedWords
{
    public const int MaxLineLength = 2_000;
    public const int MaxBlockLines = 200;
    public const int MaxMarksPerLine = 32;

    private const int MaxTableCells = 160_000;
    private const int MinCommonPercent = 40;
    private const int MaxJoinedGap = 2;
    private const int ZeroWidthJoiner = 0x200D;

    /// <returns>
    /// <c>null</c> when nothing is to be marked: a line is too long, or the lines have so little in common
    /// that a mark would cover almost everything.
    /// </returns>
    public static ChangedParts? Compare(string oldLine, string newLine)
    {
        ArgumentNullException.ThrowIfNull(oldLine);
        ArgumentNullException.ThrowIfNull(newLine);
        var oldText = oldLine.AsSpan().TrimEnd('\r');
        var newText = newLine.AsSpan().TrimEnd('\r');
        if (oldText.Length > MaxLineLength || newText.Length > MaxLineLength)
        {
            return null;
        }

        var oldTokens = Tokenize(oldText);
        var newTokens = Tokenize(newText);
        var oldSame = new bool[oldTokens.Count];
        var newSame = new bool[newTokens.Count];

        var prefix = 0;
        while (prefix < oldTokens.Count && prefix < newTokens.Count
            && Same(oldText, oldTokens[prefix], newText, newTokens[prefix]))
        {
            oldSame[prefix] = newSame[prefix] = true;
            prefix++;
        }

        var suffix = 0;
        while (suffix < oldTokens.Count - prefix && suffix < newTokens.Count - prefix
            && Same(oldText, oldTokens[^(suffix + 1)], newText, newTokens[^(suffix + 1)]))
        {
            oldSame[^(suffix + 1)] = newSame[^(suffix + 1)] = true;
            suffix++;
        }

        MarkCommon(
            oldText,
            oldTokens,
            newText,
            newTokens,
            prefix,
            oldTokens.Count - prefix - suffix,
            newTokens.Count - prefix - suffix,
            oldSame,
            newSame);

        var common = 0;
        for (var i = 0; i < oldTokens.Count; i++)
        {
            if (oldSame[i] && !oldTokens[i].IsSpace)
            {
                common += oldTokens[i].Length;
            }
        }

        var total = WordLength(oldTokens) + WordLength(newTokens);
        return total > 0 && common * 200 < total * MinCommonPercent
            ? null
            : new ChangedParts(Ranges(oldTokens, oldSame), Ranges(newTokens, newSame));
    }

    /// <summary>
    /// The new line for each old line of a block, or -1. With equal counts the lines pair by order. With
    /// different counts only similar lines pair, the pairs never cross, and their total similarity is the
    /// highest one.
    /// </summary>
    public static int[] Pair(IReadOnlyList<string> removed, IReadOnlyList<string> added)
    {
        ArgumentNullException.ThrowIfNull(removed);
        ArgumentNullException.ThrowIfNull(added);
        var pairs = new int[removed.Count];
        Array.Fill(pairs, -1);
        if (removed.Count == 0 || added.Count == 0 || removed.Count + added.Count > MaxBlockLines)
        {
            return pairs;
        }

        if (removed.Count == added.Count)
        {
            for (var i = 0; i < pairs.Length; i++)
            {
                pairs[i] = i;
            }

            return pairs;
        }

        var removedIsShorter = removed.Count < added.Count;
        var shorter = (removedIsShorter ? removed : added).Select(Words).ToList();
        var longer = (removedIsShorter ? added : removed).Select(Words).ToList();
        // best[i, j] is the highest total for the lines from i and j on.
        var similarity = new double[shorter.Count, longer.Count];
        var best = new double[shorter.Count + 1, longer.Count + 1];
        for (var i = shorter.Count - 1; i >= 0; i--)
        {
            for (var j = longer.Count - 1; j >= 0; j--)
            {
                similarity[i, j] = Similarity(shorter[i], longer[j]);
                var paired = similarity[i, j] > 0 ? similarity[i, j] + best[i + 1, j + 1] : 0;
                best[i, j] = Math.Max(paired, Math.Max(best[i + 1, j], best[i, j + 1]));
            }
        }

        for (int i = 0, j = 0; i < shorter.Count && j < longer.Count;)
        {
            if (similarity[i, j] > 0 && best[i, j] == similarity[i, j] + best[i + 1, j + 1])
            {
                if (removedIsShorter)
                {
                    pairs[i] = j;
                }
                else
                {
                    pairs[j] = i;
                }

                i++;
                j++;
            }
            else if (best[i, j] == best[i, j + 1])
            {
                j++;
            }
            else
            {
                i++;
            }
        }

        return pairs;
    }

    private static (Dictionary<string, int> Counts, int Length) Words(string line)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var length = 0;
        if (line.Length <= MaxLineLength)
        {
            foreach (var token in Tokenize(line))
            {
                if (token.IsSpace)
                {
                    continue;
                }

                var word = line.Substring(token.Start, token.Length);
                counts[word] = counts.GetValueOrDefault(word) + 1;
                length += token.Length;
            }
        }

        return (counts, length);
    }

    // The share of the two lines that is in both, or 0 for lines that are not similar enough to pair.
    private static double Similarity(
        (Dictionary<string, int> Counts, int Length) first,
        (Dictionary<string, int> Counts, int Length) second)
    {
        var total = first.Length + second.Length;

        // Lines of very different lengths cannot reach the limit, so their words are not compared.
        if (total == 0 || Math.Min(first.Length, second.Length) * 200 < total * MinCommonPercent)
        {
            return 0;
        }

        if (first.Counts.Count > second.Counts.Count)
        {
            (first, second) = (second, first);
        }

        var common = 0;
        foreach (var (word, count) in first.Counts)
        {
            common += word.Length * Math.Min(count, second.Counts.GetValueOrDefault(word));
        }

        return common * 200 >= total * MinCommonPercent ? 2.0 * common / total : 0;
    }

    // A word is a run of letters and digits. A run of white space is one token, each other character is one.
    // Marks and joined characters stay with the character before them.
    private static List<Token> Tokenize(ReadOnlySpan<char> text)
    {
        var tokens = new List<Token>();
        var joinNext = false;
        for (var i = 0; i < text.Length;)
        {
            Rune.DecodeFromUtf16(text[i..], out var rune, out var length);
            var kind = Rune.IsLetterOrDigit(rune) ? TokenKind.Word
                : Rune.IsWhiteSpace(rune) ? TokenKind.Space
                : TokenKind.Other;
            var joins = joinNext || rune.Value == ZeroWidthJoiner || Rune.GetUnicodeCategory(rune)
                is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark;
            joinNext = rune.Value == ZeroWidthJoiner;
            if (tokens.Count > 0 && (joins || (kind != TokenKind.Other && tokens[^1].Kind == kind)))
            {
                tokens[^1] = tokens[^1] with { Length = tokens[^1].Length + length };
            }
            else
            {
                tokens.Add(new Token(i, length, kind));
            }

            i += length;
        }

        return tokens;
    }

    private static bool Same(ReadOnlySpan<char> oldText, Token oldToken, ReadOnlySpan<char> newText, Token newToken) =>
        oldText.Slice(oldToken.Start, oldToken.Length).SequenceEqual(newText.Slice(newToken.Start, newToken.Length));

    // The longest common subsequence of the middle tokens, weighted by their length. A middle that is too
    // large for the table counts as changed.
    private static void MarkCommon(
        ReadOnlySpan<char> oldText,
        List<Token> oldTokens,
        ReadOnlySpan<char> newText,
        List<Token> newTokens,
        int start,
        int oldCount,
        int newCount,
        bool[] oldSame,
        bool[] newSame)
    {
        if (oldCount == 0 || newCount == 0 || (long)oldCount * newCount > MaxTableCells)
        {
            return;
        }

        var best = new int[oldCount + 1, newCount + 1];
        for (var i = oldCount - 1; i >= 0; i--)
        {
            for (var j = newCount - 1; j >= 0; j--)
            {
                best[i, j] = Same(oldText, oldTokens[start + i], newText, newTokens[start + j])
                    ? best[i + 1, j + 1] + oldTokens[start + i].Length
                    : Math.Max(best[i + 1, j], best[i, j + 1]);
            }
        }

        for (int i = 0, j = 0; i < oldCount && j < newCount;)
        {
            if (Same(oldText, oldTokens[start + i], newText, newTokens[start + j]))
            {
                oldSame[start + i++] = true;
                newSame[start + j++] = true;
            }
            else if (best[i + 1, j] >= best[i, j + 1])
            {
                i++;
            }
            else
            {
                j++;
            }
        }
    }

    private static int WordLength(List<Token> tokens) => tokens.Sum(token => token.IsSpace ? 0 : token.Length);

    private static List<TextRange> Ranges(List<Token> tokens, bool[] same)
    {
        var ranges = new List<TextRange>();
        for (var i = 0; i < tokens.Count; i++)
        {
            if (same[i])
            {
                continue;
            }

            var token = tokens[i];
            if (ranges.Count > 0 && token.Start - (ranges[^1].Start + ranges[^1].Length) <= MaxJoinedGap)
            {
                ranges[^1] = ranges[^1] with { Length = token.Start + token.Length - ranges[^1].Start };
            }
            else
            {
                ranges.Add(new TextRange(token.Start, token.Length));
            }
        }

        // Each mark costs drawing work. A line with very many gets one mark over its whole changed middle.
        return ranges.Count <= MaxMarksPerLine
            ? ranges
            : [new TextRange(ranges[0].Start, ranges[^1].Start + ranges[^1].Length - ranges[0].Start)];
    }

    private enum TokenKind
    {
        Word,
        Space,
        Other,
    }

    private readonly record struct Token(int Start, int Length, TokenKind Kind)
    {
        public bool IsSpace => Kind == TokenKind.Space;
    }
}
