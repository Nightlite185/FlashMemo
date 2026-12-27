using System.Globalization;
using System.IO;
using CsvHelper;
using FlashMemo.Model;
using FlashMemo.Model.Persistence;
using FlashMemo.Repositories;
using FlashMemo.Services;
using FlashMemo.ViewModel.Bases;
using FlashMemo.ViewModel.Factories;
using FlashMemo.ViewModel.Popups;
using FlashMemo.ViewModel.Wrappers;
using FluentAssertions;
using Moq;

namespace FlashMemo.Tests.VMTests;

public class ExportVMTests : IDisposable
{
    private readonly DirectoryInfo exportDirectory = Directory.CreateTempSubdirectory("FlashMemo-ExportTests-");

    [Fact]
    public async Task DefaultFilename_MatchesTextFormat()
    {
        var vm = await CreateViewModel();

        Path.GetExtension(vm.MyPath).Should().Be(".txt");
        vm.HasErrors.Should().BeFalse();
        vm.ConfirmCommand.CanExecute(null).Should().BeTrue();
    }

    [Theory]
    [InlineData(FileFormat.txt, "", false)]
    [InlineData(FileFormat.txt, "   ", false)]
    [InlineData(FileFormat.txt, "export", false)]
    [InlineData(FileFormat.txt, "export.csv", false)]
    [InlineData(FileFormat.txt, "export.txt.csv", false)]
    [InlineData(FileFormat.txt, "invalid?.txt", false)]
    [InlineData(FileFormat.txt, "export.txt", true)]
    [InlineData(FileFormat.txt, "export.TXT", true)]
    [InlineData(FileFormat.csv, "export", false)]
    [InlineData(FileFormat.csv, "export.txt", false)]
    [InlineData(FileFormat.csv, "export.csv.txt", false)]
    [InlineData(FileFormat.csv, "export.csv", true)]
    [InlineData(FileFormat.csv, "export.CSV", true)]
    public async Task ExportPath_ReportsErrorsAndControlsConfirmation(FileFormat format, string fileName, bool valid)
    {
        var vm = await CreateViewModel();
        vm.Format = format;
        vm.MyPath = string.IsNullOrWhiteSpace(fileName)
            ? fileName
            : Path.Combine(Path.GetTempPath(), fileName);

        vm.GetErrors(nameof(ExportVM.MyPath)).Any().Should().Be(!valid);
        vm.ConfirmCommand.CanExecute(null).Should().Be(valid);
    }

    [Fact]
    public async Task FolderPath_IsRejected()
    {
        var vm = await CreateViewModel();
        vm.MyPath = Path.GetTempPath();

        vm.GetErrors(nameof(ExportVM.MyPath)).Should().NotBeEmpty();
        vm.ConfirmCommand.CanExecute(null).Should().BeFalse();
    }

    [Fact]
    public async Task CorrectingPath_ClearsErrorsAndNotifiesCommand()
    {
        var vm = await CreateViewModel();
        int commandChanges = 0;
        vm.ConfirmCommand.CanExecuteChanged += (_, _) => commandChanges++;

        vm.MyPath = Path.Combine(Path.GetTempPath(), "export.csv");
        vm.MyPath = Path.Combine(Path.GetTempPath(), "export.txt");

        vm.HasErrors.Should().BeFalse();
        vm.ConfirmCommand.CanExecute(null).Should().BeTrue();
        commandChanges.Should().BeGreaterThanOrEqualTo(2);
    }

