using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

public sealed class ReadOnlyFileRowTemplate : IDataTemplate
{
    public bool Match(object? data) => data is FileFolderRow or IFileRow;

    public Control? Build(object? param)
    {
        var key = param is FileFolderRow ? "ReadOnlyFolderRowTemplate" : "ReadOnlyFileRowTemplate";
        return ((IDataTemplate)Application.Current!.FindResource(key)!).Build(param);
    }
}
