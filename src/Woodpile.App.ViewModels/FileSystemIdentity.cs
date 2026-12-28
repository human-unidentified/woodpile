using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Woodpile.App.ViewModels;

/// <summary>
/// Opens files safely and reads filesystem object ids, sizes and times from the open handle.
/// Unix opens use no-follow and nonblocking flags so a special file never blocks the UI thread.
/// </summary>
internal static class FileSystemIdentity
{
    private const int FileTypeDisk = 1;
    private const int GenericRead = unchecked((int)0x80000000);
    private const int FileListDirectory = 0x00000001;
    private const int FileReadAttributes = 0x00000080;
    private const int FileShareRead = 0x1;
    private const int FileShareWrite = 0x2;
    private const int FileShareDelete = 0x4;
    private const int OpenExisting = 3;
    private const int FileFlagBackupSemantics = 0x02000000;
    private const int FileFlagOpenReparsePoint = 0x00200000;

    private const int AtFdCwd = -100;
    private const int AtEmptyPath = 0x1000;
    private const int AtSymlinkNoFollow = 0x100;
    private const uint StatxBasicStats = 0x07ff;
    private const int ModeTypeMask = 0xF000;
    private const int ModeRegular = 0x8000;
    private const int ModeDirectory = 0x4000;

    public sealed record HandleInfo(
        string ObjectId,
        long Length,
        DateTime LastWriteUtc,
        DateTime CreationUtc,
        bool IsRegular,
        bool IsDirectory,
        bool IsExecutable);

