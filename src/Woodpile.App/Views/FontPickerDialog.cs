using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Woodpile.App.Themes;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

public sealed class FontPickerDialog : DialogBase
{
    private const string SystemDefaultLabel = "System default";
    private const string LoadingLabel = "Loading fonts…";

    private readonly ListBox _familyList;
    private readonly TextBox _filterBox;
    private readonly ListBox _weightList;
    private readonly TextBox _sampleBox;
    private readonly Slider _sizeSlider;
    private readonly TextBox _sizeBox;
    private readonly Button _useFontButton;
    private List<FamilyEntry> _families = [new FamilyEntry(SystemDefaultLabel, null)];
    private readonly List<FontWeight> _weights = [];
    private double _currentSize;
    private bool _syncing;
    private bool _loadingFamilies = true;

    public FontPickerDialog(string title, FontSelection initial)
        : base(title, new DialogSizing(640, 560, 560, 480, DialogResize.Both))
    {
        var normalized = initial.Normalize();
        _currentSize = normalized.Size;

        _filterBox = WithHint(new TextBox
        {
            PlaceholderText = "Filter fonts...",
        }, "Filter the font list by name.");
        _familyList = new ListBox { Background = Avalonia.Media.Brushes.Transparent, Padding = ScrollGutter };
        _weightList = new ListBox { Background = Avalonia.Media.Brushes.Transparent, Padding = ScrollGutter };
        _familyList.Classes.Add("flat");
        _weightList.Classes.Add("flat");
        _sampleBox = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            Height = 120,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            VerticalContentAlignment = VerticalAlignment.Top,
            Text = "The quick brown fox jumped over the lazy dog\nThe quick brown fox jumped over the lazy dog\nThe quick brown fox jumped over the lazy dog",
        };
        _sizeSlider = new Slider
        {
            Minimum = 8,
            Maximum = 32,
            TickFrequency = 1,
            IsSnapToTickEnabled = false,
            Value = _currentSize,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _sizeBox = WithHint(new TextBox
        {
            Text = _currentSize.ToString("0.#", CultureInfo.InvariantCulture),
        }, "Font size in points, from 8 to 32.");

        var familyPanel = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,*"),
            RowSpacing = UiTokens.Space(8),
        };
        familyPanel.Children.Add(new TextBlock { Text = "Font Family", Classes = { "strong" } });
        Grid.SetRow(_filterBox, 1);
        familyPanel.Children.Add(_filterBox);
        Grid.SetRow(_familyList, 2);
        familyPanel.Children.Add(_familyList);