    [Theory]
    [InlineData(NoteSeparator.Tab, "\t")]
    [InlineData(NoteSeparator.Tab, "::\t")]
    [InlineData(NoteSeparator.Enter, "\n")]
    [InlineData(NoteSeparator.Enter, "::\n")]
    [InlineData(NoteSeparator.Space, " ")]
    [InlineData(NoteSeparator.Space, " - ")]
    [InlineData(NoteSeparator.SemiColon, ";")]
    [InlineData(NoteSeparator.SemiColon, "::;::")]
    public async Task OverlappingSeparators_AreReportedOnBothInputs_AndClearWhenNoteSeparatorChanges(
        NoteSeparator separator, string text)
    {
        var vm = await CreateViewModel();
        vm.NoteSep = separator;
        vm.FieldSeparator = text;

        vm.GetErrors(nameof(ExportVM.FieldSeparator)).Should().NotBeEmpty();
        vm.GetErrors(nameof(ExportVM.NoteSep)).Should().NotBeEmpty();
        vm.ConfirmCommand.CanExecute(null).Should().BeFalse();

        vm.NoteSep = separator == NoteSeparator.Space ? NoteSeparator.Enter : NoteSeparator.Space;

        vm.HasErrors.Should().BeFalse();
        vm.ConfirmCommand.CanExecute(null).Should().BeTrue();
    }

    [Fact]
    public async Task ChangingFieldSeparator_ClearsBothSeparatorErrors()
    {
        var vm = await CreateViewModel();
        vm.FieldSeparator = "::;::";
        vm.NoteSep = NoteSeparator.SemiColon;

        vm.HasErrors.Should().BeTrue();

        vm.FieldSeparator = " - ";

        vm.HasErrors.Should().BeFalse();
        vm.ConfirmCommand.CanExecute(null).Should().BeTrue();
    }

    [Fact]
    public async Task EmptyFieldSeparator_IsRejected()
    {
        var vm = await CreateViewModel();
        vm.FieldSeparator = "";

        vm.GetErrors(nameof(ExportVM.FieldSeparator)).Should().NotBeEmpty();
        vm.ConfirmCommand.CanExecute(null).Should().BeFalse();
    }

    [Fact]
    public async Task ChangingFormat_UpdatesTheExtensionAndClearsUnsupportedFormatErrors()
    {
        var vm = await CreateViewModel();
        vm.Format = (FileFormat)99;
        vm.MyPath = Path.Combine(Path.GetTempPath(), "export.csv");

        vm.GetErrors(nameof(ExportVM.Format)).Should().NotBeEmpty();
        vm.ConfirmCommand.CanExecute(null).Should().BeFalse();

        vm.Format = FileFormat.txt;

        vm.GetErrors(nameof(ExportVM.Format)).Should().BeEmpty();
        Path.GetExtension(vm.MyPath).Should().Be(".txt");
        vm.GetErrors(nameof(ExportVM.MyPath)).Should().BeEmpty();

        vm.MyPath = Path.Combine(Path.GetTempPath(), "export.txt");

        vm.HasErrors.Should().BeFalse();
        vm.ConfirmCommand.CanExecute(null).Should().BeTrue();
    }

    [Fact]
    public async Task SwitchingFormats_PreservesOptionsAndOnlyValidatesVisibleSeparators()
    {
        var vm = await CreateViewModel();
        vm.FieldSeparator = ";";
        vm.NoteSep = NoteSeparator.SemiColon;
        vm.HasErrors.Should().BeTrue();
        var tags = vm.CsvColumns.Single(col => col.Name == "Tags");
        tags.IsSelected = true;

        vm.Format = FileFormat.csv;

        Path.GetExtension(vm.MyPath).Should().Be(".csv");
        vm.HasErrors.Should().BeFalse();
        vm.ConfirmCommand.CanExecute(null).Should().BeTrue();

        vm.Format = FileFormat.txt;

        vm.FieldSeparator.Should().Be(";");
        vm.NoteSep.Should().Be(NoteSeparator.SemiColon);
        vm.HasErrors.Should().BeTrue();
        tags.IsSelected.Should().BeTrue();
    }

    [Fact]
    public async Task CsvFormat_DoesNotRequireATextFieldSeparator()
    {
        var vm = await CreateViewModel();
        vm.FieldSeparator = "";
        vm.Format = FileFormat.csv;
        vm.Validate();

        vm.HasErrors.Should().BeFalse();

        vm.Format = FileFormat.txt;

        vm.GetErrors(nameof(ExportVM.FieldSeparator)).Should().NotBeEmpty();
    }

