using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Woodpile.App.ViewModels.Dialogs;
using Woodpile.App.Views;
using Woodpile.Git.Ops;
using Woodpile.WindowTests.Fixtures;

namespace Woodpile.WindowTests;

[Collection(HeadlessAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class RefNameDialogWindowTests(HeadlessApp app)
{
    [Fact]
    public async Task Rename_WithOccupiedOrInvalidName_DisablesRename()
    {
        using var repo = HistoryRepo.Create(1);
        repo.Branch("topic");
        var operations = new BranchOps(repo.Runner);
        await app.RunAsync(async driver =>
        {
            var dialog = new RenameBranchDialog(
                "main",
                ["main", "topic"],
                (name, token) => operations.IsValidNameAsync(repo.RepoPath, name, token));
            var result = dialog.ShowDialog<string?>(driver.Window);
            var field = await FieldAsync(driver, dialog);
            var rename = ButtonOf(dialog, "Rename");

            Assert.False(rename.IsEnabled);
            Assert.DoesNotContain(VisibleTextsOf(dialog), text => text.Contains("already exists", StringComparison.Ordinal));
            Assert.DoesNotContain(VisibleTextsOf(dialog), text => text.Contains("not valid", StringComparison.Ordinal));

            field.Text = "topic";
            await driver.WaitForAsync(() => VisibleTextsOf(dialog).Contains("Branch \"topic\" already exists."));
            Assert.False(rename.IsEnabled);
            Assert.Contains("error", field.Classes);

            field.Text = "bad..name";
            await driver.WaitForAsync(() => VisibleTextsOf(dialog).Contains("Branch name is not valid."));
            Assert.False(rename.IsEnabled);

            field.Text = "renamed";
            await driver.WaitForAsync(() => rename.IsEnabled);
            rename.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

            Assert.Equal("renamed", await result.WaitAsync(TimeSpan.FromSeconds(20)));
        });
    }

    [Fact]
    public async Task CheckoutRemote_AcceptsAnExistingLocalBranch()
    {
        using var repo = HistoryRepo.Create(1);
        var operations = new BranchOps(repo.Runner);
        await app.RunAsync(async driver =>
        {
            var dialog = new CheckoutRemoteDialog(
                "origin/topic",
                "topic",
                ["main", "topic"],
                (name, token) => operations.IsValidNameAsync(repo.RepoPath, name, token));
            var result = dialog.ShowDialog<CheckoutRemoteDialogResult?>(driver.Window);
            var field = await FieldAsync(driver, dialog);
            var checkout = ButtonOf(dialog, "Checkout");
            var track = dialog.GetVisualDescendants().OfType<CheckBox>().Single();

            await driver.WaitForAsync(() => checkout.IsEnabled);
            Assert.True(field.IsExisting);
            Assert.Contains("Branch 'topic' already exists. Checkout switches to it.", VisibleTextsOf(dialog));
            Assert.False(track.IsEnabled);

            field.Text = "bad..name";
            await driver.WaitForAsync(() => VisibleTextsOf(dialog).Contains("Branch name is not valid."));
            Assert.False(checkout.IsEnabled);

            field.Text = "topic";
            await driver.WaitForAsync(() => checkout.IsEnabled);
            Assert.True(field.IsExisting);
            Assert.False(track.IsEnabled);
            checkout.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

            var answer = await result.WaitAsync(TimeSpan.FromSeconds(20));
            Assert.NotNull(answer);
            Assert.Equal(("topic", true), (answer.LocalBranchName, answer.CheckoutExisting));
        });
    }

    [Fact]
    public async Task WorktreeCreate_WithOccupiedOrInvalidName_DisablesCreate()
    {
        using var repo = HistoryRepo.Create(1);
        var operations = new BranchOps(repo.Runner);
        await app.RunAsync(async driver =>
        {
            var dialog = new WorktreeCreateDialog(
                repo.RepoPath,
                "main",
                ["main"],
                null,
                null,
                null,
                false,
                false,
                null,
                (name, token) => operations.IsValidNameAsync(repo.RepoPath, name, token));
            var result = dialog.ShowDialog<WorktreeCreateDialogResult?>(driver.Window);
            var field = await FieldAsync(driver, dialog);
            var create = ButtonOf(dialog, "Create");

            Assert.False(create.IsEnabled);
            Assert.DoesNotContain(VisibleTextsOf(dialog), text => text.Contains("Enter a new branch name.", StringComparison.Ordinal));

            field.Text = "main";
            await driver.WaitForAsync(() => VisibleTextsOf(dialog).Contains("Branch \"main\" already exists."));
            Assert.False(create.IsEnabled);

            field.Text = "bad..name";
            await driver.WaitForAsync(() => VisibleTextsOf(dialog).Contains("Branch name is not valid."));
            Assert.False(create.IsEnabled);

            field.Text = "feature";
            await driver.WaitForAsync(() => create.IsEnabled);
            create.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

            var answer = await result.WaitAsync(TimeSpan.FromSeconds(20));
            Assert.NotNull(answer);
            Assert.Equal("feature", answer.BranchName);
        });
    }

    [Fact]
    public async Task BranchAndTagDialogs_WithOccupiedOrInvalidName_DisableCreate()
    {
        using var repo = HistoryRepo.Create(1);
        var branches = new BranchOps(repo.Runner);
        var tags = new TagOps(repo.Runner);
        await app.RunAsync(async driver =>
        {
            var branchDialog = new BranchDialog(
                null,
                existingBranchNames: ["main"],
                validateName: (name, token) => branches.IsValidNameAsync(repo.RepoPath, name, token));
            var branchResult = branchDialog.ShowDialog<BranchDialogResult?>(driver.Window);
            var branchField = await FieldAsync(driver, branchDialog);
            var createBranch = ButtonOf(branchDialog, "Create");
            Assert.False(createBranch.IsEnabled);

            branchField.Text = "main";
            await driver.WaitForAsync(() => VisibleTextsOf(branchDialog).Contains("Branch \"main\" already exists."));
            branchField.Text = "bad..name";
            await driver.WaitForAsync(() => VisibleTextsOf(branchDialog).Contains("Branch name is not valid."));
            Assert.False(createBranch.IsEnabled);
            branchField.Text = "feature";
            await driver.WaitForAsync(() => createBranch.IsEnabled);
            createBranch.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var branchAnswer = await branchResult.WaitAsync(TimeSpan.FromSeconds(20));
            Assert.NotNull(branchAnswer);
            Assert.Equal("feature", branchAnswer.Name);

            var tagDialog = new NewTagDialog(
                "1234567",
                "Change 0001",
                existingTagNames: ["v1"],
                validateName: (name, token) => tags.IsValidNameAsync(repo.RepoPath, name, token));
            var tagResult = tagDialog.ShowDialog<NewTagDialogResult?>(driver.Window);
            var tagField = await FieldAsync(driver, tagDialog);
            var createTag = ButtonOf(tagDialog, "Create");
            Assert.False(createTag.IsEnabled);

            tagField.Text = "v1";
            await driver.WaitForAsync(() => VisibleTextsOf(tagDialog).Contains("Tag \"v1\" already exists."));
            tagField.Text = "bad..name";
            await driver.WaitForAsync(() => VisibleTextsOf(tagDialog).Contains("Tag name is not valid."));
            Assert.False(createTag.IsEnabled);
            tagField.Text = "v2";
            await driver.WaitForAsync(() => createTag.IsEnabled);
            createTag.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var tagAnswer = await tagResult.WaitAsync(TimeSpan.FromSeconds(20));
            Assert.NotNull(tagAnswer);
            Assert.Equal("v2", tagAnswer.Name);
        });
    }

    private static async Task<RefNameField> FieldAsync(WindowDriver driver, Window dialog)
    {
        await driver.WaitForAsync(() => dialog.IsVisible && dialog.GetVisualDescendants().OfType<RefNameField>().Any());
        return dialog.GetVisualDescendants().OfType<RefNameField>().Single();
    }

    private static Button ButtonOf(Window dialog, string text) =>
        dialog.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, text));

    private static IReadOnlyList<string> VisibleTextsOf(Window dialog) =>
        dialog.GetVisualDescendants().OfType<TextBlock>()
            .Where(block => block.IsEffectivelyVisible)
            .Select(block => block.Text ?? string.Empty)
            .ToList();
}