        var sizeRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,64"),
            ColumnSpacing = UiTokens.Space(8),
        };
        sizeRow.Children.Add(new TextBlock { Text = "Size:", VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(_sizeSlider, 1);
        sizeRow.Children.Add(_sizeSlider);
        Grid.SetColumn(_sizeBox, 2);
        sizeRow.Children.Add(_sizeBox);
        WithHint(sizeRow, "Font size in points, from 8 to 32.");

        var rightPanel = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*,Auto,Auto"),
            RowSpacing = UiTokens.Space(8),
        };
        rightPanel.Children.Add(new TextBlock { Text = "Weight", Classes = { "strong" } });
        Grid.SetRow(_weightList, 1);
        rightPanel.Children.Add(_weightList);
        var sizeLabel = new TextBlock { Text = "Size", Margin = new Thickness(0, UiTokens.Space(4), 0, 0), Classes = { "strong" } };
        Grid.SetRow(sizeLabel, 2);
        rightPanel.Children.Add(sizeLabel);
        Grid.SetRow(sizeRow, 3);
        rightPanel.Children.Add(sizeRow);

        var samplePanel = new StackPanel { Spacing = UiTokens.Space(8) };
        samplePanel.Children.Add(new TextBlock { Text = "Sample Text", Classes = { "strong" } });
        samplePanel.Children.Add(_sampleBox);

        var contentGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*"),
            RowDefinitions = new RowDefinitions("*,Auto"),
            ColumnSpacing = UiTokens.Space(16),
            RowSpacing = UiTokens.Space(12),
        };
        contentGrid.Children.Add(familyPanel);
        Grid.SetColumn(rightPanel, 1);
        contentGrid.Children.Add(rightPanel);
        Grid.SetRow(samplePanel, 1);
        Grid.SetColumnSpan(samplePanel, 2);
        contentGrid.Children.Add(samplePanel);

        SetBody(contentGrid);
        AddCancelButton("Cancel", () => Close(null));
        _useFontButton = AddPrimaryButton("Use font", Submit);

        _familyList.ItemsSource = new[] { LoadingLabel };
        _familyList.IsEnabled = false;
        _useFontButton.IsEnabled = false;
        PopulateWeights(normalized.Weight);

        _filterBox.TextChanged += (_, _) =>
        {
            if (!_loadingFamilies)
            {
                UpdateFamilyFilter(_familyList.SelectedItem as string);
            }
        };
        _familyList.SelectionChanged += (_, _) => OnFamilyChanged();
        _weightList.SelectionChanged += (_, _) => UpdateSample();
        _sizeSlider.ValueChanged += (_, e) =>
        {
            if (_syncing)
            {
                return;
            }

            _currentSize = Math.Clamp(Math.Round(e.NewValue), 8, 32);
            _syncing = true;
            _sizeBox.Text = _currentSize.ToString("0.#", CultureInfo.InvariantCulture);
            _syncing = false;
            UpdateSample();
        };
        _sizeBox.TextChanged += (_, _) =>
        {
            if (_syncing)
            {
                return;
            }

            if (!double.TryParse(_sizeBox.Text?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
                || !double.IsFinite(value))
            {
                return;
            }

            _currentSize = Math.Clamp(value, 8, 32);
            _syncing = true;
            _sizeSlider.Value = _currentSize;
            _syncing = false;
            UpdateSample();
        };

        _ = LoadFamiliesAsync(normalized);
    }

    private async Task LoadFamiliesAsync(FontSelection initial)
    {
        List<FamilyEntry> entries;
        string? failure = null;
        try
        {
            entries = await Task.Run(CollectFamilies);
        }
        catch (Exception exception)
        {
            entries = [new FamilyEntry(SystemDefaultLabel, null)];
            failure = UiErrors.Failed("Could not load the font list. Only the system default font is available.", exception);
        }

        _families = entries;
        _loadingFamilies = false;
        _familyList.IsEnabled = true;
        UpdateFamilyFilter(ResolveInitialFamily(initial.Family));
        PopulateWeights(initial.Weight);
        if (failure is not null)
        {
            SetFooterText(failure, isError: true);
        }
    }

    private static List<FamilyEntry> CollectFamilies()
    {
        var entries = new List<FamilyEntry> { new(SystemDefaultLabel, null) };
        try
        {
            entries.AddRange(FontManager.Current.SystemFonts
                .GroupBy(family => family.Name, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First())
                .Where(family => FontSafety.CanLoadFamilyName(family.Name))
                .OrderBy(family => family.Name, StringComparer.OrdinalIgnoreCase)
                .Select(family => new FamilyEntry(family.Name, new FontFamily(family.Name))));
        }
        catch (Exception exception) when (exception is InvalidOperationException or PlatformNotSupportedException)
        {
        }

        return entries;
    }

    private string ResolveInitialFamily(string family)
    {
        if (string.IsNullOrWhiteSpace(family))
        {
            return SystemDefaultLabel;
        }

        var candidates = family
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(part => part.Trim().Trim('\'', '"'))
            .Where(part => part.Length > 0)
            .ToList();

        foreach (var candidate in candidates)
        {
            var match = _families.FirstOrDefault(entry =>
                string.Equals(entry.Name, candidate, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                return match.Name;
            }
        }

        return SystemDefaultLabel;
    }

    private void UpdateFamilyFilter(string? preferredSelection)
    {
        var filter = _filterBox.Text?.Trim() ?? string.Empty;
        var names = _families
            .Where(entry => filter.Length == 0 || entry.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))
            .Select(entry => entry.Name)
            .ToList();
        _familyList.ItemsSource = names;
        if (names.Count == 0)
        {
            _familyList.SelectedItem = null;
            return;
        }

        if (!string.IsNullOrEmpty(preferredSelection) && names.Contains(preferredSelection, StringComparer.Ordinal))
        {
            _familyList.SelectedItem = preferredSelection;
        }
        else
        {
            _familyList.SelectedIndex = 0;
        }
    }

    private void OnFamilyChanged()
    {
        if (_syncing)
        {
            return;
        }

        PopulateWeights(GetSelectedWeight() ?? FontWeight.Normal);
    }

    private void PopulateWeights(FontWeight preferredWeight)
    {
        var family = GetSelectedFamily()?.Family;
        var weights = new List<FontWeight>();
        if (family is not null)
        {
            try
            {
                foreach (var typeface in family.FamilyTypefaces)
                {
                    if (!weights.Contains(typeface.Weight))
                    {
                        weights.Add(typeface.Weight);
                    }
                }
            }
            catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
            {
            }
        }

        if (weights.Count == 0)
        {
            weights.Add(FontWeight.Normal);
        }

        weights = weights.OrderBy(weight => (int)weight).ToList();
        _weights.Clear();
        _weights.AddRange(weights);
        _syncing = true;
        _weightList.ItemsSource = _weights.Select(weight => weight.ToString()).ToList();
        var selectedIndex = _weights.IndexOf(preferredWeight);
        if (selectedIndex < 0)
        {
            selectedIndex = _weights.IndexOf(FontWeight.Normal);
        }

        _weightList.SelectedIndex = selectedIndex >= 0 ? selectedIndex : 0;
        _syncing = false;
        UpdateSample();
    }

    private FamilyEntry? GetSelectedFamily()
    {
        var name = _familyList.SelectedItem as string;
        return name is null
            ? null
            : _families.FirstOrDefault(entry => string.Equals(entry.Name, name, StringComparison.Ordinal));
    }

    private FontWeight? GetSelectedWeight()
    {
        var index = _weightList.SelectedIndex;
        return index >= 0 && index < _weights.Count ? _weights[index] : null;
    }

    private void UpdateSample()
    {
        var selected = GetSelectedFamily();
        var weight = GetSelectedWeight() ?? FontWeight.Normal;
        var usable = selected?.Family is null
            || FontSafety.CanLoadFamilyName(selected.Family.Name, FontStyle.Normal, weight, FontStretch.Normal);
        if (usable)
        {
            SetFooterText(null);
            _useFontButton.IsEnabled = !_loadingFamilies;
        }
        else
        {
            SetFooterText("This font cannot be loaded. Choose another font.", isError: true);
            _useFontButton.IsEnabled = false;
        }

        _sampleBox.FontFamily = usable ? selected?.Family ?? FontFamily.Default : FontFamily.Default;
        _sampleBox.FontStyle = FontStyle.Normal;
        _sampleBox.FontWeight = weight;
        _sampleBox.FontStretch = FontStretch.Normal;
        _sampleBox.FontSize = _currentSize;
    }

    private void Submit()
    {
        if (_loadingFamilies || !_useFontButton.IsEnabled)
        {
            return;
        }

        var selectedFamily = GetSelectedFamily();
        var weight = GetSelectedWeight() ?? FontWeight.Normal;
        Close(new FontSelection(
            selectedFamily?.Family?.Name ?? string.Empty,
            _currentSize,
            weight));
    }

    private sealed record FamilyEntry(string Name, FontFamily? Family);
}
