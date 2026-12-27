using System.Globalization;
using CsvHelper;
using FlashMemo.Model.Domain;
using FlashMemo.Model.Persistence;
using FlashMemo.Repositories;
using FlashMemo.Services;
using FlashMemo.ViewModel.Wrappers;
using FluentAssertions;
using Moq;

namespace FlashMemo.Tests.ServiceTests;

public class ExportServiceTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("FlashMemo-ExportServiceTests-");

    [Theory]
    [InlineData('\t')]
    [InlineData('\n')]
    [InlineData(' ')]
    [InlineData(';')]
    public async Task TryExportTxtAsync_UsesSerializedNotesAndRequestedSeparators(char noteSeparator)
    {
        CardEntity[] cards = [new(), new()];
        var serializer = new Mock<INoteSerializer>(MockBehavior.Strict);
        serializer.Setup(service => service.Serialize(cards)).Returns(new (CardEntity, Note)[]
        {
            (cards[0], StandardNote.CreateHashless("żółw", "turtle")),
            (cards[1], StandardNote.CreateHashless("", "empty-front"))
        });
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        var service = Helpers.CreateExportService(serializer.Object, cards, dialogs.Object);
        string path = Path.Combine(directory.FullName, "export.txt");

        (await service.TryExportTxtAsync(path, 7, [], "|", noteSeparator)).Should().Be(2);

        string content = await File.ReadAllTextAsync(path);
        content.Should().Be($"żółw|turtle{noteSeparator}|empty-front{noteSeparator}");
        serializer.Verify(s => s.Serialize(cards), Times.Once);
        serializer.VerifyNoOtherCalls();
        dialogs.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task TryExportCsvAsync_MapsSelectedMetadataAndEscapesSerializedContent()
    {
        var card = new CardEntity
        {
            DeckId = 2,
            Deck = new Deck { Id = 2, Name = "Child" },
            Tags = [new Tag { Name = "first" }, new Tag { Name = "second" }],
            Interval = TimeSpan.FromDays(12),
            Due = new DateTime(2026, 10, 25),
            Created = new DateTime(2026, 9, 1),
            IsSuspended = true
        };
        CardEntity[] cards = [card];
        var serializer = new Mock<INoteSerializer>(MockBehavior.Strict);
        serializer.Setup(service => service.Serialize(cards)).Returns(new (CardEntity, Note)[]
        {
            (card, StandardNote.CreateHashless("Quoted \"front\", żółw\nnext line", "back"))
        });
        var service = Helpers.CreateExportService(serializer.Object, cards);
        string path = Path.Combine(directory.FullName, "export.csv");

        var count = await service.TryExportCsvAsync(path, 7, [1, 2], CreateDeckTree(card.Deck),
        [
            new("Front", dto => dto.FrontContent), new("Deck", dto => dto.Deck),
            new("Tags", dto => dto.Tags), new("Interval", dto => dto.IntervalDays),
            new("Due", dto => dto.DueDate), new("Suspended", dto => dto.IsSuspended),
            new("Last reviewed", dto => dto.LastReviewedDate)
        ]);

        count.Should().Be(1);
        using var reader = new CsvReader(new StreamReader(path), CultureInfo.InvariantCulture);
        reader.Read().Should().BeTrue();
        reader.ReadHeader();
        reader.HeaderRecord.Should().Equal("Front", "Deck", "Tags", "Interval", "Due", "Suspended", "Last reviewed");
        reader.Read().Should().BeTrue();
        reader.GetField("Front").Should().Be("Quoted \"front\", żółw\nnext line");
        reader.GetField("Deck").Should().Be("Root/Child");
        reader.GetField("Tags").Should().Be("first,second");
        reader.GetField("Interval").Should().Be("12");
        DateTime.ParseExact(reader.GetField("Due")!, "dd/MM/yyyy", CultureInfo.InvariantCulture)
            .Should().Be(new DateTime(2026, 10, 25));
        reader.GetField("Suspended").Should().Be("True");
        reader.GetField("Last reviewed").Should().Be("N/A");
        reader.Read().Should().BeFalse();
        serializer.Verify(s => s.Serialize(cards), Times.Once);
        serializer.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TryExportCsvAsync_MapsAllColumnsIncludingNullableMetadata(bool hasReviewHistory)
    {
        var card = new CardEntity
        {
            DeckId = 2,
            Deck = new Deck { Id = 2, Name = "Child" },
            Note = StandardNote.CreateHashless("front", "back"),
            Tags = [new Tag { Name = "żółw" }, new Tag { Name = "tag, with comma" }],
            Interval = TimeSpan.FromMinutes(12),
            State = CardState.Learning,
            IsSuspended = true,
            IsBuried = false,
            LearningStage = hasReviewHistory ? LearningStage.II : null,
            Created = new DateTime(2026, 9, 1),
            Due = hasReviewHistory ? new DateTime(2026, 10, 29) : null,
            LastModified = hasReviewHistory ? new DateTime(2026, 10, 26) : null,
            LastReviewed = hasReviewHistory ? new DateTime(2026, 10, 25) : null
        };
        CardEntity[] cards = [card];
        var serializer = new Mock<INoteSerializer>(MockBehavior.Strict);
        serializer.Setup(service => service.Serialize(cards)).Returns(new[] { (card, card.Note) });
        CsvExportColumn[] columns =
        [
            new("Front", dto => dto.FrontContent), new("Back", dto => dto.BackContent),
            new("Deck", dto => dto.Deck), new("Due", dto => dto.DueDate),
            new("Tags", dto => dto.Tags), new("Interval", dto => dto.IntervalDays),
            new("State", dto => dto.State), new("Suspended", dto => dto.IsSuspended),
            new("Buried", dto => dto.IsBuried), new("Stage", dto => dto.LearningStage),
            new("Created", dto => dto.CreatedDate), new("Modified", dto => dto.LastModifiedDate),
            new("Reviewed", dto => dto.LastReviewedDate)
        ];

        var service = Helpers.CreateExportService(serializer.Object, cards);
        string path = Path.Combine(directory.FullName, "export.csv");
        (await service.TryExportCsvAsync(path, 7, [1, 2], CreateDeckTree(card.Deck), columns)).Should().Be(1);

        using var reader = new CsvReader(new StreamReader(path), CultureInfo.InvariantCulture);
        reader.Read().Should().BeTrue();
        reader.ReadHeader();
        reader.HeaderRecord.Should().Equal(columns.Select(column => column.Name));
        reader.Read().Should().BeTrue();
        reader.GetField("Front").Should().Be("front");
        reader.GetField("Back").Should().Be("back");
        reader.GetField("Deck").Should().Be("Root/Child");
        reader.GetField("Tags").Should().Be("żółw,tag, with comma");
        reader.GetField("Interval").Should().Be("N/A (learning)");
        reader.GetField("State").Should().Be("Learning");
        reader.GetField("Suspended").Should().Be("True");
        reader.GetField("Buried").Should().Be("False");
        reader.GetField("Stage").Should().Be(hasReviewHistory ? "II" : "N/A");
        DateTime.ParseExact(reader.GetField("Created")!, "dd/MM/yyyy", CultureInfo.InvariantCulture)
            .Should().Be(new DateTime(2026, 9, 1));
        foreach (var (column, expected) in new[]
                 { ("Due", card.Due), ("Modified", card.LastModified), ("Reviewed", card.LastReviewed) })
        {
            if (expected is DateTime date)
                DateTime.ParseExact(reader.GetField(column)!, "dd/MM/yyyy", CultureInfo.InvariantCulture).Should().Be(date);
            else
                reader.GetField(column).Should().Be("N/A");
        }
        reader.Read().Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TryExportTxtAsync_WritesCompleteContentAndLeavesNoTemporaryFile(bool destinationExists)
    {
        string path = Path.Combine(directory.FullName, "export.txt");
        if (destinationExists)
            await File.WriteAllTextAsync(path, "previous export");
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        dialogs.Setup(service => service.ShowWarning(It.IsAny<string>(), "Overwrite?", DialogButtons.YesNo))
            .Returns(DialogResult.Yes);
        var service = CreateTextExporter("żółw\ncomplete export", dialogs.Object);

        (await service.TryExportTxtAsync(path, 7, [], " - ", ';')).Should().Be(1);

        (await File.ReadAllTextAsync(path)).Should().Be("żółw\ncomplete export - answer;");
        directory.GetFiles().Should().ContainSingle(file => file.FullName == path);
    }

    [Theory]
    [InlineData("line one\rline two", "answer", '\n')]
    [InlineData("front", "one;two", ';')]
    [InlineData("part::front", "answer", ';')]
    [InlineData("front", "part::answer", ';')]
    [InlineData("topic:", "answer", ';')]
    public async Task TryExportTxtAsync_WhenSeparatorsConflict_YesWritesAllCardsAfterOneWarning(
        string front, string back, char noteSeparator)
    {
        string path = Path.Combine(directory.FullName, "export.txt");
        const string fieldSeparator = "::";
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        dialogs.Setup(service => service.ShowWarning(It.IsAny<string>(), ".txt separator conflict", DialogButtons.YesNo))
            .Returns(DialogResult.Yes);
        CardEntity[] cards =
        [
            new() { Note = StandardNote.CreateHashless(front, back) },
            new() { Note = StandardNote.CreateHashless(front, back) }
        ];
        var serializer = new Mock<INoteSerializer>(MockBehavior.Strict);
        serializer.Setup(service => service.Serialize(cards)).Returns(cards.Select(card => (card, card.Note)).ToArray());
        var service = Helpers.CreateExportService(serializer.Object, cards, dialogs.Object);

        (await service.TryExportTxtAsync(path, 7, [], fieldSeparator, noteSeparator)).Should().Be(2);

        string record = front + fieldSeparator + back + noteSeparator;
        (await File.ReadAllTextAsync(path)).Should().Be(record + record);
        dialogs.Verify(service => service.ShowWarning(It.IsAny<string>(), ".txt separator conflict", DialogButtons.YesNo), Times.Once);
        dialogs.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TryExportTxtAsync_WhenSeparatorsConflict_NoLeavesDestinationUntouched(bool destinationExists)
    {
        string path = Path.Combine(directory.FullName, "export.txt");
        if (destinationExists)
            await File.WriteAllTextAsync(path, "previous export");

        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        dialogs.Setup(service => service.ShowWarning(It.IsAny<string>(), "Overwrite?", DialogButtons.YesNo))
            .Returns(DialogResult.Yes);
        dialogs.Setup(service => service.ShowWarning(It.IsAny<string>(), ".txt separator conflict", DialogButtons.YesNo))
            .Returns(DialogResult.No);
        var service = CreateTextExporter("front\nsecond line", dialogs.Object);

        (await service.TryExportTxtAsync(path, 7, [], " - ", '\n')).Should().BeNull();

        dialogs.Verify(service => service.ShowWarning(It.IsAny<string>(), ".txt separator conflict", DialogButtons.YesNo), Times.Once);
        if (destinationExists)
        {
            (await File.ReadAllTextAsync(path)).Should().Be("previous export");
            directory.GetFiles().Should().ContainSingle(file => file.FullName == path);
        }
        else
            directory.GetFiles().Should().BeEmpty();
    }

    [Fact]
    public async Task TryExportTxtAsync_LockedDestinationCanBeCanceledAndPreservesOriginal()
    {
        string path = Path.Combine(directory.FullName, "export.txt");
        await File.WriteAllTextAsync(path, "original content");
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        dialogs.Setup(service => service.ShowWarning(It.IsAny<string>(), "Overwrite?", DialogButtons.YesNo))
            .Returns(DialogResult.Yes);
        dialogs.Setup(service => service.ShowError(It.IsAny<string>(), "Error", DialogButtons.RetryCancel))
            .Returns(DialogResult.Cancel);
        var service = CreateTextExporter("replacement", dialogs.Object);
        using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            (await service.TryExportTxtAsync(path, 7, [], " - ", '\n')).Should().BeNull();

            directory.GetFiles().Should().ContainSingle(file => file.FullName == path);
        }
        (await File.ReadAllTextAsync(path)).Should().Be("original content");
        dialogs.Verify(service => service.ShowError(It.IsAny<string>(), "Error", DialogButtons.RetryCancel), Times.Once);

        (await service.TryExportTxtAsync(path, 7, [], " - ", '\n')).Should().Be(1);

        (await File.ReadAllTextAsync(path)).Should().Be("replacement - answer\n");
        directory.GetFiles().Should().ContainSingle(file => file.FullName == path);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MissingExportDirectory_ShowsInvalidPathBeforeLoadingCards(bool csv)
    {
        string missingDirectory = Path.Combine(directory.FullName, "missing");
        string path = Path.Combine(missingDirectory, csv ? "export.csv" : "export.txt");
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        var query = new Mock<ICardQueryService>(MockBehavior.Strict);
        var serializer = new Mock<INoteSerializer>(MockBehavior.Strict);
        dialogs.Setup(service => service.ShowInvalidPath());
        var service = new ExportService(serializer.Object, query.Object, dialogs.Object,
            Helpers.GetSafetyNet(dialogs.Object), Mock.Of<IUserRepo>(), Mock.Of<ILastSessionService>());

        int? count = csv
            ? await service.TryExportCsvAsync(path, 7, [], [], [])
            : await service.TryExportTxtAsync(path, 7, [], " - ", '\n');

        count.Should().BeNull();
        query.VerifyNoOtherCalls();
        serializer.VerifyNoOtherCalls();
        dialogs.Verify(service => service.ShowInvalidPath(), Times.Once);
        dialogs.VerifyNoOtherCalls();
        directory.GetFileSystemInfos().Should().BeEmpty();
    }

    [Fact]
    public async Task TryExportTxtAsync_NoCardsReturnsZeroWithoutCreatingOutput()
    {
        string path = Path.Combine(directory.FullName, "export.txt");
        var serializer = new Mock<INoteSerializer>(MockBehavior.Strict);
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        dialogs.Setup(service => service.ShowNoCardsFoundToExport());
        var service = Helpers.CreateExportService(serializer.Object, [], dialogs.Object);

        (await service.TryExportTxtAsync(path, 7, [], " - ", '\n')).Should().Be(0);

        dialogs.Verify(service => service.ShowNoCardsFoundToExport(), Times.Once);
        serializer.VerifyNoOtherCalls();
        directory.GetFileSystemInfos().Should().BeEmpty();
    }

    private static DeckNode[] CreateDeckTree(Deck child)
        => [new DeckNode(new Deck { Id = 1, Name = "Root" }, [new DeckNode(child, [])])];

    private static ExportService CreateTextExporter(string front, IDialogService dialogs)
    {
        CardEntity[] cards = [new() { Note = StandardNote.CreateHashless(front, "answer") }];
        var serializer = new Mock<INoteSerializer>(MockBehavior.Strict);
        serializer.Setup(service => service.Serialize(cards)).Returns(new[] { (cards[0], cards[0].Note) });
        return Helpers.CreateExportService(serializer.Object, cards, dialogs);
    }

    public void Dispose() => directory.Delete(recursive: true);
}