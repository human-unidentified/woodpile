using System.Reflection;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Woodpile.Core.Git;
using Woodpile.Core.Infra;

namespace Woodpile.App.Views;

public sealed class AboutDialog : DialogBase
{
    private const string RepositoryUrl = "https://github.com/human-unidentified/woodpile";

    private readonly IPlatformShell _platformShell;
    private readonly string? _configuredGitPath;
    private readonly string _version;
    private readonly TextBlock _gitVersionText;
    private readonly CancellationTokenSource _lifetime = new();
    private string _gitVersion = "unknown";

    public AboutDialog(string? configuredGitPath, IPlatformShell platformShell)
        : base("About Woodpile", DialogSize.Small)
    {
        _platformShell = platformShell;
        _configuredGitPath = configuredGitPath;
        _version = ReadVersion();

        _gitVersionText = new TextBlock
        {
            Text = "Checking Git version...",
            FontSize = ResourceDouble("UiFont12", 12),
            Foreground = ResourceBrush("WpMutedBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };

        var info = new StackPanel { Spacing = 4 };
        info.Children.Add(new TextBlock
        {
            Text = "Woodpile",
            FontSize = ResourceDouble("UiFont16", 16),
            FontWeight = FontWeight.SemiBold,
        });
        info.Children.Add(new TextBlock
        {
            Text = $"Version {_version}",
            FontSize = ResourceDouble("UiFont12", 12),
            Foreground = ResourceBrush("WpMutedBrush"),
        });
        info.Children.Add(_gitVersionText);

        var linkButton = new Button
        {
            Content = RepositoryUrl,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        linkButton.Classes.Add("flat");
        linkButton.Classes.Add("link");
        linkButton.Click += async (_, _) => await UiErrorBoundary.RunUiAsync(
            this,
            () =>
            {
                _platformShell.OpenUrl(RepositoryUrl);
                return Task.CompletedTask;
            },
            "Open repository link");

        var body = new StackPanel
        {
            Spacing = 12,
            Children = { info, linkButton },
        };
        SetBody(body);

        AddButton(
            "Copy",
            () => App.FireAndForget(CopyVersionTextAsync(), "Copy version text"),
            DialogButtonKind.Outline);
        AddPrimaryButton("Close", () => Close(), isDefault: true, isCancel: true);

        Closed += (_, _) => _lifetime.Cancel();
        App.FireAndForget(LoadGitVersionAsync(), "Load Git version");
    }

    private static string ReadVersion()
    {
        var informational = typeof(Program).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion;
        if (string.IsNullOrWhiteSpace(informational))
        {
            return "0.0.0";
        }

        var version = informational.Trim();
        var plus = version.IndexOf('+');
        return plus >= 0 ? version[..plus] : version;
    }

    private async Task LoadGitVersionAsync()
    {
        try
        {
            var configured = string.IsNullOrWhiteSpace(_configuredGitPath)
                ? null
                : _configuredGitPath.Trim();
            var location = await new GitLocator().LocateAsync(configured, _lifetime.Token);
            if (_lifetime.IsCancellationRequested)
            {
                return;
            }

            _gitVersion = location.Version;
            _gitVersionText.Text = $"Git {location.Version}";
            _gitVersionText.Foreground = ResourceBrush("WpTextBrush");
            ToolTip.SetTip(_gitVersionText, location.ExecutablePath);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception) when (exception is GitNotFoundException or ArgumentException)
        {
            if (_lifetime.IsCancellationRequested)
            {
                return;
            }

            _gitVersion = "not found";
            _gitVersionText.Text = "Git not found";
            _gitVersionText.Foreground = ResourceBrush("WpMutedBrush");
            ToolTip.SetTip(_gitVersionText, exception.Message);
        }
    }

    private async Task CopyVersionTextAsync()
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is null)
        {
            return;
        }

        try
        {
            await clipboard.SetTextAsync(BuildCopyText());
        }
        catch (Exception)
        {
        }
    }

    private string BuildCopyText() =>
        $"Woodpile {_version}, git {_gitVersion}, {DescribeOperatingSystem()}";

    private static string DescribeOperatingSystem()
    {
        var architecture = RuntimeInformation.OSArchitecture switch
        {
            Architecture.X64 => "x64",
            Architecture.Arm64 => "arm64",
            Architecture.X86 => "x86",
            Architecture.Arm => "arm",
            _ => RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant(),
        };

        if (OperatingSystem.IsWindows())
        {
            var name = Environment.OSVersion.Version.Build >= 22000 ? "Windows 11" : "Windows 10";
            return $"{name} {architecture}";
        }

        if (OperatingSystem.IsMacOS())
        {
            return $"macOS {Environment.OSVersion.Version.Major} {architecture}";
        }

        if (OperatingSystem.IsLinux())
        {
            return $"Linux {architecture}";
        }

        return $"{RuntimeInformation.OSDescription} {architecture}";
    }
}
