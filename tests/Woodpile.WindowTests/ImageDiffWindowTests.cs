using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.VisualTree;
using SkiaSharp;
using Woodpile.App.Controls;
using Woodpile.App.ViewModels;
using Woodpile.App.Views;
using Woodpile.Tests.Fixtures;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class ImageDiffWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task Changes_ShowBothPicturesWithTheirSizes_AndCommitDetailsShowTheNewOne()
    {
        using var repo = new TempRepo();
        var path = Path.Combine(repo.RepoPath, "logo.png");
        File.WriteAllBytes(path, Png(40, 20, SKColors.Red));
        repo.Commit("Base");
        File.WriteAllBytes(path, Png(3000, 2000, SKColors.Green));

        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            var commit = driver.Window.GetVisualDescendants().OfType<DiffPane>().First(pane => pane.Name == "DiffGrid");
            await driver.WaitForAsync(() => Pictures(commit).Count == 1 && Shows(commit, "40 × 20 px"));
            Assert.True(Shows(commit, "Added"));

            driver.Press(PhysicalKey.G, WindowDriver.PlatformModifier | RawInputModifiers.Shift);
            var changes = driver.Find<DiffViewControl>("ChangesDiffView");
            var list = driver.Find<ListBox>("UnstagedChangesList");
            await driver.WaitForAsync(() => tab.IsChangesView && list.GetRealizedContainers().Any());
            WindowDriver.Click(list.GetRealizedContainers().Single());

            await driver.WaitForAsync(() => Pictures(changes).Count == 2 && Shows(changes, "3000 × 2000 px"));
            Assert.True(Shows(changes, "40 × 20 px"));
            // A large picture fits the pane, and a small one is not made larger.
            var pictures = Pictures(changes).OrderBy(picture => picture.Source!.Size.Width).ToList();
            await driver.WaitForAsync(() => pictures[0].Bounds.Width > 0 && pictures[1].Bounds.Width > 0);
            Assert.Equal(40, pictures[0].Bounds.Width, 0.5);
            Assert.InRange(pictures[1].Bounds.Width, 41, changes.Bounds.Width / 2);
            Assert.InRange(pictures[1].Bounds.Height, 1, changes.Bounds.Height);
        });
    }

    [Fact]
    public async Task Changes_EachPictureOfASelection_HasAFileHeaderBar()
    {
        using var repo = new TempRepo();
        foreach (var name in new[] { "a.png", "b.png" })
        {
            File.WriteAllBytes(Path.Combine(repo.RepoPath, name), Png(40, 20, SKColors.Red));
        }

        repo.Commit("Base");
        foreach (var name in new[] { "a.png", "b.png" })
        {
            File.WriteAllBytes(Path.Combine(repo.RepoPath, name), Png(80, 20, SKColors.Green));
        }

        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            driver.Press(PhysicalKey.G, WindowDriver.PlatformModifier | RawInputModifiers.Shift);
            var changes = driver.Find<DiffViewControl>("ChangesDiffView");
            var list = driver.Find<ListBox>("UnstagedChangesList");
            await driver.WaitForAsync(() => tab.IsChangesView && list.GetRealizedContainers().Count() == 2);
            list.SelectAll();

            List<DiffFileHeaderBar> Bars() => changes.GetVisualDescendants().OfType<DiffFileHeaderBar>().ToList();
            await driver.WaitForAsync(() => Bars().Count == 2 && Bars().All(bar => bar.Bounds.Height > 0));
            Assert.Equal(["a.png", "b.png"], Bars().Select(bar => (string?)ToolTip.GetTip(bar)));
            var bars = Bars();
            Assert.All(bars, bar => Assert.Equal(26, bar.Bounds.Height));
            Assert.All(bars, bar => Assert.Equal(bar.GetVisualAncestors().OfType<ImageDiffView>().Single().Bounds.Width, bar.Bounds.Width, 20.0));
            Assert.False(Shows(changes, "a.png"));
        });
    }

    [Fact]
    public async Task Changes_SwipeAndOnionSkin_WorkFromTheKeyboardAndKeepTheMode()
    {
        using var repo = new TempRepo();
        var path = Path.Combine(repo.RepoPath, "logo.png");
        File.WriteAllBytes(path, Png(40, 20, SKColors.Red));
        repo.Commit("Base");
        File.WriteAllBytes(path, Png(20, 60, SKColors.Green));

        await app.RunAsync(async driver =>
        {
            var tab = await driver.OpenAsync(repo, commits: 1);
            var model = (MainWindowViewModel)driver.Window.DataContext!;
            driver.Press(PhysicalKey.G, WindowDriver.PlatformModifier | RawInputModifiers.Shift);
            var changes = driver.Find<DiffViewControl>("ChangesDiffView");
            var list = driver.Find<ListBox>("UnstagedChangesList");
            await driver.WaitForAsync(() => tab.IsChangesView && list.GetRealizedContainers().Any());
            WindowDriver.Click(list.GetRealizedContainers().Single());
            await driver.WaitForAsync(() => Toggle(changes, "Swipe") is { IsEffectivelyVisible: true });
            Assert.True(Toggle(changes, "2-up")!.IsChecked);

            Toggle(changes, "Swipe")!.Focus(NavigationMethod.Tab);
            driver.Press(PhysicalKey.Space);
            var overlay = changes.GetVisualDescendants().OfType<ImageOverlay>().Single();
            await driver.WaitForAsync(() => overlay.IsEffectivelyVisible && overlay.Bounds.Width > 0);
            Assert.Equal(ImageDiffMode.Swipe, model.Diff.ImageMode);
            Assert.Equal(new Size(40, 60), overlay.Bounds.Size);
            Assert.All(Pictures(changes), picture => Assert.False(picture.IsEffectivelyVisible));

            var slider = changes.GetVisualDescendants().OfType<Slider>().Single();
            slider.Focus(NavigationMethod.Tab);
            driver.Press(PhysicalKey.ArrowRight);
            Assert.Equal(0.55, overlay.Position, 0.001);
            driver.Press(PhysicalKey.End);
            Assert.Equal(1, overlay.Position);

            Toggle(changes, "Onion skin")!.Focus(NavigationMethod.Tab);
            driver.Press(PhysicalKey.Space);
            Assert.Equal(ImageDiffMode.OnionSkin, overlay.Mode);
            driver.Press(PhysicalKey.Space);
            Assert.True(Toggle(changes, "Onion skin")!.IsChecked);

            // A new diff of the same file keeps the mode.
            File.WriteAllBytes(path, Png(30, 30, SKColors.Blue));
            driver.Press(PhysicalKey.F5);
            await driver.WaitForAsync(() => Shows(changes, "30 × 30 px")
                && changes.GetVisualDescendants().OfType<ImageOverlay>().SingleOrDefault()
                    is { IsEffectivelyVisible: true, Mode: ImageDiffMode.OnionSkin });

            WindowDriver.Click(Toggle(changes, "2-up")!);
            await driver.WaitForAsync(() => Pictures(changes).All(picture => picture.IsEffectivelyVisible));
            Assert.Equal(ImageDiffMode.TwoUp, model.Diff.ImageMode);
        });
    }

    [Fact]
    public async Task CommitDetails_InALowPane_KeepThePictureReadable()
    {
        using var repo = new TempRepo();
        var path = Path.Combine(repo.RepoPath, "logo.png");
        File.WriteAllBytes(path, Png(400, 300, SKColors.Red));
        repo.Commit("Base");
        File.WriteAllBytes(path, Png(480, 320, SKColors.Green));
        repo.Commit("Change");

        await app.RunAsync(async driver =>
        {
            driver.Window.Height = driver.Window.MinHeight;
            await driver.OpenAsync(repo, commits: 2);
            var commit = driver.Window.GetVisualDescendants().OfType<DiffPane>().First(pane => pane.Name == "DiffGrid");
            await driver.WaitForAsync(() => Toggle(commit, "Swipe") is { IsEffectivelyVisible: true });
            await driver.WaitForAsync(() => Pictures(commit).All(picture => picture.Bounds.Height >= 95));

            // The pane is low, so the switch is below the picture, out of view.
            Toggle(commit, "Swipe")!.BringIntoView();
            commit.UpdateLayout();
            WindowDriver.Click(Toggle(commit, "Swipe")!);
            var overlay = commit.GetVisualDescendants().OfType<ImageOverlay>().Single();
            await driver.WaitForAsync(() => overlay.IsEffectivelyVisible && overlay.Bounds.Height >= 95);
        });
    }

    private static ToggleButton? Toggle(Control view, string text) => view.GetVisualDescendants()
        .OfType<ToggleButton>().SingleOrDefault(button => Equals(button.Content, text));

    [Fact]
    public async Task BrowseFiles_ShowsThePictureOfAnImageFile()
    {
        using var repo = new TempRepo();
        File.WriteAllBytes(Path.Combine(repo.RepoPath, "logo.png"), Png(40, 20, SKColors.Red));
        repo.Commit("Base");

        await app.RunAsync(async driver =>
        {
            await driver.OpenAsync(repo, commits: 1);
            driver.Press(PhysicalKey.E, WindowDriver.PlatformModifier | RawInputModifiers.Shift);
            RepoBrowserWindow? browser = null;
            await driver.WaitForAsync(() => (browser = FindBrowser()) is { IsActive: true });
            var model = (RepoBrowserViewModel)browser!.DataContext!;
            await driver.WaitForAsync(() => model.CommitSha.Length > 0 && !model.IsContentsLoading);
            var list = browser.FindControl<ListBox>("TreeList")!;
            var row = model.Rows.Cast<RepoTreeRow>().Single(entry => entry.Name == "logo.png");
            list.UpdateLayout();
            WindowDriver.Click(list.ContainerFromItem(row)!);

            var contents = browser.FindControl<RepoContentsView>("ContentsView")!;
            await driver.WaitForAsync(() => model.ContentsImages is not null && Pictures(contents).Count == 1);
            Assert.True(Shows(contents, "40 × 20 px"));
            Assert.False(model.HasContentsMessage);
            WindowDriver.Press(browser, PhysicalKey.W, WindowDriver.PlatformModifier);
            await driver.ConfirmCloseAsync(browser);
            await driver.WaitForAsync(() => FindBrowser() is null);
        });
    }

    [Fact]
    public async Task Decode_DoesNotUnpackAHugePicture_AndReportsUnknownBytes()
    {
        await app.RunAsync(_ =>
        {
            var huge = ImageDecoder.Decode(WithSize(Png(1, 1, SKColors.Red), 100_000, 100_000), 40_000_000);
            Assert.Null(huge.Bitmap);
            Assert.Equal(ImageDecoder.TooLargeMessage, huge.Problem);
            Assert.Equal((100_000, 100_000), (huge.Width, huge.Height));

            var unknown = ImageDecoder.Decode([1, 2, 0, 3], 40_000_000);
            Assert.Null(unknown.Bitmap);
            Assert.Equal(ImageDecoder.UnreadableMessage, unknown.Problem);
            return Task.CompletedTask;
        });
    }

    [Theory]
    [InlineData(SKEncodedImageFormat.Png)]
    [InlineData(SKEncodedImageFormat.Jpeg)]
    [InlineData(SKEncodedImageFormat.Webp)]
    public async Task Decode_ReadsTheFormatsOfTheAvaloniaBackend(SKEncodedImageFormat format)
    {
        await app.RunAsync(_ =>
        {
            var decoded = ImageDecoder.Decode(Encode(6, 4, SKColors.Blue, format), 40_000_000);
            using var bitmap = decoded.Bitmap;
            Assert.NotNull(bitmap);
            Assert.Equal((6, 4), (decoded.Width, decoded.Height));
            return Task.CompletedTask;
        });
    }

    private static RepoBrowserWindow? FindBrowser() =>
        Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop
            ? desktop.Windows.OfType<RepoBrowserWindow>().SingleOrDefault()
            : null;

    private static List<Image> Pictures(Control view) => view.GetVisualDescendants()
        .OfType<ImageDiffView>().Single()
        .GetVisualDescendants().OfType<Image>().Where(picture => picture.Source is not null).ToList();

    private static bool Shows(Control view, string text) => view.GetVisualDescendants()
        .OfType<ImageDiffView>().Single()
        .GetVisualDescendants().OfType<TextBlock>()
        .Any(block => block.Text?.Contains(text, StringComparison.Ordinal) == true);

    private static byte[] Png(int width, int height, SKColor color) =>
        Encode(width, height, color, SKEncodedImageFormat.Png);

    private static byte[] Encode(int width, int height, SKColor color, SKEncodedImageFormat format)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(color);
        using var data = bitmap.Encode(format, 90);
        return data.ToArray();
    }

    // The IHDR chunk starts at byte 12: its name, the width, the height, five more bytes and the checksum.
    private static byte[] WithSize(byte[] png, int width, int height)
    {
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(png.AsSpan(16), width);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(png.AsSpan(20), height);
        var crc = uint.MaxValue;
        foreach (var value in png.AsSpan(12, 17))
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc & 1) == 0 ? crc >> 1 : (crc >> 1) ^ 0xEDB88320;
            }
        }

        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(png.AsSpan(29), ~crc);
        return png;
    }
}