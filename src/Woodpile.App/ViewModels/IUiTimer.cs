namespace Woodpile.App.ViewModels;

/// <summary>A timer that ticks on the UI thread.</summary>
public interface IUiTimer
{
    TimeSpan Interval { get; set; }

    bool IsEnabled { get; }

    void Start();

    void Stop();
}
