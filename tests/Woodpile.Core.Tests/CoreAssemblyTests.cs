using System.Reflection;

namespace Woodpile.Core.Tests;

public sealed class CoreAssemblyTests
{
    [Fact]
    public void CoreAssembly_IsReferenced()
    {
        var assembly = Assembly.Load("Woodpile.Core");

        Assert.Equal("Woodpile.Core", assembly.GetName().Name);
    }
}
