using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

public sealed class FontPickerDialog : Window
{
    private const string SystemDefaultLabel = "System default";

    private readonly ListBox _familyList;
    private readonly TextBox _filterBox;
    private readonly ListBox _weightList;
    private readonly TextBox _sampleBox;
    private readonly Slider _sizeSlider;
    private readonly TextBox _sizeBox;
    private readonly List<FamilyEntry> _families;
    private readonly List<FontWeight> _weights = [];
    private double _currentSize;
    private bool _syncing;

    public FontPickerDialog(string title, FontSelection initial)
    {
        var normalized = initial.Normalize();
        _currentSize = normalized.Size;
        Title = title;
        Width = 900;
        Height = 540;
        MinWidth = 760;
        MinHeight = 440;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _families = [new FamilyEntry(SystemDefaultLabel, null)];
        try
        {
            _families.AddRange(FontManager.Current.SystemFonts
                .GroupBy(family => family.Name, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First())
                .OrderBy(family => family.Name, StringComparer.OrdinalIgnoreCase)
                .Select(family => new FamilyEntry(family.Name, family)));
        }
        catch (Exception exception) when (exception is InvalidOperationException or PlatformNotSupportedException)
        {
        }

        _filterBox = new TextBox
        {
            PlaceholderText = "Filter fonts...",
            Margin = new Thickness(0, 0, 0, 6),
        };
        _familyList = new ListBox { Background = Avalonia.Media.Brushes.Transparent };
        _weightList = new ListBox { Background = Avalonia.Media.Brushes.Transparent };
        _sampleBox = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            Height = 220,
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
        _sizeBox = new TextBox
        {
            Text = _currentSize.ToString("0.#", CultureInfo.InvariantCulture),
            Width = 64,
        };

        var familyPanel = new StackPanel { Spacing = 6 };
        familyPanel.Children.Add(new TextBlock { Text = "Font Family", FontWeight = FontWeight.SemiBold });
        familyPanel.Children.Add(_filterBox);
        familyPanel.Children.Add(_familyList);

        var weightPanel = new StackPanel { Spacing = 6 };
        weightPanel.Children.Add(new TextBlock { Text = "Weight", FontWeight = FontWeight.SemiBold });
        weightPanel.Children.Add(_weightList);

        var samplePanel = new StackPanel { Spacing = 6 };
        samplePanel.Children.Add(new TextBlock { Text = "Sample Text", FontWeight = FontWeight.SemiBold });
        samplePanel.Children.Add(_sampleBox);
        var sizeRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            ColumnSpacing = 8,
        };
        sizeRow.Children.Add(new TextBlock { Text = "Size:", VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(_sizeSlider, 1);
        sizeRow.Children.Add(_sizeSlider);
        Grid.SetColumn(_sizeBox, 2);
        sizeRow.Children.Add(_sizeBox);
        samplePanel.Children.Add(sizeRow);

        var contentGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("260,16,240,16,*"),
        };
        contentGrid.Children.Add(familyPanel);
        Grid.SetColumn(weightPanel, 2);
        contentGrid.Children.Add(weightPanel);
        Grid.SetColumn(samplePanel, 4);
        contentGrid.Children.Add(samplePanel);

        var okButton = new Button { Content = "OK", IsDefault = true, MinWidth = 80 };
        var cancelButton = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80 };
        okButton.Click += (_, _) => Submit();
        cancelButton.Click += (_, _) => Close(null);
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Children = { cancelButton, okButton },
        };

        var root = new Grid
        {
            RowDefinitions = new RowDefinitions("*,Auto"),
            Margin = new Thickness(14),
            RowSpacing = 12,
        };
        root.Children.Add(contentGrid);
        Grid.SetRow(buttons, 1);
        root.Children.Add(buttons);
        Content = root;

        var initialFamily = ResolveInitialFamily(normalized.Family);
        UpdateFamilyFilter(initialFamily);
        PopulateWeights(normalized.Weight);

        _filterBox.TextChanged += (_, _) => UpdateFamilyFilter(_familyList.SelectedItem as string);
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
        var family = GetSelectedFamily()?.Family ?? FontFamily.Default;
        var weight = GetSelectedWeight() ?? FontWeight.Normal;
        _sampleBox.FontFamily = family;
        _sampleBox.FontStyle = FontStyle.Normal;
        _sampleBox.FontWeight = weight;
        _sampleBox.FontStretch = FontStretch.Normal;
        _sampleBox.FontSize = _currentSize;
    }

    private void Submit()
    {
        var selectedFamily = GetSelectedFamily();
        var weight = GetSelectedWeight() ?? FontWeight.Normal;
        Close(new FontSelection(
            selectedFamily?.Family?.Name ?? string.Empty,
            _currentSize,
            weight));
    }

    private sealed record FamilyEntry(string Name, FontFamily? Family);
}