    [Fact]
    public async Task ResetCsvColumns_RestoresDefaultsAfterSelectingAll()
    {
        var vm = await CreateViewModel();
        vm.Format = FileFormat.csv;
        vm.CsvColumns.Where(col => col.IsDefault).Select(col => col.Name)
            .Should().Equal("Front content", "Back content", "Deck", "Due date", "State");

        foreach (var column in vm.CsvColumns)
            column.IsSelected = false;
        vm.ConfirmCommand.CanExecute(null).Should().BeFalse();

        vm.SelectAllCsvColumnsCommand.Execute(null);
        vm.CsvColumns.Should().OnlyContain(col => col.IsSelected);
        vm.ConfirmCommand.CanExecute(null).Should().BeTrue();

        foreach (var column in vm.CsvColumns)
            column.IsSelected = false;
        vm.ConfirmCommand.CanExecute(null).Should().BeFalse();

        vm.ResetCsvColumnsCommand.Execute(null);

        vm.CsvColumns.Should().OnlyContain(col => col.IsSelected == col.IsDefault);
        vm.ConfirmCommand.CanExecute(null).Should().BeTrue();
    }

    [Theory]
    [InlineData("Front content")]
    [InlineData("Back content")]
    public async Task RequiredCsvColumn_UpdatesValidationAndNotifiesConfirmation(string columnName)
    {
        var vm = await CreateViewModel();
        vm.Format = FileFormat.csv;
        var column = vm.CsvColumns.Single(option => option.Name == columnName);
        var commandStates = new List<bool>();
        vm.ConfirmCommand.CanExecuteChanged += (_, _) =>
            commandStates.Add(vm.ConfirmCommand.CanExecute(null));

        column.IsSelected = false;

        vm.GetErrors(nameof(ExportVM.CsvColumns)).Should().NotBeEmpty();
        vm.ConfirmCommand.CanExecute(null).Should().BeFalse();

        column.IsSelected = true;

        vm.GetErrors(nameof(ExportVM.CsvColumns)).Should().BeEmpty();
        vm.ConfirmCommand.CanExecute(null).Should().BeTrue();
        commandStates.Should().Equal(false, true);
    }

    [Fact]
    public async Task SwitchingFormats_OnlyRequiresCsvContentColumnsForCsv()
    {
        var vm = await CreateViewModel();
        vm.Format = FileFormat.csv;
        vm.CsvColumns.Single(column => column.Name == "Front content").IsSelected = false;
        vm.ConfirmCommand.CanExecute(null).Should().BeFalse();
        var commandStates = new List<bool>();
        vm.ConfirmCommand.CanExecuteChanged += (_, _) =>
            commandStates.Add(vm.ConfirmCommand.CanExecute(null));

        vm.Format = FileFormat.txt;

        vm.GetErrors(nameof(ExportVM.CsvColumns)).Should().BeEmpty();
        vm.ConfirmCommand.CanExecute(null).Should().BeTrue();

        vm.Format = FileFormat.csv;

        vm.GetErrors(nameof(ExportVM.CsvColumns)).Should().NotBeEmpty();
        vm.ConfirmCommand.CanExecute(null).Should().BeFalse();
        commandStates.Should().Equal(true, false);
    }

    [Fact]
    public async Task InvalidNoteSeparator_IsRejected()
    {
        var vm = await CreateViewModel();
        vm.NoteSep = (NoteSeparator)99;

        vm.GetErrors(nameof(ExportVM.NoteSep)).Should().NotBeEmpty();
        vm.ConfirmCommand.CanExecute(null).Should().BeFalse();

        vm.NoteSep = NoteSeparator.Enter;

        vm.HasErrors.Should().BeFalse();
    }

    [Fact]
    public async Task ExecutingInvalidExport_DoesNotQueryCardsOrClosePopup()
    {
        var query = new Mock<ICardQueryService>(MockBehavior.Strict);
        var serializer = new Mock<INoteSerializer>(MockBehavior.Strict);
        bool closed = false;
        var vm = await CreateViewModel(query.Object, serializer.Object, () => closed = true);
        vm.FieldSeparator = "\n";

        await vm.ConfirmCommand.ExecuteAsync(null);

        query.VerifyNoOtherCalls();
        serializer.VerifyNoOtherCalls();
        closed.Should().BeFalse();
    }

