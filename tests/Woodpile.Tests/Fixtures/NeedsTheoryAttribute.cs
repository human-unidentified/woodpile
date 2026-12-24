namespace Woodpile.Tests.Fixtures;

/// <summary>A theory that the test run shows as skipped when this machine cannot do what it needs.</summary>
public sealed class NeedsTheoryAttribute : TheoryAttribute
{
    public NeedsTheoryAttribute(MachineAbility ability) => Skip = MachineAbilities.MissingReason(ability);
}
