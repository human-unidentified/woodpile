using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Woodpile.Platform.Storage;

public static partial class RegularFile
{
    /// <summary>Reads a file without following a link in its final path component. Returns null for a link.</summary>
    public static async Task<string?> ReadAsync(string path, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var handle = OperatingSystem.IsWindows() ? OpenWindows(path) : OpenUnix(path);
        if (handle is null)
        {
            return null;
        }

        await using var stream = new FileStream(handle, FileAccess.Read);
        using var reader = new StreamReader(stream);
        return await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
    }

    private static unsafe SafeFileHandle? OpenWindows(string path)
    {
        const uint genericRead = 0x80000000;
        const uint openReparsePoint = 0x00200000;
        const uint backupSemantics = 0x02000000;
        const int fileAttributeTagInfo = 9;
        var fullPath = Path.GetFullPath(path);
        if (!fullPath.StartsWith(@"\\?\", StringComparison.Ordinal))
        {
            fullPath = fullPath.StartsWith(@"\\", StringComparison.Ordinal)
                ? @"\\?\UNC\" + fullPath[2..]
                : @"\\?\" + fullPath;
        }

        var handle = CreateFile(fullPath, genericRead, FileShare.ReadWrite | FileShare.Delete,
            nint.Zero, FileMode.Open, openReparsePoint | backupSemantics, nint.Zero);
        AttributeTagInfo info;
        if (handle.IsInvalid || GetFileInformationByHandleEx(handle, fileAttributeTagInfo, &info, (uint)sizeof(AttributeTagInfo)) == 0)
        {
            var error = Marshal.GetLastPInvokeError();
            handle.Dispose();
            throw OpenError(path, error, missing: error is 2 or 3);
        }

        if (info.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            handle.Dispose();
            return null;
        }

        if (info.Attributes.HasFlag(FileAttributes.Directory))
        {
            handle.Dispose();
            throw new IOException($"Expected a regular file: '{path}'.");
        }

        return handle;
    }

    private static SafeFileHandle? OpenUnix(string path)
    {
        const int linuxCloseOnExec = 0x80000;
        const int linuxNonBlocking = 0x800;
        const int linuxNoFollow = 0x20000;
        const int linuxArmNoFollow = 0x8000;
        const int macCloseOnExec = 0x1000000;
        const int macNonBlocking = 0x4;
        const int macNoFollow = 0x100;
        var mac = OperatingSystem.IsMacOS();
        var flags = mac
            ? macCloseOnExec | macNonBlocking | macNoFollow
            : linuxCloseOnExec | linuxNonBlocking | (RuntimeInformation.ProcessArchitecture is Architecture.Arm or Architecture.Arm64
                ? linuxArmNoFollow
                : linuxNoFollow);
        var fd = Open(path, flags);
        if (fd >= 0)
        {
            return new SafeFileHandle(fd, ownsHandle: true);
        }

        var error = Marshal.GetLastPInvokeError();
        if (error == (mac ? 62 : 40))
        {
            return null; // ELOOP from O_NOFOLLOW.
        }

        throw OpenError(path, error, missing: error is 2 or 20);
    }

    private static IOException OpenError(string path, int error, bool missing) =>
        missing
            ? new FileNotFoundException($"Could not open '{path}'.", path)
            : new IOException($"Could not open '{path}'.", new Win32Exception(error));

    [StructLayout(LayoutKind.Sequential)]
    private struct AttributeTagInfo
    {
        public FileAttributes Attributes;
        public uint ReparseTag;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial SafeFileHandle CreateFile(
        string path, uint access, FileShare share, nint security, FileMode creation, uint flags, nint template);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static unsafe partial int GetFileInformationByHandleEx(SafeFileHandle handle, int kind, AttributeTagInfo* info, uint size);

    [LibraryImport("libc", EntryPoint = "open", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    private static partial int Open(string path, int flags);
}