    [Fact]
    public async Task CsvExport_WritesHierarchicalPathsForEveryBranchAndRoot()
    {
        var root = CreateDeck(1, "Languages, \"daily\"");
        var child = CreateDeck(2, "Spanish");
        var grandchild = CreateDeck(3, "Verbs");
        var sibling = CreateDeck(4, "French");
        var otherRoot = CreateDeck(5, "Science");
        var otherChild = CreateDeck(6, "Verbs");
        root.AddChild(child);
        child.AddChild(grandchild);
        root.AddChild(sibling);
        otherRoot.AddChild(otherChild);
        CardEntity[] cards = [
            CreateCard(root), CreateCard(child), CreateCard(grandchild),
            CreateCard(sibling), CreateCard(otherRoot), CreateCard(otherChild)
        ];
        int closed = 0;
        var (vm, query) = await CreateExportViewModel([root, otherRoot], cards, () => closed++);
        vm.Format = FileFormat.csv;

        await vm.ConfirmCommand.ExecuteAsync(null);

        var records = ReadCsv(vm.MyPath);
        records[0].Should().Equal("Front content", "Back content", "Deck", "Due date", "State");
        records.Skip(1).Select(row => row[2]).Should().Equal(
            "Languages, \"daily\"",
            "Languages, \"daily\"/Spanish",
            "Languages, \"daily\"/Spanish/Verbs",
            "Languages, \"daily\"/French",
            "Science",
            "Science/Verbs");
        records.Skip(1).Select(row => row[0]).Should().Equal(cards.Select(card => $"front {card.Id}"));
        records.Skip(1).Select(row => row[1]).Should().Equal(cards.Select(card => $"back {card.Id}"));
        records.Skip(1).Select(row => row[3]).Should().OnlyContain(due => due == "N/A");
        query.Verify(service => service.GetCardsWhere(
            It.Is<Filters>(filters => filters.UserId == 7
                && filters.DeckIds.SequenceEqual(new long[] { 1, 2, 3, 4, 5, 6 })
                && filters.IncludeChildrenDecks),
            CardsOrder.Created, SortingDirection.Ascending), Times.Once);
        query.VerifyNoOtherCalls();
        closed.Should().Be(1);
        exportDirectory.GetFiles().Should().ContainSingle(file => file.FullName == vm.MyPath);
    }

    [Theory]
    [InlineData(FileFormat.txt)]
    [InlineData(FileFormat.csv)]
    public async Task Export_WhenOverwriteIsDeclined_PreservesFileAndKeepsPopupOpen(FileFormat format)
    {
        string path = Path.Combine(exportDirectory.FullName, $"existing.{format}");
        await File.WriteAllTextAsync(path, "Existing export\r\nKeep this: żółw");
        byte[] originalContent = await File.ReadAllBytesAsync(path);
        var query = new Mock<ICardQueryService>(MockBehavior.Strict);
        var serializer = new Mock<INoteSerializer>(MockBehavior.Strict);
        int confirmations = 0;
        int closed = 0;
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        dialogs.Setup(service => service.ShowWarning(It.IsAny<string>(), It.IsAny<string>(), DialogButtons.YesNo))
            .Callback(() => confirmations++)
            .Returns(DialogResult.No);
        var exporter = new ExportService(serializer.Object, query.Object, dialogs.Object,
            Helpers.GetSafetyNet(dialogs.Object), Mock.Of<IUserRepo>(), Mock.Of<ILastSessionService>());
        var vm = new ExportVM(7, exporter, () => closed++, [1], [CreateDeck(1, "Deck")], Mock.Of<ILastSessionService>())
        {
            Format = format,
            MyPath = path
        };

        await vm.ConfirmCommand.ExecuteAsync(null);

        (await File.ReadAllBytesAsync(path)).Should().Equal(originalContent);
        confirmations.Should().Be(1);
        closed.Should().Be(0);
        vm.ConfirmCommand.CanExecute(null).Should().BeTrue();
        query.VerifyNoOtherCalls();
        serializer.VerifyNoOtherCalls();
        exportDirectory.GetFiles().Should().ContainSingle(file => file.FullName == path);
    }

