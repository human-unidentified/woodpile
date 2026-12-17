using System.Globalization;

namespace Woodpile.App.ViewModels;

public static class RelativeDateFormatter
{
    public static string Format(DateTimeOffset timestamp, DateTimeOffset now)
    {
        var localTimestamp = timestamp.ToLocalTime();
        var localNow = now.ToLocalTime();
        var elapsed = localNow - localTimestamp;

        if (localTimestamp.Date == localNow.Date)
        {
            if (elapsed.TotalSeconds < 60)
            {
                return "just now";
            }

            if (elapsed.TotalMinutes < 60)
            {
                return $"{(int)elapsed.TotalMinutes} min ago";
            }

            return $"{(int)elapsed.TotalHours} h ago";
        }

        var days = (localNow.Date - localTimestamp.Date).Days;
        if (days == 1)
        {
            return "yesterday";
        }

        if (days < 7)
        {
            return $"{days} days ago";
        }

        return localTimestamp.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }
}
