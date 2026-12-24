using Avalonia.Controls;

namespace Woodpile.App.Views;

public sealed partial class ChangesActionsRuler : UserControl
{
    public ChangesActionsRuler() => InitializeComponent();

    public IEnumerable<Control> Buttons => Widest.Children;
}