    [Theory]
    [InlineData(FileFormat.txt, true)]
    [InlineData(FileFormat.csv, true)]
    [InlineData(FileFormat.txt, false)]
    [InlineData(FileFormat.csv, false)]
    public async Task Export_WhenDestinationIsNewOrOverwriteIsConfirmed_WritesFileBeforeClosing(
        FileFormat format, bool destinationExists)
    {
        string path = Path.Combine(exportDirectory.FullName, $"export.{format}");
        if (destinationExists)
            await File.WriteAllTextAsync(path, "Existing export that should be replaced");
        var deck = CreateDeck(1, "Deck");
        CardEntity[] cards = [CreateCard(deck)];
        var query = new Mock<ICardQueryService>(MockBehavior.Strict);
        query.Setup(service => service.GetCardsWhere(
            It.IsAny<Filters>(), CardsOrder.Created, SortingDirection.Ascending)).ReturnsAsync(cards);
        var serializer = CreateSerializer(cards);
        int confirmations = 0;
        int closed = 0;
        string? contentWhenClosed = null;
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        dialogs.Setup(service => service.ShowWarning(It.IsAny<string>(), It.IsAny<string>(), DialogButtons.YesNo))
            .Callback(() => confirmations++)
            .Returns(DialogResult.Yes);
        var exporter = new ExportService(serializer.Object, query.Object, dialogs.Object,
            Helpers.GetSafetyNet(dialogs.Object), Mock.Of<IUserRepo>(), Mock.Of<ILastSessionService>());
        var vm = new ExportVM(7, exporter, () =>
        {
            closed++;
            contentWhenClosed = File.Exists(path) ? File.ReadAllText(path) : null;
        }, [1], [deck], Mock.Of<ILastSessionService>())
        {
            Format = format,
            MyPath = path
        };

        await vm.ConfirmCommand.ExecuteAsync(null);

        string exportedContent = await File.ReadAllTextAsync(path);
        if (format == FileFormat.txt)
            exportedContent.Should().Be("front 1 - back 1\n");
        else
        {
            var records = ReadCsv(path);
            records.Should().HaveCount(2);
            records[0].Should().Equal("Front content", "Back content", "Deck", "Due date", "State");
            records[1].Should().Equal("front 1", "back 1", "Deck", "N/A", "New");
        }
        confirmations.Should().Be(destinationExists ? 1 : 0);
        closed.Should().Be(1);
        contentWhenClosed.Should().Be(exportedContent);
        query.Verify(service => service.GetCardsWhere(
            It.Is<Filters>(filters => filters.UserId == 7 && filters.DeckIds.SequenceEqual(new long[] { 1 })),
            CardsOrder.Created, SortingDirection.Ascending), Times.Once);
        query.VerifyNoOtherCalls();
        serializer.Verify(service => service.Serialize(cards), Times.Once);
        serializer.VerifyNoOtherCalls();
        exportDirectory.GetFiles().Should().ContainSingle(file => file.FullName == path);
    }

