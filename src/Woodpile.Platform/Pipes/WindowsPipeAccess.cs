using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace Woodpile.Platform.Pipes;

/// <summary>
/// Lets only the current user open the pipe. PipeOptions.CurrentUserOnly compares the default owners of the two
/// processes. In an elevated app that owner is the Administrators group, but a program that an MSYS shell or ssh
/// started has the user, so the helper of ssh could not connect.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class WindowsPipeAccess
{
    public static NamedPipeServerStream CreateServer(string pipeName)
    {
        var user = CurrentUser();
        var security = new PipeSecurity();
        security.SetOwner(user);
        security.AddAccessRule(new PipeAccessRule(user, PipeAccessRights.FullControl, AccessControlType.Allow));
        return NamedPipeServerStreamAcl.Create(
            pipeName,
            PipeDirection.InOut,
            NamedPipeServerStream.MaxAllowedServerInstances,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous,
            inBufferSize: 0,
            outBufferSize: 0,
            security);
    }

    public static bool IsOwnedByCurrentUser(NamedPipeClientStream pipe) =>
        CurrentUser().Equals(pipe.GetAccessControl().GetOwner(typeof(SecurityIdentifier)));

    private static SecurityIdentifier CurrentUser()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return identity.User ?? throw new UnauthorizedAccessException("The current user has no SID.");
    }
}
