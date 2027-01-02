using System.Text.RegularExpressions;
using System.Xml.Linq;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

public sealed class UiStyleGuardTests
{
    private static readonly string AppRoot = Path.Combine(RepositoryRoot.Locate(), "src", "Woodpile.App");

    private static readonly string ViewModelsRoot = Path.Combine(RepositoryRoot.Locate(), "src", "Woodpile.App.ViewModels");

    private static readonly string AllowListPath = Path.Combine(
        RepositoryRoot.Locate(), "tests", "Woodpile.Tests", "App", "UiStyleAllowList.txt");

    private static readonly string[] SkippedFolders = ["Themes", "bin", "obj"];

    private static readonly SourceRule[] SourceRules =
    [
        new("font-size", ".axaml", new Regex(@"\bFontSize=""")),
        new("font-size", ".cs", new Regex(@"\bFontSize\s*=(?!=)")),
        new("font-weight", ".axaml", new Regex(@"\bFontWeight=""")),
        new("font-weight", ".cs", new Regex(@"\bFontWeight\s*=(?!=)")),
        new("font-family", "*", new Regex(@"Cascadia Mono")),
        new("spacing", ".axaml", new Regex(@"\b(Margin|Padding|Spacing|ColumnSpacing|RowSpacing)=""-?\d")),
        new("spacing", ".cs", new Regex(@"new Thickness\((?![^)]*UiTokens)\s*-?\d|\b(Spacing|ColumnSpacing|RowSpacing)\s*=\s*\d")),
        new("shape", ".axaml", new Regex(@"\b(CornerRadius|BorderThickness)=""\d")),
        new("shape", ".cs", new Regex(@"new CornerRadius\(\s*\d")),
        new("color", "*", new Regex(@"""#[0-9A-Fa-f]{6}([0-9A-Fa-f]{2})?""|Color\.(Parse|FromRgb|FromArgb)")),
        new("named-brush", ".cs", new Regex(@"Brushes\.(?!Transparent\b)\w+"), "Views", "Woodpile.App.ViewModels"),
        new("symbol", "*", new Regex("[\u2190-\u21FF\u25A0-\u25FF\u2600-\u27BF]|\\uD83C[\\uDC00-\\uDFFF]|\\uD83D[\\uDC00-\\uDFFF]|\\uD83E[\\uDC00-\\uDFFF]")),
        new("plural", "*", new Regex(@"\w\(s\)")),
        new("raw-exception", ".cs", new Regex(@"(StatusMessage|Header|Summary)\s*=.*\bexception\.Message\b"), "Woodpile.App.ViewModels"),
        new("fixed-width-field", ".cs", new Regex(@"WithWidth\(new (TextBox|ComboBox|AutoCompleteBox)\b"), "Views"),
        new("form-row-stacked", ".cs", new Regex(@"SetNarrow|StackBreakpoint"), "Views"),
    ];

    [Fact]
    public void Sources_FollowTheDesignSystemAndUiRules()
    {
        var violations = new List<Violation>();
        foreach (var file in SourceFiles())
        {
            var relative = Relative(file);
            var extension = Path.GetExtension(file);
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                var trimmed = lines[i].Trim();
                if (trimmed.StartsWith("//", StringComparison.Ordinal))
                {
                    continue;
                }

                foreach (var rule in SourceRules)
                {
                    if (rule.Applies(relative, extension) && rule.Pattern.IsMatch(lines[i]))
                    {
                        violations.Add(new Violation(relative, i + 1, rule.Name, trimmed));
                    }
                }
            }

            if (extension == ".cs")
            {
                AddMultiLineCsViolations(relative, string.Join('\n', lines), violations);
            }
        }

        AddIconOnlyButtonViolations(violations);
        AddStyleSizeViolations(violations);
        AddDialogButtonViolations(violations);
        AddPlaceholderViolations(violations);
        AddSettingsRowViolations(violations);
        var problems = FindAllowListProblems(violations, File.ReadAllLines(AllowListPath));
        Assert.True(problems.Count == 0, Environment.NewLine + string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void UiStyleGuard_TwoEqualViolationsNeedTwoEntries()
    {
        var violations = new[] { new Violation("View.axaml", 1, "spacing", "Margin=\"8\""), new Violation("View.axaml", 2, "spacing", "Margin=\"8\"") };
        var problems = FindAllowListProblems(violations, ["View.axaml | spacing | Margin=\"8\" | old"]);
        Assert.Equal("View.axaml:2: spacing: Margin=\"8\"", Assert.Single(problems));
    }

    [Fact]
    public void UiStyleGuard_TwoEqualEntriesCoverTwoViolations()
    {
        var violations = new[] { new Violation("View.axaml", 1, "spacing", "Margin=\"8\""), new Violation("View.axaml", 2, "spacing", "Margin=\"8\"") };
        Assert.Empty(FindAllowListProblems(violations, ["View.axaml | spacing | Margin=\"8\" | old", "View.axaml | spacing | Margin=\"8\" | old"]));
    }

    [Fact]
    public void UiStyleGuard_ExtraEqualEntryIsStale()
    {
        var violations = new[] { new Violation("View.axaml", 1, "spacing", "Margin=\"8\"") };
        var problems = FindAllowListProblems(violations, ["View.axaml | spacing | Margin=\"8\" | old", "View.axaml | spacing | Margin=\"8\" | old"]);
        Assert.Equal("Stale allow list entry: View.axaml | spacing | Margin=\"8\"", Assert.Single(problems));
    }

    [Fact]
    public void UiStyleGuard_WildcardEntryIsRejected()
    {
        var problems = FindAllowListProblems([new Violation("View.axaml", 1, "spacing", "Margin=\"8\"")], ["View.axaml | spacing | * | old"]);
        Assert.Contains(problems, problem => problem.Contains("wildcard", StringComparison.OrdinalIgnoreCase));
    }

    private static void AddMultiLineCsViolations(string relative, string text, List<Violation> violations)
    {
        if (!relative.StartsWith("src/Woodpile.App/Views/", StringComparison.Ordinal))
        {
            return;
        }

        foreach (Match match in Regex.Matches(text, @"new TextBox\s*\{[^;]*?AcceptsReturn\s*=\s*true[^;]*?\}", RegexOptions.Singleline))
        {
            if (Regex.IsMatch(match.Value, @"\bHeight\s*="))
            {
                violations.Add(new Violation(relative, LineOf(text, match.Index), "multiline-height", "TextBox with AcceptsReturn and Height"));
            }
        }

        foreach (Match match in Regex.Matches(text, @"base\([^;{]*DialogResize\.Both[^;{]*\)", RegexOptions.Singleline))
        {
            // A null height means DialogBase fits the height to the content and uses it as the minimum.
            var hasMinHeight = Regex.IsMatch(match.Value, @"new DialogSizing\([^,]+,[^,]+,[^,]+,\s*(?!\s*null)[^,]+,\s*DialogResize\.Both");
            var fitsContent = Regex.IsMatch(match.Value, @"new DialogSizing\([^,]+,\s*null\s*,");
            if (!hasMinHeight && !fitsContent)
            {
                violations.Add(new Violation(relative, LineOf(text, match.Index), "resize-min-size", "DialogResize.Both without a minimum height"));
            }
        }
    }

    private static void AddIconOnlyButtonViolations(List<Violation> violations)
    {
        foreach (var path in Directory.EnumerateFiles(Path.Combine(AppRoot, "Views"), "*.axaml", SearchOption.AllDirectories))
        {
            var document = XDocument.Load(path, LoadOptions.SetLineInfo);
            foreach (var button in document.Descendants().Where(e => e.Name.LocalName is "Button" or "ToggleButton"))
            {
                var hasText = button.Attribute("Content") is not null
                    || button.Descendants().Any(e => e.Name.LocalName is "TextBlock" or "Run" or "FadingTextBlock"
                        && !IsBadgeText(e));
                if (hasText)
                {
                    continue;
                }

                var hasTip = button.Attributes().Any(a => a.Name.LocalName == "ToolTip.Tip");
                var hasName = button.Attributes().Any(a => a.Name.LocalName == "AutomationProperties.Name");
                if (!hasTip || !hasName)
                {
                    var line = ((System.Xml.IXmlLineInfo)button).LineNumber;
                    var source = File.ReadAllLines(path)[line - 1].Trim();
                    violations.Add(new Violation(Relative(path), line, "icon-button-name", source));
                }
            }
        }
    }

    // The number in a badge does not say what a button does.
    private static bool IsBadgeText(XElement element) =>
        ((string?)element.Attribute("Classes"))?.Split(' ').Contains("badge") == true;

    private static void AddStyleSizeViolations(List<Violation> violations)
    {
        var path = Path.Combine(AppRoot, "Themes", "Styles.axaml");
        var relative = Relative(path);
        var document = XDocument.Load(path, LoadOptions.SetLineInfo);
        foreach (var style in document.Descendants().Where(e => e.Name.LocalName == "Style"))
        {
            var selector = (string?)style.Attribute("Selector") ?? string.Empty;
            var line = ((System.Xml.IXmlLineInfo)style).LineNumber;
            foreach (var setter in style.Elements().Where(e => e.Name.LocalName == "Setter"))
            {
                var property = (string?)setter.Attribute("Property");
                var value = (string?)setter.Attribute("Value") ?? string.Empty;
                if (property == "FontSize" && (value.Contains("UiFont9") || value.Contains("UiFont10"))
                    && !selector.StartsWith("TextBlock.badge", StringComparison.Ordinal))
                {
                    violations.Add(new Violation(relative, line, "text-size", $"{selector}: {value}"));
                }

                if (property == "MinHeight" && selector.StartsWith("Button.", StringComparison.Ordinal)
                    && int.TryParse(value, out var minHeight) && minHeight is > 0 and < 24)
                {
                    violations.Add(new Violation(relative, line, "target-size", $"{selector}: MinHeight {value}"));
                }
            }
        }
    }

    private static void AddDialogButtonViolations(List<Violation> violations)
    {
        var weakTexts = new[] { "Close", "OK", "Cancel" };
        foreach (var file in Directory.GetFiles(Path.Combine(AppRoot, "Views", "Dialogs"), "*Dialog.cs"))
        {
            var lines = File.ReadAllLines(file);
            var primary = lines
                .Select((text, index) => (text, index))
                .Where(x => Regex.IsMatch(x.text, @"\b(AddPrimaryButton|AddDangerButton)\(|DialogButtonKind\.(Primary|Danger)\b")
                    && !x.text.Contains("DialogButtonKind.Primary => ", StringComparison.Ordinal))
                .ToList();
            var isBase = Path.GetFileName(file) == "DialogBase.cs";
            if (isBase)
            {
                continue;
            }

            if (primary.Count > 1)
            {
                // ConfirmDialog picks one of two buttons at run time.
                foreach (var (text, index) in primary.Skip(1))
                {
                    violations.Add(new Violation(Relative(file), index + 1, "one-primary-button", text.Trim()));
                }
            }

            foreach (var (text, index) in primary)
            {
                if (weakTexts.Any(w => text.Contains($"\"{w}\"", StringComparison.Ordinal)))
                {
                    violations.Add(new Violation(Relative(file), index + 1, "primary-button-text", text.Trim()));
                }
            }
        }
    }

    private static void AddPlaceholderViolations(List<Violation> violations)
    {
        foreach (var file in Directory.GetFiles(Path.Combine(AppRoot, "Views", "Dialogs"), "*Dialog.cs"))
        {
            var text = File.ReadAllText(file);
            var placeholders = Regex.Matches(text, @"PlaceholderText\s*=\s*""([^""]+)""").Select(m => m.Groups[1].Value);
            var labels = Regex.Matches(text, @"(?:Labeled|LabeledFill|AddRow)\(\s*(?:[\w.]+,\s*)?""([^""]+)""").Select(m => m.Groups[1].Value)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var placeholder in placeholders)
            {
                if (labels.Contains(placeholder))
                {
                    var index = Array.FindIndex(File.ReadAllLines(file), l => l.Contains($"\"{placeholder}\"") && l.Contains("PlaceholderText"));
                    violations.Add(new Violation(Relative(file), index + 1, "placeholder-is-label", placeholder));
                }
            }
        }
    }

    private static void AddSettingsRowViolations(List<Violation> violations)
    {
        var path = Path.Combine(AppRoot, "Views", "Dialogs", "SettingsDialog.cs");
        var lines = File.ReadAllLines(path);
        for (var i = 0; i < lines.Length; i++)
        {
            if (Regex.IsMatch(lines[i], @"(?<![\w.])Row\("))
            {
                violations.Add(new Violation(Relative(path), i + 1, "settings-form-row", lines[i].Trim()));
            }
        }
    }

    private static List<string> FindAllowListProblems(IEnumerable<Violation> violations, IEnumerable<string> allowListLines)
    {
        var allowed = allowListLines
            .Select((text, index) => (text, index))
            .Where(x => x.text.Trim().Length > 0 && !x.text.TrimStart().StartsWith('#'))
            .Select(x => (Entry: x.text.Split(" | ", 4), x.index))
            .ToList();
        var problems = new List<string>();
        foreach (var (entry, index) in allowed)
        {
            if (entry.Length != 4 || entry[3].Trim().Length == 0)
            {
                problems.Add($"UiStyleAllowList.txt:{index + 1}: use 'path | rule | line | reason' and give a reason.");
            }
            else if (entry[2] == "*")
            {
                problems.Add($"UiStyleAllowList.txt:{index + 1}: wildcard entries are not supported.");
            }
        }

        var entries = allowed.Where(x => x.Entry.Length == 4 && x.Entry[2] != "*").Select(x => x.Entry).ToList();
        var used = new HashSet<int>();
        foreach (var violation in violations)
        {
            var match = Enumerable.Range(0, entries.Count).FirstOrDefault(i =>
                !used.Contains(i) && entries[i][0] == violation.Path && entries[i][1] == violation.Rule
                && entries[i][2] == violation.Text, -1);

            if (match >= 0)
            {
                used.Add(match);
            }
            else
            {
                problems.Add($"{violation.Path}:{violation.Line}: {violation.Rule}: {violation.Text}");
            }
        }

        for (var i = 0; i < entries.Count; i++)
        {
            if (!used.Contains(i))
            {
                problems.Add($"Stale allow list entry: {entries[i][0]} | {entries[i][1]} | {entries[i][2]}");
            }
        }

        return problems;
    }

    private static IEnumerable<string> SourceFiles() =>
        new[] { AppRoot, ViewModelsRoot }
            .SelectMany(root => Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories))
            .Where(f => f.EndsWith(".axaml", StringComparison.Ordinal) || f.EndsWith(".cs", StringComparison.Ordinal))
            .Where(f => !Relative(f).Split('/').Skip(2).Take(1).Any(folder => SkippedFolders.Contains(folder))
                && !Relative(f).Contains("/bin/") && !Relative(f).Contains("/obj/"));

    private static string Relative(string path) =>
        Path.GetRelativePath(RepositoryRoot.Locate(), path).Replace('\\', '/');

    private static int LineOf(string text, int index) => text.AsSpan(0, index).Count('\n') + 1;

    private sealed record Violation(string Path, int Line, string Rule, string Text);

    private sealed class SourceRule(string name, string extension, Regex pattern, params string[] folders)
    {
        public string Name { get; } = name;

        public Regex Pattern { get; } = pattern;

        public bool Applies(string relativePath, string fileExtension) =>
            (extension == "*" || extension == fileExtension)
            && (folders.Length == 0 || folders.Any(f => relativePath.Contains($"/{f}/", StringComparison.Ordinal)));
    }
}
