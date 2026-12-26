using Woodpile.App.ViewModels;

namespace Woodpile.Tests.App;

public sealed class ViewModelDependencyTests
{
    [Fact]
    public void ViewModelAssembly_DoesNotReferenceAvalonia()
    {
        var references = typeof(MainWindowViewModel).Assembly.GetReferencedAssemblies();

        Assert.DoesNotContain(references, name => name.Name!.StartsWith("Avalonia", StringComparison.Ordinal));
    }
}
