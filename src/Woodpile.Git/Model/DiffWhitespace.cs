namespace Woodpile.Git.Model;

/// <summary>Which changes a diff leaves out. A diff that leaves out changes is for reading only.</summary>
public enum DiffWhitespace
{
    Exact,
    IgnoreLineEndings,
    IgnoreAll,
}
