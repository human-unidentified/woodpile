namespace Woodpile.App.ViewModels;

/// <summary>Tells whether the shell may run a file when it is opened. The shell can execute content without asking.</summary>
public static class ExecutableFileRule
{
    private static readonly HashSet<string> DangerousExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        // Windows programs, installers and shell-active files.
        ".exe", ".com", ".bat", ".cmd", ".msi", ".msp", ".mst", ".msix", ".msixbundle",
        ".appx", ".appxbundle", ".appinstaller", ".scr", ".pif", ".cpl", ".hta",
        ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh", ".ps1", ".psm1", ".psd1", ".msc",
        ".jar", ".reg", ".lnk", ".url", ".appref-ms", ".website", ".scf", ".settingcontent-ms",
        ".library-ms", ".search-ms", ".application", ".inf", ".ins", ".isp", ".gadget",
        ".diagcab", ".diagpkg", ".webloc", ".inetloc", ".py", ".pyw", ".pyc", ".pyz", ".pyzw",
        // Scripts and package files on other systems.
        ".sh", ".bash", ".zsh", ".fish", ".ksh", ".csh", ".command", ".run",
        ".appimage", ".desktop", ".app", ".dmg", ".pkg",
    };

    // Only well-known non-executable file types are exempt from confirmation. Unknown, empty and
    // unusual extensions default to confirmation because a shell association may execute them.
    private static readonly HashSet<string> SafeExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        // Documents and text.
        ".txt", ".md", ".markdown", ".rst", ".adoc", ".pdf", ".doc", ".docx", ".xls", ".xlsx",
        ".ppt", ".pptx", ".odt", ".ods", ".odp", ".rtf", ".tex", ".log", ".csv", ".tsv",
        ".json", ".jsonc", ".json5", ".yaml", ".yml", ".toml", ".ini", ".cfg", ".conf",
        ".properties", ".xml", ".xsd", ".xsl", ".xslt", ".html", ".htm", ".css", ".scss",
        ".sass", ".less", ".map", ".diff", ".patch",
        // Source code and project files.
        ".c", ".h", ".cc", ".cpp", ".cxx", ".hpp", ".hh", ".cs", ".csx", ".fs", ".fsx",
        ".vb", ".java", ".kt", ".kts", ".scala", ".go", ".rs", ".swift", ".m", ".mm",
        ".rb", ".lua", ".r", ".sql", ".graphql", ".proto", ".thrift", ".zig", ".nim",
        ".dart", ".vue", ".svelte", ".jsx", ".tsx", ".asm", ".cmake", ".gradle", ".mk",
        ".sln", ".csproj", ".props", ".targets", ".vcxproj", ".fsproj", ".vbproj",
        ".xaml", ".axaml", ".resx", ".lock", ".sum", ".mod", ".gitignore", ".gitattributes",
        ".editorconfig", ".env", ".dockerfile", ".make",
        // Images.
        ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".ico", ".tif", ".tiff", ".svg",
        ".avif", ".heic", ".psd", ".raw", ".cr2", ".nef",
        // Audio and video.
        ".mp3", ".wav", ".flac", ".ogg", ".m4a", ".aac", ".opus", ".mid", ".midi",
        ".mp4", ".mkv", ".mov", ".avi", ".webm", ".m4v", ".wmv", ".wma",
        // Data, archives, fonts and certificates.
        ".bin", ".dat", ".db", ".sqlite", ".sqlite3", ".parquet", ".avro", ".arrow", ".pb",
        ".meta", ".zip", ".tar", ".gz", ".tgz", ".bz2", ".xz", ".7z", ".rar", ".zst", ".lz4",
        ".ttf", ".otf", ".woff", ".woff2", ".pem", ".crt", ".cer", ".pub",
    };

    public static bool IsDangerousExtension(string fileName)
    {
        var extension = Path.GetExtension(fileName);
        return extension.Length > 0 && DangerousExtensions.Contains(extension);
    }

    public static bool IsSafeExtension(string fileName)
    {
        var extension = Path.GetExtension(fileName);
        return extension.Length > 0 && SafeExtensions.Contains(extension) && !DangerousExtensions.Contains(extension);
    }

    public static bool IsExecutableMode(string? gitMode) =>
        string.Equals(gitMode, "100755", StringComparison.Ordinal);

    public static bool IsPotentiallyExecutable(string fileName, ReadOnlySpan<byte> head, bool isExecutable = false)
    {
        if (isExecutable || IsDangerousExtension(fileName))
        {
            return true;
        }

        if (head.Length >= 2 && head[0] == (byte)'#' && head[1] == (byte)'!')
        {
            return true;
        }

        // Unknown or extensionless files may have an executing shell association.
        return !IsSafeExtension(fileName);
    }

    public static bool IsPotentiallyExecutable(string path)
    {
        FileStream? stream = null;
        try
        {
            stream = FileSystemIdentity.OpenRegularFileRead(path);
            if (stream is null)
            {
                // An uninspectable or special file is ambiguous. Ask before opening it and never block on a read.
                return true;
            }

            if (!FileSystemIdentity.TryGetHandleInfo(stream.SafeFileHandle, out var info) || !info.IsRegular)
            {
                return true;
            }

            var head = new byte[2];
            var length = stream.Read(head, 0, head.Length);
            return IsPotentiallyExecutable(Path.GetFileName(path), head.AsSpan(0, length), info.IsExecutable);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or NotSupportedException or ArgumentException or System.Security.SecurityException)
        {
            return true;
        }
        finally
        {
            stream?.Dispose();
        }
    }
}
