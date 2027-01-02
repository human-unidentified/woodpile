using Avalonia;
using Woodpile.App.ViewModels;
using Woodpile.App.Views;
using Woodpile.Platform.Shell;
using Woodpile.Platform.Storage;
using Woodpile.Tests.App.Fakes;
using Woodpile.Tests.Fixtures;

namespace Woodpile.Tests.App;

public sealed class WindowPlacementTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("woodpile-placement-").FullName;

    public void Dispose() => TestDirectory.Delete(_folder);

    [Fact]
    public void CanReportScreenPosition_WaylandPlatformImpl_IsFalse()
    {
        Assert.False(WindowPlacement.CanReportScreenPosition(typeof(AvaloniaWaylandPlatformExtensions)));
    }

    [Fact]
    public void CanReportScreenPosition_OtherPlatformImpl_IsTrue()
    {
        Assert.True(WindowPlacement.CanReportScreenPosition(typeof(object)));
    }

    [Fact]
    public void PositionToSave_WhenBackendCannotReport_KeepsSavedCoordinates()
    {
        var saved = new PixelPoint(120, 80);

        var result = WindowPlacement.PositionToSave(false, new PixelPoint(0, 0), saved);

        Assert.Equal(saved, result);
    }

    [Fact]
    public void PositionToSave_WhenBackendCannotReportAndSavedIsNull_StaysNull()
    {
        var result = WindowPlacement.PositionToSave(false, new PixelPoint(0, 0), null);

        Assert.Null(result);
    }

    [Fact]
    public void PositionToSave_WhenBackendCanReport_UsesObservedCoordinates()
    {
        var observed = new PixelPoint(300, 200);

        var result = WindowPlacement.PositionToSave(true, observed, new PixelPoint(120, 80));

        Assert.Equal(observed, result);
    }

    [Fact]
    public void SaveWindowPlacement_WithNullPosition_KeepsNullAndSavesSizeAndMaximized()
    {
        var path = Path.Combine(_folder, "settings.json");
        var viewModel = new MainWindowViewModel(
            new SettingsStore(path), null, new PlatformShell(), new InlineUiDispatcher(), new FakeDialogs(), Path.Combine(_folder, "cache"), ColorText.ToHex);
        viewModel.LoadPreferences();

        viewModel.SaveWindowPlacement(null, null, 1280, 900, true);

        Assert.Null(viewModel.WindowX);
        Assert.Null(viewModel.WindowY);
        Assert.Equal(1280, viewModel.WindowWidth);
        Assert.Equal(900, viewModel.WindowHeight);
        Assert.True(viewModel.WindowMaximized);
        var saved = new SettingsStore(path).Load().Window;
        Assert.Null(saved.X);
        Assert.Null(saved.Y);
        Assert.Equal(1280, saved.Width);
        Assert.Equal(900, saved.Height);
        Assert.True(saved.Maximized);
    }

    [Fact]
    public void PositionToSave_WithSavedCoordinatesThenSaveWindowPlacement_KeepsCoordinatesAndSavesSize()
    {
        var path = Path.Combine(_folder, "settings.json");
        new SettingsStore(path).Save(new Settings
        {
            Window = new() { X = 120, Y = 80, Width = 1000, Height = 700 },
        });
        var viewModel = new MainWindowViewModel(
            new SettingsStore(path), null, new PlatformShell(), new InlineUiDispatcher(), new FakeDialogs(), Path.Combine(_folder, "cache"), ColorText.ToHex);
        viewModel.LoadPreferences();
        var savedPosition = new PixelPoint(viewModel.WindowX!.Value, viewModel.WindowY!.Value);

        var position = WindowPlacement.PositionToSave(false, new PixelPoint(0, 0), savedPosition);
        viewModel.SaveWindowPlacement(position?.X, position?.Y, 1280, 900, true);

        Assert.Equal(120, viewModel.WindowX);
        Assert.Equal(80, viewModel.WindowY);
        Assert.Equal(1280, viewModel.WindowWidth);
        Assert.Equal(900, viewModel.WindowHeight);
        Assert.True(viewModel.WindowMaximized);
        var saved = new SettingsStore(path).Load().Window;
        Assert.Equal(120, saved.X);
        Assert.Equal(80, saved.Y);
        Assert.Equal(1280, saved.Width);
        Assert.Equal(900, saved.Height);
        Assert.True(saved.Maximized);
    }
}