    [Fact]
    public async Task CsvExport_SelectedSubtreeStartsPathsAtSelectedDeck()
    {
        var ancestor = CreateDeck(1, "Unselected ancestor");
        var selected = CreateDeck(2, "Selected");
        var child = CreateDeck(3, "Child");
        ancestor.AddChild(selected);
        selected.AddChild(child);
        var (vm, query) = await CreateExportViewModel(
            [selected], [CreateCard(selected), CreateCard(child)]);
        vm.Format = FileFormat.csv;

        await vm.ConfirmCommand.ExecuteAsync(null);

        ReadCsv(vm.MyPath).Skip(1).Select(row => row[2])
            .Should().Equal("Selected", "Selected/Child");
        query.Verify(service => service.GetCardsWhere(
            It.Is<Filters>(filters => filters.DeckIds.SequenceEqual(new long[] { 2, 3 })),
            CardsOrder.Created, SortingDirection.Ascending), Times.Once);
        query.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task CsvExport_OverlappingSelectionsKeepAncestorPathsRegardlessOfSelectionOrder(
        bool descendantFirst, bool selectGrandchild)
    {
        var root = CreateDeck(1, "Root");
        var child = CreateDeck(2, "Child");
        var grandchild = CreateDeck(3, "Grandchild");
        var otherRoot = CreateDeck(4, "Other root");
        root.AddChild(child);
        child.AddChild(grandchild);
        var descendant = selectGrandchild ? grandchild : child;
        DeckNode[] selection = descendantFirst
            ? [descendant, root, otherRoot]
            : [root, descendant, otherRoot];
        var (vm, query) = await CreateExportViewModel(selection,
            [CreateCard(root), CreateCard(child), CreateCard(grandchild), CreateCard(otherRoot)]);
        vm.Format = FileFormat.csv;

        await vm.ConfirmCommand.ExecuteAsync(null);

        ReadCsv(vm.MyPath).Skip(1).Select(row => row[2]).Should().Equal(
            "Root", "Root/Child", "Root/Child/Grandchild", "Other root");
        query.Verify(service => service.GetCardsWhere(
            It.Is<Filters>(filters => filters.DeckIds.Count == 4
                && filters.DeckIds.Contains(1) && filters.DeckIds.Contains(2)
                && filters.DeckIds.Contains(3) && filters.DeckIds.Contains(4)),
            CardsOrder.Created, SortingDirection.Ascending), Times.Once);
        query.VerifyNoOtherCalls();
        root.Children.Should().Equal(child);
        child.Children.Should().Equal(grandchild);
    }

    [Fact]
    public async Task CsvExport_EmptyDeckSelectionExportsAllUserCardsWithDeckNameFallback()
    {
        var deck = CreateDeck(1, "Standalone");
        IList<CardEntity> cards = new[] { CreateCard(deck) };
        var query = new Mock<ICardQueryService>(MockBehavior.Strict);
        query.Setup(service => service.GetAllFromUser(7)).ReturnsAsync(cards);
        var serializer = CreateSerializer(cards);
        bool closed = false;
        var exporter = new ExportService(serializer.Object, query.Object, Mock.Of<IDialogService>(),
            Helpers.GetSafetyNet(), Mock.Of<IUserRepo>(), Mock.Of<ILastSessionService>());
        var vm = new ExportVM(7, exporter, () => closed = true, [], [], Mock.Of<ILastSessionService>());
        vm.Format = FileFormat.csv;
        vm.MyPath = Path.Combine(exportDirectory.FullName, "all-cards.csv");

        await vm.ConfirmCommand.ExecuteAsync(null);

        ReadCsv(vm.MyPath)[1].Should().Equal("front 1", "back 1", "Standalone", "N/A", "New");
        query.Verify(service => service.GetAllFromUser(7), Times.Once);
        query.VerifyNoOtherCalls();
        serializer.Verify(service => service.Serialize(cards), Times.Once);
        closed.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CsvExport_OnlyWritesRequiredAndSelectedOptionalColumns(bool includeDeck)
    {
        var root = CreateDeck(1, "Root");
        var child = CreateDeck(2, "Child");
        root.AddChild(child);
        var (vm, _) = await CreateExportViewModel([root], [CreateCard(child)]);
        vm.Format = FileFormat.csv;
        foreach (var column in vm.CsvColumns)
            column.IsSelected = column.Name is "Front content" or "Back content"
                || (includeDeck && column.Name == "Deck");

        await vm.ConfirmCommand.ExecuteAsync(null);

        var records = ReadCsv(vm.MyPath);
        records.Should().HaveCount(2);
        records[0].Should().Equal(includeDeck
            ? ["Front content", "Back content", "Deck"]
            : ["Front content", "Back content"]);
        records[1].Should().Equal(includeDeck
            ? ["front 2", "back 2", "Root/Child"]
            : ["front 2", "back 2"]);
    }

    [Fact]
    public async Task TextExport_SelectedTreeUsesConfiguredSeparatorsWithoutDeckPaths()
    {
        var root = CreateDeck(1, "Root");
        var child = CreateDeck(2, "Child");
        root.AddChild(child);
        var (vm, query) = await CreateExportViewModel(
            [root], [CreateCard(root), CreateCard(child)]);
        vm.FieldSeparator = " | ";
        vm.NoteSep = NoteSeparator.SemiColon;

        await vm.ConfirmCommand.ExecuteAsync(null);

        (await File.ReadAllTextAsync(vm.MyPath)).Should().Be("front 1 | back 1;front 2 | back 2;");
        query.Verify(service => service.GetCardsWhere(
            It.Is<Filters>(filters => filters.UserId == 7
                && filters.DeckIds.SequenceEqual(new long[] { 1, 2 })),
            CardsOrder.Created, SortingDirection.Ascending), Times.Once);
        query.VerifyNoOtherCalls();
    }

    private async Task<(ExportVM VM, Mock<ICardQueryService> Query)> CreateExportViewModel(
        ICollection<DeckNode> deckTree, IList<CardEntity> cards, Action? cancel = null)
    {
        var query = new Mock<ICardQueryService>(MockBehavior.Strict);
        query.Setup(service => service.GetCardsWhere(
            It.IsAny<Filters>(), CardsOrder.Created, SortingDirection.Ascending)).ReturnsAsync(cards);
        var serializer = CreateSerializer(cards);
        var vm = await CreateViewModel(query.Object, serializer.Object, cancel, deckTree, userId: 7);
        vm.MyPath = Path.Combine(exportDirectory.FullName, "export.txt");
        return (vm, query);
    }

    private static Mock<INoteSerializer> CreateSerializer(IEnumerable<CardEntity> cards)
    {
        var serializer = new Mock<INoteSerializer>(MockBehavior.Strict);
        serializer.Setup(service => service.Serialize(cards))
            .Returns(cards.Select(card => (card, card.Note)).ToArray());
        return serializer;
    }

    private static DeckNode CreateDeck(long id, string name)
        => new(new Deck { Id = id, UserId = 7, Name = name }, []);

    private static CardEntity CreateCard(DeckNode deck)
        => new()
        {
            Id = deck.Id,
            UserId = 7,
            DeckId = deck.Id,
            Deck = deck.ToEntity(),
            Note = StandardNote.CreateHashless($"front {deck.Id}", $"back {deck.Id}")
        };

    private static List<string[]> ReadCsv(string path)
    {
        using var reader = new StreamReader(path);
        using var csv = new CsvReader(reader, CultureInfo.InvariantCulture);
        var records = new List<string[]>();
        while (csv.Read())
            records.Add(Enumerable.Range(0, csv.Parser.Count).Select(index => csv.GetField(index)!).ToArray());
        return records;
    }

    private static async Task<ExportVM> CreateViewModel(
        ICardQueryService? cardQuery = null, INoteSerializer? serializer = null, Action? cancel = null,
        IEnumerable<DeckNode>? deckTree = null, long userId = 1)
    {
        var counter = new Mock<ICountingService>();
        counter.Setup(c => c.AllCardsInDecks(It.IsAny<IEnumerable<long>>())).ReturnsAsync(1);

        var dialogs = Mock.Of<IDialogService>();
        var net = Helpers.GetSafetyNet(dialogs);
        var exporter = new ExportService(serializer ?? Mock.Of<INoteSerializer>(),
            cardQuery ?? Mock.Of<ICardQueryService>(), dialogs, net, Mock.Of<IUserRepo>(), Mock.Of<ILastSessionService>());
        var vm = await new ExportVMF(exporter, counter.Object, dialogs, net, Mock.Of<ILastSessionService>())
            .TryCreateAsync(userId, deckTree ?? [CreateDeck(1, "Deck")], cancel ?? (() => { }));

        vm.Should().NotBeNull();
        return vm!;
    }

    public void Dispose() => exportDirectory.Delete(recursive: true);
}