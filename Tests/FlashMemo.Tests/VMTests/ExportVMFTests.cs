using FlashMemo.Model.Persistence;
using FlashMemo.Services;
using FlashMemo.ViewModel.Factories;
using FlashMemo.ViewModel.Wrappers;
using FluentAssertions;
using Microsoft.VisualBasic.FileIO;
using Moq;

namespace FlashMemo.Tests.VMTests;

public class ExportVMFTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExportFactories_RestoreAvailableDirectoryOrUseDocuments(bool rememberedDirectoryExists)
    {
        var directory = Directory.CreateTempSubdirectory("FlashMemo-ExportVMFTests-");
        try
        {
            string remembered = rememberedDirectoryExists ? directory.FullName : Path.Combine(directory.FullName, "removed");
            string expected = rememberedDirectoryExists ? remembered : SpecialDirectories.MyDocuments;
            var session = new Mock<ILastSessionService>(MockBehavior.Strict);
            session.SetupGet(service => service.LastExportDir).Returns(remembered);
            var counter = new Mock<ICountingService>(MockBehavior.Strict);
            counter.Setup(service => service.AllCardsInDecks(It.IsAny<IEnumerable<long>>())).ReturnsAsync(1);
            var exporter = Mock.Of<IExportService>();
            var dialogs = new Mock<IDialogService>(MockBehavior.Strict);

            var cards = await new ExportVMF(exporter, counter.Object, dialogs.Object, Helpers.GetSafetyNet(dialogs.Object),
                session.Object).TryCreateAsync(7, [CreateDeck(1)], () => { });
            var profile = new UserVM(new UserEntity { Id = 7, Name = "Profile" }, default);
            var package = new FlameExportVMF(exporter, session.Object).Create(() => { }, profile);

            cards.Should().NotBeNull();
            Path.GetDirectoryName(cards!.MyPath).Should().Be(expected);
            Path.GetDirectoryName(package.MyPath).Should().Be(expected);
            dialogs.VerifyNoOtherCalls();
        }
        finally
        {
            directory.Delete();
        }
    }

    [Theory]
    [InlineData("AC/DC", "AC\uFF0FDC")]
    [InlineData(@"AC\DC", "AC\uFF0FDC")]
    [InlineData("A:B?", "A_B_")]
    public void PackageExport_SuggestsAFileInsideRememberedDirectory(string profileName, string filenamePart)
    {
        string directory = Path.TrimEndingDirectorySeparator(Path.GetTempPath());
        var session = Mock.Of<ILastSessionService>(service => service.LastExportDir == directory);
        var profile = new UserVM(new UserEntity { Id = 7, Name = profileName }, default);
        var package = new FlameExportVMF(Mock.Of<IExportService>(), session).Create(() => { }, profile);

        Path.GetDirectoryName(package.MyPath).Should().Be(directory);
        Path.GetFileName(package.MyPath).Should().Be($"'{filenamePart}' export.flamepkg");
        profile.Name.Should().Be(profileName);
    }

    [Fact]
    public async Task TryCreateAsync_NoCardsShowsInformationWithoutCreatingPopup()
    {
        var counter = new Mock<ICountingService>(MockBehavior.Strict);
        counter.Setup(service => service.AllCardsInDecks(It.IsAny<IEnumerable<long>>())).ReturnsAsync(0);
        var exporter = new Mock<IExportService>(MockBehavior.Strict);
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        dialogs.Setup(service => service.ShowNoCardsFoundToExport());
        var factory = new ExportVMF(exporter.Object, counter.Object, dialogs.Object,
            Helpers.GetSafetyNet(dialogs.Object), Mock.Of<ILastSessionService>());

        var vm = await factory.TryCreateAsync(7, [CreateDeck(1)], () => { });

        vm.Should().BeNull();
        dialogs.Verify(service => service.ShowNoCardsFoundToExport(), Times.Once);
        dialogs.VerifyNoOtherCalls();
        exporter.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TryCreateAsync_FlattensSelectedTreesWithoutDuplicateDeckIds(bool selectDescendantToo)
    {
        var root = CreateDeck(1);
            var child = CreateDeck(2);
                var grandchild = CreateDeck(3);
        var otherRoot = CreateDeck(4);
        
        root.AddChild(child);
        child.AddChild(grandchild);
        DeckNode[] selection = selectDescendantToo ? [root, child, otherRoot] : [root, otherRoot];
        long[] countedIds = [];
        var counter = new Mock<ICountingService>(MockBehavior.Strict);
        counter.Setup(service => service.AllCardsInDecks(It.IsAny<IEnumerable<long>>()))
            .Callback<IEnumerable<long>>(ids => countedIds = ids.ToArray())
            .ReturnsAsync(1);
        var factory = new ExportVMF(Mock.Of<IExportService>(), counter.Object, Mock.Of<IDialogService>(),
            Helpers.GetSafetyNet(), Mock.Of<ILastSessionService>());

        var vm = await factory.TryCreateAsync(7, selection, () => { });

        vm.Should().NotBeNull();
        // CSV preparation requires one ID per deck path. Repeated descendants
        // otherwise trigger a modal error instead of exporting the selection.
        countedIds.Should().OnlyHaveUniqueItems();
        countedIds.Should().BeEquivalentTo(new long[] { 1, 2, 3, 4 });
        counter.Verify(service => service.AllCardsInDecks(It.IsAny<IEnumerable<long>>()), Times.Once);
        counter.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TryCreateAsync_CountFailureRetriesOrReturnsNullOnCancel(bool retry)
    {
        var counter = new Mock<ICountingService>(MockBehavior.Strict);
        counter.SetupSequence(service => service.AllCardsInDecks(It.IsAny<IEnumerable<long>>()))
            .ThrowsAsync(new IOException())
            .ReturnsAsync(1);
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        dialogs.Setup(service => service.ShowError(It.IsAny<string>(), "Error", DialogButtons.RetryCancel))
            .Returns(retry ? DialogResult.Retry : DialogResult.Cancel);
        var factory = new ExportVMF(Mock.Of<IExportService>(), counter.Object, dialogs.Object,
            Helpers.GetSafetyNet(dialogs.Object), Mock.Of<ILastSessionService>());

        var vm = await factory.TryCreateAsync(7, [CreateDeck(1)], () => { });

        (vm is not null).Should().Be(retry);
        counter.Verify(service => service.AllCardsInDecks(It.IsAny<IEnumerable<long>>()),
            Times.Exactly(retry ? 2 : 1));
        dialogs.Verify(service => service.ShowError(It.IsAny<string>(), "Error", DialogButtons.RetryCancel), Times.Once);
        dialogs.VerifyNoOtherCalls();
    }

    private static DeckNode CreateDeck(long id)
        => new(new Deck { Id = id, UserId = 7, Name = $"Deck {id}" }, []);
}