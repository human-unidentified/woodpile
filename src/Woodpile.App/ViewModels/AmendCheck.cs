namespace Woodpile.App.ViewModels;

/// <summary>The commit that Amend replaces, as the commit box shows it.</summary>
/// <param name="IsOnRemote">Null when git cannot answer.</param>
public sealed record AmendCheck(string? HeadSha, bool? IsOnRemote)
{
    public string Warning => IsOnRemote switch
    {
        true => "Warning: the last commit is already on a remote.",
        null => "Could not check if the last commit is on a remote.",
        _ => string.Empty,
    };

    /// <param name="shown">Null when the box did not show an answer yet.</param>
    /// <returns>Why the amend must stop once, or null when the user already saw the current state.</returns>
    public static string? StopReason(AmendCheck? shown, AmendCheck now)
    {
        if (shown is not null && shown.HeadSha != now.HeadSha)
        {
            return "The last commit changed in another program. Check the message, then amend again.";
        }

        return now.IsOnRemote == false || (shown is not null && shown.IsOnRemote == now.IsOnRemote)
            ? null
            : $"{now.Warning} To amend it anyway, press the button again.";
    }
}
