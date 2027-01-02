using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Woodpile.App.Themes;
using Woodpile.App.ViewModels.Dialogs;

namespace Woodpile.App.Views;

public sealed class OpenRepositoryDialog : DialogBase
{
    private readonly Func<string, string> _savedName;
    private readonly TextBox _folder = new();
    private readonly TextBox _name = new() { PlaceholderText = "Uses folder name when empty" };
    private readonly Button _openButton;
    private bool _folderEdited;
    private bool _nameEdited;
    private bool _writingName;

    public OpenRepositoryDialog(OpenRepositoryDialogRequest request)
        : base("Open repository", DialogSize.Medium)
    {
        _savedName = request.SavedName;

        var browse = new Button { Content = "Browse…", Classes = { "outline" } };
        browse.Click += (_, _) => App.FireAndForget(BrowseAsync(), "Open repository");
        var folderRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = UiTokens.Space(8),
            Children = { _folder, browse },
        };
        Grid.SetColumn(browse, 1);
        var form = Form();
        AddRow(form, "Folder", folderRow, "Full path of the folder of the repository, or of a folder inside it.");
        AddRow(form, "Name (optional)", _name, "Changes only the name in Woodpile. The folder does not change. Worktrees share the name.");
        SetBody(form);
        SetInitialFocus(_folder);

        AddCancelButton();
        _openButton = AddPrimaryButton("Open", Open);

        // TextChanged comes later, so Enter right after typing would use the old state.
        _folder.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty)
            {
                _folderEdited = true;
                OnFolderChanged();
            }
        };
        _name.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty && !_writingName)
            {
                _nameEdited = true;
            }
        };
        OnFolderChanged();
    }

    // Explorer copies a path with quotes around it.
    private string? FullFolder()
    {
        var text = _folder.Text?.Trim() ?? string.Empty;
        if (text.Length >= 2 && text[0] == '"' && text[^1] == '"')
        {
            text = text[1..^1];
        }

        return Path.IsPathFullyQualified(text) ? text : null;
    }

    private void OnFolderChanged()
    {
        var folder = FullFolder();
        _openButton.IsEnabled = folder is not null;
        var invalid = _folderEdited && folder is null;
        _folder.Classes.Set("error", invalid);
        SetFooterText(invalid ? "Enter a full path." : null, isError: invalid);
        if (!_nameEdited)
        {
            _writingName = true;
            _name.Text = folder is null ? string.Empty : _savedName(folder);
            _writingName = false;
        }
    }

    private async Task BrowseAsync()
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Open repository",
            AllowMultiple = false,
        });
        if (folders.Count > 0)
        {
            _folder.Text = folders[0].Path.LocalPath;
            _openButton.Focus();
        }
    }

    private void Open()
    {
        if (FullFolder() is { } folder)
        {
            Close(new OpenRepositoryDialogResult(folder, _nameEdited ? _name.Text?.Trim() ?? string.Empty : null));
        }
    }
}
