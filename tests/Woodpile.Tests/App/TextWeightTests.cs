using Avalonia.Media;
using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class TextWeightTests
{
    // The settings file and the dialogs show the name of a weight.
    [Fact]
    public void TextWeight_HasTheNamesAndValuesOfTheAvaloniaFontWeight()
    {
        Assert.Equal(Enum.GetNames<FontWeight>(), Enum.GetNames<TextWeight>());
        Assert.Equal(
            Enum.GetValues<FontWeight>().Select(weight => ((int)weight, weight.ToString())),
            Enum.GetValues<TextWeight>().Select(weight => ((int)weight, weight.ToString())));
    }
}
