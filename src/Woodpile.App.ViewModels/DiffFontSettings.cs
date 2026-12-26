namespace Woodpile.App.ViewModels;

public static class DiffFontSettings
{
    public static string ReadFamily(string? stored, string fallback) =>
        string.IsNullOrWhiteSpace(stored) ? fallback : stored.Trim();

    public static double ReadSize(double stored, double fallback) =>
        stored is >= 8 and <= 32 ? stored : fallback;
}
