namespace Woodpile.App.Controls;

public static class BlameAge
{
    public const int BucketCount = 5;

    /// <summary>0 is the newest bucket, 4 is the oldest. The age is also written as text in the author column.</summary>
    public static int Bucket(DateTimeOffset time, DateTimeOffset now)
    {
        var age = now - time;
        if (age < TimeSpan.FromDays(30))
        {
            return 0;
        }

        if (age < TimeSpan.FromDays(180))
        {
            return 1;
        }

        if (age < TimeSpan.FromDays(365))
        {
            return 2;
        }

        return age < TimeSpan.FromDays(3 * 365) ? 3 : 4;
    }

    public static string Describe(DateTimeOffset time, DateTimeOffset now)
    {
        var age = now - time;
        if (age < TimeSpan.FromMinutes(1))
        {
            return "just now";
        }

        if (age < TimeSpan.FromHours(1))
        {
            return $"{(int)age.TotalMinutes} min ago";
        }

        if (age < TimeSpan.FromDays(1))
        {
            return $"{(int)age.TotalHours} h ago";
        }

        var days = (int)age.TotalDays;
        if (days < 14)
        {
            return days == 1 ? "1 day ago" : $"{days} days ago";
        }

        if (days < 60)
        {
            return $"{days / 7} weeks ago";
        }

        if (days < 365)
        {
            return $"{days / 30} months ago";
        }

        var years = days / 365;
        return years == 1 ? "1 year ago" : $"{years} years ago";
    }
}
