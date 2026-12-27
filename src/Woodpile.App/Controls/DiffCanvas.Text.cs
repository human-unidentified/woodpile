using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Media.TextFormatting;
using Avalonia.Utilities;
using Avalonia.VisualTree;
using Avalonia.Styling;
using Woodpile.App.Highlighting;
using Woodpile.App.Themes;
using Woodpile.App.ViewModels;
using Woodpile.App.ViewModels.Syntax;
using Woodpile.Git.Model;
using Woodpile.Git.Ops;
using Woodpile.Platform.Storage;

namespace Woodpile.App.Controls;

internal sealed partial class DiffCanvas : Control
{
    private double CharWidth => _charWidth ??= new FormattedText(
        new string('0', 32),
        CultureInfo.InvariantCulture,
        FlowDirection.LeftToRight,
        _typeface,
        _fontSize,
        Brushes.Black).Width / 32;

    private void ClearTextCaches()
    {
        ClearInlineCache();
        ClearSideCache();
        _syntaxStyles.Clear();
        ColoredTextCount = 0;
    }

    private void ClearInlineCache()
    {
        foreach (var texts in _textCache.Values)
        {
            texts.Colored?.Dispose();
        }

        _textCache.Clear();
    }

    private void ClearSideCache()
    {
        foreach (var texts in _sideCache.Values)
        {
            texts.LeftColored?.Dispose();
            texts.RightColored?.Dispose();
        }

        _sideCache.Clear();
    }


    // FormattedText shapes its runs again on each draw. A TextLayout keeps them, and a colored row
    // has many runs.
    // A row with marks has a layout too: the marks come from the positions of its glyphs.
    private TextLayout? CreateColored(
        DiffLine line,
        int file,
        bool oldSide,
        IReadOnlyList<TextRange>? parts,
        out Rect[]? marks)
    {
        marks = null;
        if (line.Kind is not (DiffLineKind.Context or DiffLineKind.Added or DiffLineKind.Removed))
        {
            return null;
        }

        var marked = parts is { Count: > 0 } ? DrawnRanges(line.Text, parts) : [];
        var styles = SyntaxStyles(line, file, oldSide, marked);
        if (styles is null && marked.Count == 0)
        {
            return null;
        }

        var layout = new TextLayout(DrawnText(line.Text), _typeface, _fontSize, _foreground, textStyleOverrides: styles);
        if (styles is not null)
        {
            ColoredTextCount++;
        }

        if (marked.Count > 0)
        {
            marks = MarkGeometry.Of(layout.TextLines[0], marked);
        }

        return layout;
    }

    // The parts of the line as ranges of the drawn text.
    private static List<TextRange> DrawnRanges(string text, IReadOnlyList<TextRange> parts)
    {
        var ranges = new List<TextRange>(parts.Count);
        var source = 0;
        var drawn = 0;
        foreach (var part in parts)
        {
            var start = DiffTextSelection.DrawnLength(text, source, part.Start, drawn);
            source = part.Start + part.Length;
            drawn = DiffTextSelection.DrawnLength(text, part.Start, source, start);
            if (drawn > start)
            {
                ranges.Add(new TextRange(start, drawn - start));
            }
        }

        return ranges;
    }

    private List<ValueSpan<TextRunProperties>>? SyntaxStyles(
        DiffLine line,
        int file,
        bool oldSide,
        IReadOnlyList<TextRange> marked)
    {
        if (_syntax?.ColorsOf(file) is not { } colors
            || (oldSide ? colors.Old : colors.New) is not { } side
            || (oldSide ? line.OldNo : line.NewNo) is not { } number)
        {
            return null;
        }

        var palette = side.Palette(_syntax.Theme(_cachedDarkTheme == true));
        var source = 0;
        var drawn = 0;
        List<ValueSpan<TextRunProperties>>? styles = null;
        foreach (var span in side.SpansFor(number, line.Text))
        {
            if (palette[span.ScopeId] is not { } color)
            {
                continue;
            }

            var start = DiffTextSelection.DrawnLength(line.Text, source, span.Start, drawn);
            source = span.Start + span.Length;
            drawn = DiffTextSelection.DrawnLength(line.Text, span.Start, source, start);
            if (drawn > start)
            {
                foreach (var (piece, onMark) in DiffWordMarks.Split(new TextRange(start, drawn - start), marked))
                {
                    var style = SyntaxStyle(color, onMark);
                    (styles ??= []).Add(new ValueSpan<TextRunProperties>(piece.Start, piece.Length, style));
                }
            }
        }

        return styles;
    }

    private TextRunProperties SyntaxStyle(SyntaxColor color, bool onMark)
    {
        if (!_syntaxStyles.TryGetValue((color, onMark), out var cached))
        {
            var backgrounds = onMark ? _wordBackgrounds : _syntaxBackgrounds;
            var readable = SyntaxContrast.Readable(color, _cachedDarkTheme == true, backgrounds);
            var brush = new ImmutableSolidColorBrush(Color.FromRgb(readable.R, readable.G, readable.B));
            cached = (
                new SyntaxColor(readable.R, readable.G, readable.B),
                new GenericTextRunProperties(_typeface, _fontSize, foregroundBrush: brush));
            _syntaxStyles.Add((color, onMark), cached);
        }

        return cached.Style;
    }

    private static void DrawBody(DrawingContext context, FormattedText plain, TextLayout? colored, Point origin)
    {
        if (colored is null)
        {
            context.DrawText(plain, origin);
        }
        else
        {
            colored.Draw(context, origin);
        }
    }

    private FormattedText? CreateMarker(DiffLineKind kind) => kind switch
    {
        DiffLineKind.Added => CreateText("+", _addedMarker, bold: true),
        DiffLineKind.Removed => CreateText("-", _removedMarker, bold: true),
        _ => null,
    };

    private FormattedText CreateText(string text, IBrush foreground, bool bold = false)
    {
        return new FormattedText(
            DrawnText(text),
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            bold ? _boldTypeface : _typeface,
            _fontSize,
            foreground);
    }

    private static string DrawnText(string text) =>
        DiffTextSelection.ExpandTabs(text.Contains('\r') ? text.Replace("\r", string.Empty) : text);

    private readonly record struct CachedLineTexts(
        FormattedText? OldLine,
        FormattedText? NewLine,
        FormattedText Body,
        FormattedText? Marker,
        TextLayout? Colored,
        Rect[]? Marks);

    private readonly record struct CachedSideBySideTexts(
        FormattedText? LeftNumber,
        FormattedText? LeftBody,
        FormattedText? RightNumber,
        FormattedText? RightBody,
        FormattedText? LeftMarker,
        FormattedText? RightMarker,
        TextLayout? LeftColored,
        TextLayout? RightColored,
        Rect[]? LeftMarks,
        Rect[]? RightMarks);

    private readonly record struct HunkHitTarget(Rect Rect, HunkItem Hunk, bool IsDiscard);
}
