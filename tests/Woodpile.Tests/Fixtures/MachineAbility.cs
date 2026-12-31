namespace Woodpile.Tests.Fixtures;

/// <summary>Something that a test needs and that not every system or account has.</summary>
public enum MachineAbility
{
    LockFile,
    DenyList,
    DenyNewFile,
    DenyNewFolder,
    SymbolicLink,
    GitLastModified,
    GitReftable,
    LineBreakInPath,
    IgnoreCaseInPath,
}