    public static FileStream? OpenRegularFileRead(string path)
    {
        try
        {
            SafeFileHandle? handle;
            if (OperatingSystem.IsWindows())
            {
                handle = CreateFileWindows(
                    path,
                    GenericRead,
                    FileShareRead | FileShareWrite | FileShareDelete,
                    OpenExisting,
                    FileFlagOpenReparsePoint);
            }
            else if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
            {
                var flags = OperatingSystem.IsLinux()
                    ? 0x800 | 0x20000 | 0x80000 // O_NONBLOCK | O_NOFOLLOW | O_CLOEXEC
                    : 0x4 | 0x100 | 0x1000000; // O_NONBLOCK | O_NOFOLLOW | O_CLOEXEC
                var fd = PosixOpen(path, flags, 0);
                if (fd < 0)
                {
                    return null;
                }

                handle = new SafeFileHandle((IntPtr)fd, ownsHandle: true);
            }
            else
            {
                return null;
            }

            if (handle.IsInvalid)
            {
                handle.Dispose();
                return null;
            }

            if (!TryGetHandleInfo(handle, out var info) || !info.IsRegular)
            {
                handle.Dispose();
                return null;
            }

            return new FileStream(handle, FileAccess.Read, 40960, isAsync: false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException or DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    public static bool TryGetPathRegularInfo(string path, out HandleInfo info)
    {
        info = null!;
        using var stream = OpenRegularFileRead(path);
        if (stream is null)
        {
            return false;
        }

        if (!TryGetHandleInfo(stream.SafeFileHandle, out var current) || !current.IsRegular)
        {
            return false;
        }

        info = current;
        return true;
    }

    public static bool TryGetDirectoryObjectId(string path, out string objectId)
    {
        objectId = string.Empty;
        using var handle = OpenDirectoryHandle(path, deleteShare: true, out var info);
        if (handle is null || !info.IsDirectory)
        {
            return false;
        }

        objectId = info.ObjectId;
        return true;
    }

    /// <summary>
    /// Holds a directory handle open. On Windows the handle does not share delete, so the directory cannot be
    /// renamed or deleted while a publish is in progress.
    /// </summary>
    public static SafeFileHandle? OpenDirectoryPin(string path, out string objectId)
    {
        objectId = string.Empty;
        var handle = OpenDirectoryHandle(path, deleteShare: OperatingSystem.IsWindows() ? false : true, out var info);
        if (handle is null || !info.IsDirectory)
        {
            handle?.Dispose();
            return null;
        }

        objectId = info.ObjectId;
        return handle;
    }

    private static SafeFileHandle? OpenDirectoryHandle(string path, bool deleteShare, out HandleInfo info)
    {
        info = null!;
        SafeFileHandle? handle = null;
        try
        {
            if (OperatingSystem.IsWindows())
            {
                var share = FileShareRead | FileShareWrite | (deleteShare ? FileShareDelete : 0);
                handle = CreateFileWindows(
                    path,
                    FileListDirectory | FileReadAttributes,
                    share,
                    OpenExisting,
                    FileFlagBackupSemantics | FileFlagOpenReparsePoint);
            }
            else if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
            {
                var flags = OperatingSystem.IsLinux()
                    ? 0x10000 | 0x20000 | 0x80000 // O_DIRECTORY | O_NOFOLLOW | O_CLOEXEC
                    : 0x100000 | 0x100 | 0x1000000; // O_DIRECTORY | O_NOFOLLOW | O_CLOEXEC
                var fd = PosixOpen(path, flags, 0);
                if (fd < 0)
                {
                    return null;
                }

                handle = new SafeFileHandle((IntPtr)fd, ownsHandle: true);
            }
            else
            {
                return null;
            }

            if (handle.IsInvalid || !TryGetHandleInfo(handle, out info) || !info.IsDirectory)
            {
                handle.Dispose();
                return null;
            }

            return handle;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException or DllNotFoundException or EntryPointNotFoundException)
        {
            handle?.Dispose();
            return null;
        }
    }

    public static bool TryGetHandleInfo(SafeFileHandle handle, out HandleInfo info)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                return TryGetWindowsInfo(handle, out info);
            }

            if (OperatingSystem.IsLinux())
            {
                return TryGetLinuxInfo(handle, out info);
            }

            if (OperatingSystem.IsMacOS())
            {
                return TryGetDarwinInfo(handle, out info);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException or DllNotFoundException or EntryPointNotFoundException)
        {
        }

        info = null!;
        return false;
    }

    public static bool IsLinkOrReparse(string path)
    {
        try
        {
            var attributes = File.GetAttributes(path);
            if (attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                return true;
            }

            return new FileInfo(path).LinkTarget is not null || new DirectoryInfo(path).LinkTarget is not null;
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return new FileInfo(path).LinkTarget is not null || new DirectoryInfo(path).LinkTarget is not null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return true;
        }
    }

    private static bool TryGetWindowsInfo(SafeFileHandle handle, out HandleInfo info)
    {
        info = null!;
        if (GetFileType(handle) != FileTypeDisk || !GetFileInformationByHandle(handle, out var data))
        {
            return false;
        }

        var isDirectory = (data.FileAttributes & (uint)FileAttributes.Directory) != 0;
        var isReparse = (data.FileAttributes & (uint)FileAttributes.ReparsePoint) != 0;
        var objectId = $"{data.VolumeSerialNumber:X8}:{data.FileIndexHigh:X8}{data.FileIndexLow:X8}";
        var length = ((long)data.FileSizeHigh << 32) | data.FileSizeLow;
        info = new HandleInfo(
            objectId,
            length,
            DateTime.FromFileTimeUtc(((long)data.LastWriteTimeHigh << 32) | data.LastWriteTimeLow),
            DateTime.FromFileTimeUtc(((long)data.CreationTimeHigh << 32) | data.CreationTimeLow),
            !isDirectory && !isReparse,
            isDirectory && !isReparse,
            false);
        return true;
    }

    private static bool TryGetLinuxInfo(SafeFileHandle handle, out HandleInfo info)
    {
        info = null!;
        var buffer = new byte[256];
        if (Statx(handle.DangerousGetHandle().ToInt32(), string.Empty, AtEmptyPath, StatxBasicStats, buffer) != 0)
        {
            return false;
        }

        var mode = BitConverter.ToUInt16(buffer, 28);
        var type = mode & ModeTypeMask;
        var ino = BitConverter.ToUInt64(buffer, 32);
        var size = BitConverter.ToInt64(buffer, 40);
        var birth = ToDateTime(BitConverter.ToInt64(buffer, 80), BitConverter.ToUInt32(buffer, 88));
        var ctime = ToDateTime(BitConverter.ToInt64(buffer, 96), BitConverter.ToUInt32(buffer, 104));
        var mtime = ToDateTime(BitConverter.ToInt64(buffer, 112), BitConverter.ToUInt32(buffer, 120));
        var devMajor = BitConverter.ToUInt32(buffer, 136);
        var devMinor = BitConverter.ToUInt32(buffer, 140);
        var mask = BitConverter.ToUInt32(buffer, 0);
        var creation = (mask & 0x0800) != 0 ? birth : (ctime < mtime ? ctime : mtime);
        info = new HandleInfo(
            $"{devMajor}:{devMinor}:{ino}",
            size,
            mtime,
            creation,
            type == ModeRegular,
            type == ModeDirectory,
            (mode & 0x49) != 0);
        return true;
    }

    private static bool TryGetDarwinInfo(SafeFileHandle handle, out HandleInfo info)
    {
        info = null!;
        if (DarwinFstat(handle.DangerousGetHandle().ToInt32(), out var status) != 0)
        {
            return false;
        }

        var type = status.Mode & ModeTypeMask;
        var birth = ToDateTime(status.BirthTimeSec, status.BirthTimeNsec);
        var ctime = ToDateTime(status.ChangeTimeSec, status.ChangeTimeNsec);
        var mtime = ToDateTime(status.ModifyTimeSec, status.ModifyTimeNsec);
        info = new HandleInfo(
            $"{status.Dev}:{status.Ino}",
            status.Size,
            mtime,
            birth != DateTime.UnixEpoch ? birth : (ctime < mtime ? ctime : mtime),
            type == ModeRegular,
            type == ModeDirectory,
            (status.Mode & 0x49) != 0);
        return true;
    }

    private static DateTime ToDateTime(long seconds, long nanoseconds)
    {
        if (seconds <= 0)
        {
            return DateTime.UnixEpoch;
        }

        try
        {
            return DateTime.UnixEpoch.AddSeconds(seconds).AddTicks(nanoseconds / 100);
        }
        catch (ArgumentOutOfRangeException)
        {
            return DateTime.UnixEpoch;
        }
    }

    private static SafeFileHandle CreateFileWindows(
        string path,
        int desiredAccess,
        int shareMode,
        int creationDisposition,
        int flags) =>
        CreateFileW(
            path,
            desiredAccess,
            shareMode,
            IntPtr.Zero,
            creationDisposition,
            flags,
            IntPtr.Zero);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(
        string lpFileName,
        int dwDesiredAccess,
        int dwShareMode,
        IntPtr lpSecurityAttributes,
        int dwCreationDisposition,
        int dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern int GetFileType(SafeFileHandle handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out ByHandleFileInformation data);

    [StructLayout(LayoutKind.Sequential)]
    private struct ByHandleFileInformation
    {
        public uint FileAttributes;
        public uint CreationTimeLow;
        public uint CreationTimeHigh;
        public uint LastAccessTimeLow;
        public uint LastAccessTimeHigh;
        public uint LastWriteTimeLow;
        public uint LastWriteTimeHigh;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh;
        public uint FileIndexLow;
    }

    [DllImport("libc", EntryPoint = "open", SetLastError = true)]
    private static extern int PosixOpen([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags, int mode);

    [DllImport("libc", EntryPoint = "statx", SetLastError = true)]
    private static extern int Statx(
        int dirfd,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string pathname,
        int flags,
        uint mask,
        [Out] byte[] buffer);

    [StructLayout(LayoutKind.Explicit, Size = 144)]
    private struct DarwinStat
    {
        [FieldOffset(0)]
        public int Dev;

        [FieldOffset(4)]
        public ushort Mode;

        [FieldOffset(8)]
        public ulong Ino;

        [FieldOffset(48)]
        public long ModifyTimeSec;

        [FieldOffset(56)]
        public long ModifyTimeNsec;

        [FieldOffset(64)]
        public long ChangeTimeSec;

        [FieldOffset(72)]
        public long ChangeTimeNsec;

        [FieldOffset(80)]
        public long BirthTimeSec;

        [FieldOffset(88)]
        public long BirthTimeNsec;

        [FieldOffset(96)]
        public long Size;
    }

    [DllImport("libc", EntryPoint = "fstat", SetLastError = true)]
    private static extern int DarwinFstat(int fd, out DarwinStat status);
}
