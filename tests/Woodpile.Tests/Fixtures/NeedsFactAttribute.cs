using System.Runtime.CompilerServices;

namespace Woodpile.Tests.Fixtures;

/// <summary>A fact that the test run shows as skipped when this machine cannot do what it needs.</summary>
public sealed class NeedsFactAttribute : FactAttribute
{
    public NeedsFactAttribute(
        MachineAbility ability,
        [CallerFilePath] string? sourceFilePath = null,
        [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber) =>
        Skip = MachineAbilities.MissingReason(ability);
}
