using FlashMemo.Model;
using FlashMemo.Model.Persistence;
using FlashMemo.Repositories;
using FlashMemo.Services;
using FlashMemo.ViewModel.Bases;
using FlashMemo.ViewModel.Popups;
using FlashMemo.ViewModel.Wrappers;
using FluentAssertions;
using Moq;

namespace FlashMemo.Tests.VMTests;

public class ExportWorkflowTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("FlashMemo-ExportWorkflowTests-");

    [Theory]
    [InlineData(null, 0)]
    [InlineData(0, 0)]
    [InlineData(2, 1)]
    public async Task TextExport_ClosesOnlyForPositiveCountAndDoesNotInspectDeckTree(int? count, int expectedCloses)
    {
        int closed = 0;
        var tree = new Mock<ICollection<DeckNode>>(MockBehavior.Strict);
        var exporter = new Mock<IExportService>(MockBehavior.Strict);
        var vm = CreateViewModel(exporter.Object, () => closed++, tree.Object);
        exporter.Setup(service => service.TryExportTxtAsync(vm.MyPath, 7,
                It.Is<ICollection<long>>(ids => ids.SequenceEqual(new long[] { 1 })), " - ", '\n'))
            .ReturnsAsync(count);

        await vm.ConfirmCommand.ExecuteAsync(null);

        closed.Should().Be(expectedCloses);
        vm.ConfirmCommand.CanExecute(null).Should().BeTrue();
        tree.VerifyNoOtherCalls();
        exporter.Verify(service => service.TryExportTxtAsync(vm.MyPath, 7,
            It.IsAny<ICollection<long>>(), " - ", '\n'), Times.Once);
        exporter.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CsvExport_UsesDeckNameAtConfirmation()
    {
        var deck = new DeckNode(new Deck { Id = 1, Name = "Original" }, []);
        CardEntity[] cards = [new() { DeckId = 1, Deck = deck.ToEntity(), Note = StandardNote.CreateHashless("front", "back") }];
        var serializer = new Mock<INoteSerializer>(MockBehavior.Strict);
        serializer.Setup(service => service.Serialize(cards)).Returns(new[] { (cards[0], cards[0].Note) });
        var exporter = Helpers.CreateExportService(serializer.Object, cards);
        var vm = CreateViewModel(exporter, deckTree: [deck]);
        vm.Format = FileFormat.csv;

        deck.BeginRenameCommand.Execute(null);
        deck.TempName = "Renamed before confirming";
        await deck.RenameAsync(_ => Task.FromResult(true));

        await vm.ConfirmCommand.ExecuteAsync(null);

        (await File.ReadAllTextAsync(vm.MyPath)).Should().Contain("front,back,Renamed before confirming,N/A");
        serializer.Verify(service => service.Serialize(cards), Times.Once);
    }

    [Fact]
    public async Task Retry_ReusesPreparedContentAndOriginalPath_AndClosesOnlyAfterSuccess()
    {
        int closed = 0;
        CardEntity[] cards = [new() { Note = StandardNote.CreateHashless("front", "back") }];
        var query = new Mock<ICardQueryService>(MockBehavior.Strict);
        query.Setup(service => service.GetCardsWhere(It.IsAny<Filters>(), CardsOrder.Created, SortingDirection.Ascending))
            .ReturnsAsync(cards);
        var serializer = new Mock<INoteSerializer>(MockBehavior.Strict);
        serializer.Setup(service => service.Serialize(cards)).Returns(new[] { (cards[0], cards[0].Note) });
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        var exporter = new ExportService(serializer.Object, query.Object, dialogs.Object,
            Helpers.GetSafetyNet(dialogs.Object), Mock.Of<IUserRepo>(), Mock.Of<ILastSessionService>());
        var vm = CreateViewModel(exporter, () => closed++);
        string path = vm.MyPath;
        await File.WriteAllTextAsync(path, "previous export");
        using var locked = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        dialogs.Setup(service => service.ShowWarning(It.IsAny<string>(), "Overwrite?", DialogButtons.YesNo))
            .Returns(DialogResult.Yes);
        dialogs.SetupSequence(service => service.ShowError(It.IsAny<string>(), "Error", DialogButtons.RetryCancel))
            .Returns(() =>
            {
                closed.Should().Be(0);
                vm.MyPath = Path.ChangeExtension(path, ".changed.txt");
                locked.Dispose();
                return DialogResult.Retry;
            })
            .Returns(DialogResult.Cancel);

        await vm.ConfirmCommand.ExecuteAsync(null);

        closed.Should().Be(1);
        (await File.ReadAllTextAsync(path)).Should().Be("front - back\n");
        directory.GetFiles().Should().ContainSingle(file => file.FullName == path);
        query.Verify(service => service.GetCardsWhere(It.IsAny<Filters>(), CardsOrder.Created, SortingDirection.Ascending), Times.Once);
        serializer.Verify(service => service.Serialize(cards), Times.Once);
        dialogs.Verify(service => service.ShowWarning(It.IsAny<string>(), "Overwrite?", DialogButtons.YesNo), Times.Once);
        dialogs.Verify(service => service.ShowError(It.IsAny<string>(), "Error", DialogButtons.RetryCancel), Times.Once);
        dialogs.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PreparationFailure_ShowsErrorWithoutSavingOrClosing(bool queryFails)
    {
        int closed = 0;
        var query = new Mock<ICardQueryService>(MockBehavior.Strict);
        var read = query.Setup(service => service.GetCardsWhere(It.IsAny<Filters>(), CardsOrder.Created, SortingDirection.Ascending));
        CardEntity[] cards = [new()];
        var serializer = new Mock<INoteSerializer>(MockBehavior.Strict);
        if (queryFails)
            read.ThrowsAsync(new InvalidOperationException());
        else
        {
            read.ReturnsAsync(cards);
            serializer.Setup(service => service.Serialize(cards)).Throws(new NotSupportedException("Unsupported note"));
        }
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        dialogs.Setup(service => service.ShowError(It.IsAny<string>(), "Error", DialogButtons.OK)).Returns(DialogResult.OK);
        var session = new Mock<ILastSessionService>();
        var exporter = new ExportService(serializer.Object, query.Object, dialogs.Object,
            Helpers.GetSafetyNet(dialogs.Object), Mock.Of<IUserRepo>(), session.Object);
        var vm = CreateViewModel(exporter, () => closed++);

        await vm.ConfirmCommand.ExecuteAsync(null);

        closed.Should().Be(0);
        directory.GetFileSystemInfos().Should().BeEmpty();
        session.VerifyNoOtherCalls();
        serializer.Verify(service => service.Serialize(cards), Times.Exactly(queryFails ? 0 : 1));
        dialogs.Verify(service => service.ShowError(It.IsAny<string>(), "Error", DialogButtons.OK), Times.Once);
        dialogs.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(false, false, true)]
    [InlineData(false, false, false)]
    public async Task MissingRequiredCsvColumns_FailsValidationWithoutExportingOrClosing(
        bool selectFront, bool selectBack, bool selectOptional)
    {
        int closed = 0;
        var exporter = new Mock<IExportService>(MockBehavior.Strict);
        var vm = CreateViewModel(exporter.Object, () => closed++);
        vm.Format = FileFormat.csv;
        foreach (var column in vm.CsvColumns)
            column.IsSelected = column.Name switch
            {
                "Front content" => selectFront,
                "Back content" => selectBack,
                _ => selectOptional
            };

        await vm.ConfirmCommand.ExecuteAsync(null);

        vm.GetErrors(nameof(ExportVM.CsvColumns)).Should().ContainSingle()
            .Which.ErrorMessage.Should().Be("Select both front and back content columns to export.");
        vm.ConfirmCommand.CanExecute(null).Should().BeFalse();
        closed.Should().Be(0);
        exporter.VerifyNoOtherCalls();
    }

    private ExportVM CreateViewModel(IExportService exporter, Action? close = null, ICollection<DeckNode>? deckTree = null)
        => new(7, exporter, close ?? (() => { }), [1],
            deckTree ?? [new DeckNode(new Deck { Id = 1, Name = "Deck" }, [])], Mock.Of<ILastSessionService>())
        {
            MyPath = Path.Combine(directory.FullName, "export.txt")
        };

    public void Dispose() => directory.Delete(recursive: true);
}