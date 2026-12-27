using FlashMemo.Model.Persistence;
using FlashMemo.Services;
using FlashMemo.ViewModel.Factories;
using FlashMemo.ViewModel.Popups;
using FlashMemo.ViewModel.Windows;
using FlashMemo.ViewModel.Wrappers;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace FlashMemo.Tests.VMTests;

public class FlameImportWorkflowTests
{
    private const string PackagePath = "profile.flamePKG";
    private readonly Mock<IImportService> imports = new(MockBehavior.Strict);
    private readonly Mock<IUserVMBuilder> builder = new(MockBehavior.Strict);
    private readonly Mock<IDialogService> dialogs = new(MockBehavior.Strict);

    [Theory]
    [InlineData("", "Original profile")]
    [InlineData("   ", "Original profile")]
    [InlineData("New name", "New name")]
    public async Task Confirm_UsesChosenNameAndReportsSuccessOnlyAfterSave(string input, string expected)
    {
        var profile = UserEntity.Create("Original profile");
        var save = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        imports.Setup(service => service.TryReadFlameAsync(PackagePath)).ReturnsAsync(profile);
        imports.Setup(service => service.TryImportUserAsync(It.Is<UserEntity>(user => user.Name == expected)))
            .Returns(save.Task);
        builder.Setup(service => service.BuildCounted(profile)).ReturnsAsync(() => new UserVM(profile, default));
        var chooser = CreateChooser();
        var popup = await OpenImport(chooser);
        popup.ImportedUserName = input;
        var messages = new List<string>();
        popup.ToastRequested += messages.Add;

        var confirmation = popup.ConfirmCommand.ExecuteAsync(null);
        chooser.CurrentPopup.Should().BeSameAs(popup);
        chooser.Users.Should().BeEmpty();
        messages.Should().BeEmpty();
        builder.VerifyNoOtherCalls();

        save.SetResult(true);
        await confirmation;

        chooser.CurrentPopup.Should().BeNull();
        chooser.Users.Should().ContainSingle().Which.Name.Should().Be(expected);
        messages.Should().ContainSingle().Which.Should().Contain(expected);
        imports.VerifyAll();
        builder.VerifyAll();
        dialogs.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("   ", "")]
    [InlineData("", "   ")]
    [InlineData(null, "   ")]
    public async Task Confirm_WhenBothNamesAreBlank_RequiresANameBeforeSaving(string? packageName, string input)
    {
        var profile = UserEntity.Create(packageName!);
        imports.Setup(service => service.TryReadFlameAsync(PackagePath)).ReturnsAsync(profile);
        dialogs.Setup(service => service.ShowInfo(It.Is<string>(message => message.Contains("empty or whitespace")),
            "Info", DialogButtons.OK)).Returns(DialogResult.OK);
        var chooser = CreateChooser();
        var popup = await OpenImport(chooser);
        popup.ImportedUserName = input;
        var messages = new List<string>();
        popup.ToastRequested += messages.Add;

        await popup.ConfirmCommand.ExecuteAsync(null);

        chooser.CurrentPopup.Should().BeSameAs(popup);
        chooser.Users.Should().BeEmpty();
        popup.MyPath.Should().Be(PackagePath);
        popup.ImportedUserName.Should().Be(input);
        messages.Should().BeEmpty();
        imports.Verify(service => service.TryReadFlameAsync(PackagePath), Times.Once);
        imports.VerifyNoOtherCalls();
        builder.VerifyNoOtherCalls();
        dialogs.Verify(service => service.ShowInfo(It.IsAny<string>(), "Info", DialogButtons.OK), Times.Once);
        dialogs.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Confirm_WhenNamesConflict_AllowsCorrectionBeforeSaving()
    {
        var profile = UserEntity.Create("Original profile");
        imports.Setup(service => service.TryReadFlameAsync(PackagePath)).ReturnsAsync(profile);
        dialogs.Setup(service => service.ShowInfo(It.Is<string>(message => message.Contains("already taken")),
            "Info", DialogButtons.OK)).Returns(DialogResult.OK);
        var chooser = CreateChooser();
        chooser.Users.Add(new UserVM(new UserEntity { Id = 1, Name = "Original profile" }, default));
        chooser.Users.Add(new UserVM(new UserEntity { Id = 2, Name = "Another profile" }, default));
        var popup = await OpenImport(chooser);

        await popup.ConfirmCommand.ExecuteAsync(null);
        popup.ImportedUserName = "Another profile";
        await popup.ConfirmCommand.ExecuteAsync(null);

        chooser.CurrentPopup.Should().BeSameAs(popup);
        chooser.Users.Select(user => user.Name).Should().Equal("Original profile", "Another profile");
        profile.Name.Should().Be("Original profile");
        imports.Verify(service => service.TryImportUserAsync(It.IsAny<UserEntity>()), Times.Never);
        builder.VerifyNoOtherCalls();
        dialogs.Verify(service => service.ShowInfo(It.IsAny<string>(), "Info", DialogButtons.OK), Times.Exactly(2));

        popup.ImportedUserName = "Restored profile";
        imports.Setup(service => service.TryImportUserAsync(It.Is<UserEntity>(user => user.Name == "Restored profile")))
            .ReturnsAsync(true);
        builder.Setup(service => service.BuildCounted(profile)).ReturnsAsync(() => new UserVM(profile, default));

        await popup.ConfirmCommand.ExecuteAsync(null);

        chooser.CurrentPopup.Should().BeNull();
        chooser.Users.Select(user => user.Name).Should().Equal("Original profile", "Another profile", "Restored profile");
        imports.Verify(service => service.TryImportUserAsync(It.IsAny<UserEntity>()), Times.Once);
        imports.VerifyAll();
        builder.VerifyAll();
    }

    [Fact]
    public async Task Confirm_WhenSaveFails_KeepsThePopupAndReadsTheOriginalNameAgainForRetry()
    {
        var profile = UserEntity.Create("Original profile");
        var retriedProfile = UserEntity.Create("Original profile");
        imports.SetupSequence(service => service.TryReadFlameAsync(PackagePath))
            .ReturnsAsync(profile)
            .ReturnsAsync(retriedProfile);
        imports.Setup(service => service.TryImportUserAsync(It.Is<UserEntity>(user => user.Name == "New name")))
            .ReturnsAsync(false);
        var chooser = CreateChooser();
        var popup = await OpenImport(chooser);
        popup.ImportedUserName = "New name";
        var messages = new List<string>();
        popup.ToastRequested += messages.Add;

        await popup.ConfirmCommand.ExecuteAsync(null);

        chooser.CurrentPopup.Should().BeSameAs(popup);
        chooser.Users.Should().BeEmpty();
        messages.Should().BeEmpty();
        popup.ImportedUserName.Should().Be("New name");
        profile.Name.Should().Be("New name");
        builder.VerifyNoOtherCalls();

        popup.ImportedUserName = "";
        imports.Setup(service => service.TryImportUserAsync(It.Is<UserEntity>(user =>
            ReferenceEquals(user, retriedProfile) && user.Name == "Original profile")))
            .ReturnsAsync(true);
        builder.Setup(service => service.BuildCounted(retriedProfile)).ReturnsAsync(() => new UserVM(retriedProfile, default));

        await popup.ConfirmCommand.ExecuteAsync(null);

        chooser.CurrentPopup.Should().BeNull();
        chooser.Users.Should().ContainSingle().Which.Name.Should().Be("Original profile");
        messages.Should().ContainSingle();
        imports.Verify(service => service.TryReadFlameAsync(PackagePath), Times.Exactly(2));
        imports.VerifyAll();
        builder.VerifyAll();
        dialogs.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Confirm_WhenPathChangesAfterFailure_ReadsAndSavesTheNewPackage(bool nameConflict)
    {
        var firstProfile = UserEntity.Create("Original profile");
        var replacement = UserEntity.Create("Replacement profile");
        const string replacementPath = "replacement.flamepkg";
        var chooser = CreateChooser();
        imports.Setup(service => service.TryReadFlameAsync(PackagePath)).ReturnsAsync(firstProfile);
        if (nameConflict)
        {
            chooser.Users.Add(new UserVM(new UserEntity { Id = 1, Name = firstProfile.Name }, default));
            dialogs.Setup(service => service.ShowInfo(It.Is<string>(message => message.Contains("already taken")),
                "Info", DialogButtons.OK)).Returns(DialogResult.OK);
        }
        else imports.Setup(service => service.TryImportUserAsync(firstProfile)).ReturnsAsync(false);

        var popup = await OpenImport(chooser);
        await popup.ConfirmCommand.ExecuteAsync(null);
        chooser.CurrentPopup.Should().BeSameAs(popup);
        chooser.Users.Should().HaveCount(nameConflict ? 1 : 0);
        builder.VerifyNoOtherCalls();

        popup.MyPath = replacementPath;
        imports.Setup(service => service.TryReadFlameAsync(replacementPath)).ReturnsAsync(replacement);
        imports.Setup(service => service.TryImportUserAsync(replacement)).ReturnsAsync(true);
        builder.Setup(service => service.BuildCounted(replacement)).ReturnsAsync(new UserVM(replacement, default));

        await popup.ConfirmCommand.ExecuteAsync(null);

        chooser.CurrentPopup.Should().BeNull();
        chooser.Users.Should().HaveCount(nameConflict ? 2 : 1);
        chooser.Users.Last().Name.Should().Be(replacement.Name);
        imports.Verify(service => service.TryReadFlameAsync(PackagePath), Times.Once);
        imports.Verify(service => service.TryReadFlameAsync(replacementPath), Times.Once);
        imports.Verify(service => service.TryImportUserAsync(firstProfile), nameConflict ? Times.Never() : Times.Once());
        imports.Verify(service => service.TryImportUserAsync(replacement), Times.Once);
        imports.VerifyNoOtherCalls();
        builder.VerifyAll();
        builder.VerifyNoOtherCalls();
        dialogs.VerifyAll();
        dialogs.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Confirm_WhenCountingFails_AddsTheSavedProfileWithUncountedStats()
    {
        var profile = UserEntity.Create("Imported profile");
        profile.Id = 7;
        var row = new UserVM(profile, new UserVMStats { Created = profile.Created });
        imports.Setup(service => service.TryReadFlameAsync(PackagePath)).ReturnsAsync(profile);
        imports.Setup(service => service.TryImportUserAsync(profile)).ReturnsAsync(true);
        builder.Setup(service => service.BuildCounted(profile)).ThrowsAsync(new IOException("Count query failed"));
        builder.Setup(service => service.BuildUncounted(profile)).Returns(row);
        var chooser = CreateChooser();
        var popup = await OpenImport(chooser);
        var messages = new List<string>();
        popup.ToastRequested += messages.Add;

        await popup.ConfirmCommand.ExecuteAsync(null);

        chooser.CurrentPopup.Should().BeNull();
        chooser.Users.Should().ContainSingle().Which.Should().BeSameAs(row);
        messages.Should().ContainSingle().Which.Should().Be("Successfully imported user Imported profile!");
        imports.Verify(service => service.TryImportUserAsync(profile), Times.Once);
        imports.VerifyAll();
        builder.Verify(service => service.BuildCounted(profile), Times.Once);
        builder.Verify(service => service.BuildUncounted(profile), Times.Once);
        builder.VerifyNoOtherCalls();
        dialogs.VerifyNoOtherCalls();
    }

    private UserSelectVM CreateChooser()
        => new(null!, builder.Object, null!, null!, null!, NullLogger<UserSelectVM>.Instance,
            dialogs.Object, Helpers.GetSafetyNet(dialogs.Object), exportVMF: null!,
            importVMF: new FlameImportVMF(imports.Object, builder.Object, NullLogger<FlameImportVM>.Instance,
                dialogs.Object, Mock.Of<ILastSessionService>()));

    private static async Task<FlameImportVM> OpenImport(UserSelectVM chooser)
    {
        await chooser.ImportUserCommand.ExecuteAsync(null);
        var popup = chooser.CurrentPopup.Should().BeOfType<FlameImportVM>().Subject;
        popup.MyPath = PackagePath;
        return popup;
    }
}