using System.Globalization;
using Avalonia.Controls;
using Avalonia.Layout;
using Woodpile.App.Themes;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

/// <summary>The number fields for the snapshots in the settings.</summary>
internal sealed class SnapshotSettingsEditor
{
    private readonly Field _autoMinutes;
    private readonly Field _keepDays;
    private readonly Field _keepCount;
    private readonly Field _maxFileMegabytes;

    public SnapshotSettingsEditor(SnapshotPreferences initial, Action changed)
    {
        _autoMinutes = new Field(
            "Save snapshots automatically",
            "Keeps a copy of your unsaved work. 0 turns it off.",
            "Saves the unsaved work of each open tab in a hidden ref (refs/woodpile/snapshots). Your files and the index do not change.",
            "min",
            0,
            SnapshotPreferences.MaxAutoMinutes,
            initial.AutoMinutes,
            changed);
        _keepDays = new Field(
            "Keep snapshots",
            "Older snapshots are deleted. The newest one always stays.",
            "The next automatic snapshot deletes the snapshots that are older.",
            "days",
            1,
            SnapshotPreferences.MaxKeepDays,
            initial.KeepDays,
            changed);
        _keepCount = new Field(
            "Keep automatic snapshots",
            "The largest number for one branch.",
            "The next automatic snapshot deletes the oldest automatic ones over this number. It keeps the ones that you saved.",
            "per branch",
            1,
            SnapshotPreferences.MaxKeepCount,
            initial.KeepCount,
            changed);
        _maxFileMegabytes = new Field(
            "Largest file in a snapshot",
            "Larger files are skipped.",
            "A snapshot does not save files over this size. The list of snapshots names them.",
            "MB",
            1,
            SnapshotPreferences.MaxFileLimit,
            initial.MaxFileMegabytes,
            changed);
    }

    public Control[] Rows => [_autoMinutes.Row, _keepDays.Row, _keepCount.Row, _maxFileMegabytes.Row];

    public SnapshotPreferences Value => new(_autoMinutes.Value, _keepDays.Value, _keepCount.Value, _maxFileMegabytes.Value);

    /// <summary>The first error, or null.</summary>
    public string? Error => _autoMinutes.Error ?? _keepDays.Error ?? _keepCount.Error ?? _maxFileMegabytes.Error;

    private sealed class Field
    {
        public Field(string title, string description, string hint, string unit, int min, int max, int value, Action changed)
        {
            Value = value;
            var number = new NumericUpDown
            {
                Minimum = min,
                Maximum = max,
                Increment = 1,
                Value = value,
                FormatString = "0",
                ParsingNumberStyle = NumberStyles.Integer,
                ClipValueToMinMax = false,
                Width = 120,
                Text = value.ToString(CultureInfo.InvariantCulture),
            };
            Row = new FormRow(
                title,
                description,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = UiTokens.Space(8),
                    Children =
                    {
                        number,
                        new TextBlock { Text = unit, VerticalAlignment = VerticalAlignment.Center, Classes = { "caption", "muted" } },
                    },
                },
                EditorWidth.Auto,
                hint);
            number.PropertyChanged += (_, e) =>
            {
                if (e.Property != NumericUpDown.TextProperty)
                {
                    return;
                }

                var isValid = int.TryParse(number.Text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                    && parsed >= min
                    && parsed <= max;
                Error = isValid ? null : $"{title} must be a whole number from {min} to {max}.";
                number.Classes.Set("error", !isValid);
                Value = isValid ? parsed : Value;
                changed();
            };
        }

        public FormRow Row { get; }

        public int Value { get; private set; }

        public string? Error { get; private set; }
    }
}
