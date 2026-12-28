using System.Globalization;
using System.Text;
using System.Windows.Controls;
using System.Windows.Documents;
using CsvHelper;
using FlashMemo.Helpers;
using FlashMemo.Model.Domain;
using FlashMemo.Model.Persistence;
using FlashMemo.Services;
using FlashMemo.Tests.Fakes.Model;
using FlashMemo.ViewModel.Bases;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace FlashMemo.Tests.ServiceTests;

public sealed class ImportServiceTests : IDisposable
{
    private readonly FakeDbFactory factory = new();
    private readonly DirectoryInfo importDirectory = Directory.CreateTempSubdirectory("FlashMemo-ImportTests-");

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("N/A")]
    [InlineData("New")]
    public Task MissingOrNewState_IgnoresOtherSchedulingFieldsAndPreservesMetadata(string? state)
        => Helpers.RunOnSta(async () =>
    {
        var columns = new List<(string, string)>
        {
            ("Due date", "29/11/2026"), ("Interval days", "12"), ("Learning stage", "II"),
            ("Suspended?", "True"), ("Buried?", "True"), ("Created date", "01/09/2026"),
            ("Last modified", "01/10/2026"), ("Last reviewed", "25/11/2026")
        };
        if (state is not null)
            columns.Add(("State", state));

        var card = await Import(columns.ToArray());

        card.State.Should().Be(CardState.New);
        card.LearningStage.Should().BeNull();
        card.Due.Should().BeNull();
        card.Interval.Should().Be(TimeSpan.Zero);
        card.IsSuspended.Should().BeTrue();
        card.IsBuried.Should().BeTrue();
        card.Created.Should().Be(new DateTime(2026, 9, 1));
        card.LastModified.Should().Be(new DateTime(2026, 10, 1));
        card.LastReviewed.Should().Be(new DateTime(2026, 11, 25));
        XamlSerializer.GetPlainText(((StandardNote)card.Note).FrontContent).Should().Be("front");
        XamlSerializer.GetPlainText(((StandardNote)card.Note).BackContent).Should().Be("back");
    });

    [Theory]
    [InlineData("", LearningStage.I, 7)]
    [InlineData("I", LearningStage.I, 7)]
    [InlineData("II", LearningStage.II, 13)]
    [InlineData("III", LearningStage.III, 29)]
    public Task Learning_WithLegacyPositiveInterval_UsesTargetDeckStageInterval(string stage, LearningStage expectedStage, int minutes)
        => Helpers.RunOnSta(async () =>
    {
        var card = await Import(("State", "Learning"), ("Learning stage", stage),
            ("Interval days", "12"), ("Due date", "29/11/2026"));

        card.State.Should().Be(CardState.Learning);
        card.LearningStage.Should().Be(expectedStage);
        card.Interval.Should().Be(TimeSpan.FromMinutes(minutes));
        card.Due.Should().Be(new DateTime(2026, 11, 29));
    });

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0")]
    public Task Learning_WithoutPositiveInterval_UsesTargetDeckStageInterval(string? interval)
        => Helpers.RunOnSta(async () =>
    {
        var columns = new List<(string, string)>
        {
            ("State", "Learning"), ("Learning stage", "II"), ("Due date", "29/11/2026")
        };
        if (interval is not null)
            columns.Add(("Interval days", interval));

        var card = await Import(columns.ToArray());

        card.State.Should().Be(CardState.Learning);
        card.LearningStage.Should().Be(LearningStage.II);
        card.Interval.Should().Be(TimeSpan.FromMinutes(13));
        card.Due.Should().Be(new DateTime(2026, 11, 29));
    });

    [Theory]
    [InlineData(LearningStage.II, LearningStage.II, 13)]
    [InlineData(null, LearningStage.I, 7)]
    public Task Learning_CsvRoundTrip_UsesTargetDeckStageInterval(LearningStage? stage, LearningStage expectedStage, int minutes)
        => Helpers.RunOnSta(async () =>
    {
        var deck = await CreateImportDeck();
        var serializer = new XamlNoteSerializer();
        var source = CardEntity.CreateNew(serializer.Deserialize("front", "back"), deck, []);
        source.Deck = deck;
        source.State = CardState.Learning;
        source.LearningStage = stage;
        source.Interval = TimeSpan.FromMinutes(45);
        source.Due = new DateTime(2026, 11, 29);
        CsvExportColumn[] columns =
        [
            new("Front content", dto => dto.FrontContent), new("Back content", dto => dto.BackContent),
            new("State", dto => dto.State), new("Learning stage", dto => dto.LearningStage),
            new("Interval days", dto => dto.IntervalDays), new("Due date", dto => dto.DueDate)
        ];
        string path = Path.Combine(importDirectory.FullName, "cards.csv");
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        var exporter = Helpers.CreateExportService(serializer, [source], dialogs.Object);
        (await exporter.TryExportCsvAsync(path, deck.UserId, [], [], columns)).Should().Be(1);
        var service = Helpers.CreateImportService(factory, dialogs.Object, serializer);

        (await service.TryImportCsvAsync(path, deck)).Should().Be(new ImportResult(1, 1));

        await using var db = factory.CreateDbContext();
        var imported = await db.Cards.SingleAsync();
        imported.State.Should().Be(source.State);
        imported.LearningStage.Should().Be(expectedStage);
        imported.Interval.Should().Be(TimeSpan.FromMinutes(minutes));
        imported.Due.Should().Be(source.Due);
    });

    [Theory]
    [InlineData(12)]
    [InlineData(3650)]
    public Task Review_PreservesPositiveIntervalAndDueDateAndIgnoresLearningStage(int days)
        => Helpers.RunOnSta(async () =>
    {
        var card = await Import(("State", "Review"), ("Learning stage", "II"),
            ("Interval days", days.ToString(CultureInfo.InvariantCulture)), ("Due date", "25/11/2026"));

        card.State.Should().Be(CardState.Review);
        card.LearningStage.Should().BeNull();
        card.Interval.Should().Be(TimeSpan.FromDays(days));
        card.Due.Should().Be(new DateTime(2026, 11, 25));
    });

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0")]
    public Task Review_WithoutPositiveInterval_UsesTargetDeckGraduationInterval(string? interval)
        => Helpers.RunOnSta(async () =>
    {
        var columns = new List<(string, string)> { ("State", "Review") };
        if (interval is not null)
            columns.Add(("Interval days", interval));

        var card = await Import(columns.ToArray());

        card.State.Should().Be(CardState.Review);
        card.LearningStage.Should().BeNull();
        card.Interval.Should().Be(TimeSpan.FromDays(4));
    });

    [Theory]
    [InlineData("Review", "-1")]
    [InlineData("Review", "3651")]
    [InlineData("Review", "10000000")]
    [InlineData("Review", "2147483647")]
    [InlineData("Learning", "-2")]
    [InlineData("New", "3651")]
    public async Task Csv_WithOutOfRangeInterval_ShowsOkAndDoesNotOpenDatabase(string state, string interval)
    {
        string path = Path.Combine(importDirectory.FullName, "cards.csv");
        await File.WriteAllTextAsync(path, "Front content,Back content,State,Interval days\r\n"
            + $"first,back,Review,12\r\nsecond,back,{state},{interval}\r\n");
        var dbFactory = new Mock<IDbContextFactory<AppDbContext>>(MockBehavior.Strict);
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        const string message = "The CSV has an invalid value in the 'Interval days' column. Intervals must be between 0 and 3650 days.";
        dialogs.Setup(dialog => dialog.ShowError(message, "Error", DialogButtons.OK)).Returns(DialogResult.OK);
        var service = Helpers.CreateImportService(dbFactory.Object, dialogs.Object);

        (await service.TryImportCsvAsync(path, new Deck())).Should().BeNull();

        dialogs.Verify(dialog => dialog.ShowError(message, "Error", DialogButtons.OK), Times.Once);
        dialogs.VerifyNoOtherCalls();
        dbFactory.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("Learning", CardState.Learning)]
    [InlineData("Review", CardState.Review)]
    public Task NonNewState_WithoutSchedulingColumns_IsDueNowAndCanBeReviewed(string state, CardState expectedState)
        => Helpers.RunOnSta(async () =>
    {
        var before = DateTime.Now;

        var card = await Import(("State", state));

        card.State.Should().Be(expectedState);
        card.Interval.Should().BeGreaterThan(TimeSpan.Zero);
        card.Due.Should().BeOnOrAfter(before).And.BeOnOrBefore(DateTime.Now);

        var reviewCard = Helpers.GetMapper().Map<Card>(card);
        var schedule = new ScheduleInfo(TimeSpan.FromDays(1), CardState.Review, null);
        Card.ValidateScheduling(reviewCard).Should().BeNull();
        reviewCard.Review(schedule).Should().BeTrue();
    });

    [Fact]
    public Task ContentOnly_UsesNewCardDefaults() => Helpers.RunOnSta(async () =>
    {
        var card = await Import();

        card.State.Should().Be(CardState.New);
        card.LearningStage.Should().BeNull();
        card.Due.Should().BeNull();
        card.Interval.Should().Be(TimeSpan.Zero);
    });

    [Fact]
    public async Task Csv_BuriedCardUnburiesAfterItsImportDay()
    {
        var started = DateTime.Now;
        var card = await Import(("Buried?", "True"));
        card.IsBuried.Should().BeTrue();
        card.BuriedDate.Should().NotBeNull();
        card.BuriedDate!.Value.Should().BeOnOrAfter(started).And.BeOnOrBefore(DateTime.Now);

        await using var db = factory.CreateDbContext();
        var cardService = new CardService(factory, Helpers.GetMapper(), NullLogger<CardService>.Instance);

        // Exercise both dates without waiting for a day change.
        var today = DateTime.Today;
        await db.Cards.ExecuteUpdateAsync(update => update.SetProperty(card => card.BuriedDate, today));
        await cardService.UnburyIfNextDay();
        (await db.Cards.AsNoTracking().SingleAsync()).IsBuried.Should().BeTrue();

        var yesterday = today.AddDays(-1);
        await db.Cards.ExecuteUpdateAsync(update => update.SetProperty(card => card.BuriedDate, yesterday));
        await cardService.UnburyIfNextDay();

        var unburied = await db.Cards.AsNoTracking().SingleAsync();
        unburied.IsBuried.Should().BeFalse();
        unburied.BuriedDate.Should().BeNull();
    }

    [Theory]
    [InlineData(FileFormat.csv, false)]
    [InlineData(FileFormat.txt, false)]
    [InlineData(FileFormat.csv, true)]
    [InlineData(FileFormat.txt, true)]
    public Task Import_PersistsLoadableXamlAndHashForDuplicateLookup(FileFormat format, bool hasBom)
        => Helpers.RunOnSta(async () =>
    {
        const string front = "  Żółw 🐢, \"quoted\" & <Bold>literal</Bold>\r\nsecond line\n\nlast line  ";
        const string back = "<FlowDocument xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"><Paragraph>literal XAML</Paragraph></FlowDocument>\n日本語\tanswer";

        var card = await ImportFile(format, front, back, new UTF8Encoding(hasBom));

        var note = card.Note.Should().BeOfType<StandardNote>().Subject;
        AssertLoadableContent(note.FrontContent, front);
        AssertLoadableContent(note.BackContent, back);

        var serializer = new XamlNoteSerializer();
        var frontEditor = new RichTextBox(XamlSerializer.FromXaml(note.FrontContent));
        var backEditor = new RichTextBox(XamlSerializer.FromXaml(note.BackContent));
        var candidate = StandardNote.CreateHashless(
            XamlSerializer.ToXaml(frontEditor.Document), XamlSerializer.ToXaml(backEditor.Document));
        var net = Helpers.GetSafetyNet();
        var hasher = new NoteHasher(serializer, net, factory, NullLogger<NoteHasher>.Instance);
        hasher.TryRegenerate(candidate).Should().BeTrue();
        note.HashedContent.Should().HaveCount(32).And.Equal(candidate.HashedContent!);

        var query = new CardQueryService(factory, null!, null!, net);
        (await query.TryHasDuplicates(candidate, card.UserId)).Should().BeTrue();
    });

    [Theory]
    [InlineData(FileFormat.csv, 65001, false)]
    [InlineData(FileFormat.txt, 65001, false)]
    [InlineData(FileFormat.csv, 65001, true)]
    [InlineData(FileFormat.txt, 65001, true)]
    [InlineData(FileFormat.csv, 1200, true)]
    [InlineData(FileFormat.txt, 1200, true)]
    [InlineData(FileFormat.csv, 1201, true)]
    [InlineData(FileFormat.txt, 1201, true)]
    [InlineData(FileFormat.csv, 12000, true)]
    [InlineData(FileFormat.txt, 12000, true)]
    [InlineData(FileFormat.csv, 12001, true)]
    [InlineData(FileFormat.txt, 12001, true)]
    public async Task Import_WhenInputIsNotUtf8_ShowsOkAndDoesNotOpenDatabase(FileFormat format, int codePage, bool hasBom)
    {
        string path = Path.Combine(importDirectory.FullName, $"cards.{format}");
        string content = format == FileFormat.csv
            ? "Front content,Back content,Tags\r\nfirst,back,study\r\nsecond,café,study\r\n"
            : "first - back;second - café";
        var encoding = Encoding.GetEncoding(codePage);
        // Use Latin-1 bytes for the malformed UTF-8 cases, including after a UTF-8 BOM.
        var contentEncoding = codePage == Encoding.UTF8.CodePage ? Encoding.Latin1 : encoding;
        byte[] preamble = hasBom ? encoding.GetPreamble() : [];
        await File.WriteAllBytesAsync(path, [..preamble, ..contentEncoding.GetBytes(content)]);

        var dbFactory = new Mock<IDbContextFactory<AppDbContext>>(MockBehavior.Strict);
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        const string message = "Invalid encoding. Please save the file as UTF-8 and try again.";
        dialogs.Setup(dialog => dialog.ShowError(message, "Error", DialogButtons.OK)).Returns(DialogResult.OK);
        var session = new Mock<ILastSessionService>();
        var service = Helpers.CreateImportService(dbFactory.Object, dialogs.Object, lastSession: session.Object);

        var result = format == FileFormat.csv
            ? await service.TryImportCsvAsync(path, new Deck())
            : await service.TryImportTxtAsync(path, " - ", NoteSeparator.SemiColon, new Deck());

        result.Should().BeNull();
        session.Verify(cache => cache.UpdateLastImport(path), Times.Once);
        dialogs.Verify(dialog => dialog.ShowError(message, "Error", DialogButtons.OK), Times.Once);
        dialogs.VerifyNoOtherCalls();
        dbFactory.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("Front content,Tags\r\nfront,first-tag\r\n")]
    [InlineData("Front content,Back content\r\nfront\r\n")]
    [InlineData("Front content,Back content\r\nfront,invalid\"quote\r\n")]
    [InlineData("Front content,Back content,Tags,Due date\r\nfront,back,first-tag,29/11/2026\r\nother,back,second-tag,31/02/2026\r\n")]
    public async Task Csv_WithInvalidContent_CanCancelWithoutSavingAnyRows(string content)
    {
        string path = Path.Combine(importDirectory.FullName, "cards.csv");
        await File.WriteAllTextAsync(path, content);

        await AssertCsvImportCanceled(path);
    }

    [Fact]
    public async Task Csv_WhenSecondNoteCannotBeConverted_ShowsOkAndDoesNotSave()
    {
        var deck = await CreateImportDeck();
        string path = Path.Combine(importDirectory.FullName, "cards.csv");
        await File.WriteAllTextAsync(path, "Front content,Back content,Tags\r\n"
            + "first,back,first-tag\r\nsecond,invalid\u0001,second-tag\r\n");
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        const string message = "Something went wrong while trying to convert CSV rows into cards and tags.";
        dialogs.Setup(dialog => dialog.ShowError(message, "Error", DialogButtons.OK)).Returns(DialogResult.OK);
        var service = Helpers.CreateImportService(factory, dialogs.Object);

        (await service.TryImportCsvAsync(path, deck)).Should().BeNull();

        dialogs.Verify(dialog => dialog.ShowError(message, "Error", DialogButtons.OK), Times.Once);
        dialogs.VerifyNoOtherCalls();
        await using var db = factory.CreateDbContext();
        (await db.Cards.AnyAsync()).Should().BeFalse();
        (await db.Set<Note>().AnyAsync()).Should().BeFalse();
        (await db.Tags.AnyAsync()).Should().BeFalse();
    }

    [Theory]
    [InlineData("99", "", "State")]
    [InlineData("unknown", "", "State")]
    [InlineData("Learning", "99", "Learning stage")]
    [InlineData("Learning", "unknown", "Learning stage")]
    [InlineData("Review", "99", "Learning stage")]
    public async Task Csv_WithInvalidStateOrStage_ShowsOkAndRejectsTheFile(string state, string stage, string column)
    {
        string path = Path.Combine(importDirectory.FullName, "cards.csv");
        await File.WriteAllTextAsync(path, "Front content,Back content,State,Learning stage\r\n"
            + $"first,back,Learning,I\r\nsecond,back,{state},{stage}\r\n");
        var dbFactory = new Mock<IDbContextFactory<AppDbContext>>(MockBehavior.Strict);
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        string message = $"The CSV has an invalid value in the '{column}' column.";
        dialogs.Setup(dialog => dialog.ShowError(message, "Error", DialogButtons.OK)).Returns(DialogResult.OK);
        var service = Helpers.CreateImportService(dbFactory.Object, dialogs.Object);

        (await service.TryImportCsvAsync(path, new Deck())).Should().BeNull();

        dialogs.Verify(dialog => dialog.ShowError(message, "Error", DialogButtons.OK), Times.Once);
        dialogs.VerifyNoOtherCalls();
        dbFactory.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(NoteSeparator.Enter, "\n", " - ")]
    [InlineData(NoteSeparator.Enter, "\r\n", " - ")]
    [InlineData(NoteSeparator.SemiColon, ";", " - ")]
    [InlineData(NoteSeparator.Tab, "\t", " - ")]
    [InlineData(NoteSeparator.Space, " ", "::")]
    public async Task Txt_WithTrailingNoteSeparator_ImportsAllCards(
        NoteSeparator noteSeparator, string delimiter, string fieldSeparator)
    {
        var deck = await CreateImportDeck();
        string path = Path.Combine(importDirectory.FullName, "cards.txt");
        await File.WriteAllTextAsync(path, $"first{fieldSeparator}back1{delimiter}second{fieldSeparator}back2{delimiter}");
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        var service = Helpers.CreateImportService(factory, dialogs.Object);

        (await service.TryImportTxtAsync(path, fieldSeparator, noteSeparator, deck)).Should().Be(new ImportResult(2, 2));

        await using var db = factory.CreateDbContext();
        (await db.Cards.CountAsync(card => card.DeckId == deck.Id)).Should().Be(2);
        dialogs.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(false, "second")]
    [InlineData(false, "second - back - extra")]
    [InlineData(true, "second - invalid\u0001")]
    public async Task Txt_WithInvalidSecondNote_ShowsOkAndDoesNotSave(bool serializationFailure, string second)
    {
        string path = Path.Combine(importDirectory.FullName, "cards.txt");
        await File.WriteAllTextAsync(path, $"first - back;{second}");
        var dbFactory = new Mock<IDbContextFactory<AppDbContext>>(MockBehavior.Strict);
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        string message = serializationFailure
            ? "Something went wrong while trying to convert the text file into cards"
            : "content at given path has invalid format. Make sure it matches the separators given.";
        dialogs.Setup(dialog => dialog.ShowError(message, "Error", DialogButtons.OK)).Returns(DialogResult.OK);
        var service = Helpers.CreateImportService(dbFactory.Object, dialogs.Object);

        (await service.TryImportTxtAsync(path, " - ", NoteSeparator.SemiColon, new Deck())).Should().BeNull();

        dialogs.Verify(dialog => dialog.ShowError(message, "Error", DialogButtons.OK), Times.Once);
        dialogs.VerifyNoOtherCalls();
        dbFactory.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Txt_WhenFileIsLocked_CanCancelOrRetryTheRead(bool retry)
    {
        var deck = await CreateImportDeck();
        string path = Path.Combine(importDirectory.FullName, "cards.txt");
        await File.WriteAllTextAsync(path, "front - back");
        using var lockedFile = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None);
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        const string message = "Something went wrong while trying to read the file at given path";
        dialogs.SetupSequence(dialog => dialog.ShowError(message, "Error", DialogButtons.RetryCancel))
            .Returns(() =>
            {
                if (!retry)
                    return DialogResult.Cancel;

                lockedFile.Dispose();
                return DialogResult.Retry;
            })
            .Returns(DialogResult.Cancel);
        var service = Helpers.CreateImportService(factory, dialogs.Object);

        var result = await service.TryImportTxtAsync(path, " - ", NoteSeparator.Enter, deck);

        result.Should().Be(retry ? new ImportResult(1, 1) : (ImportResult?)null);
        dialogs.Verify(dialog => dialog.ShowError(message, "Error", DialogButtons.RetryCancel), Times.Once);
        dialogs.VerifyNoOtherCalls();
        await using var db = factory.CreateDbContext();
        (await db.Cards.CountAsync()).Should().Be(retry ? 1 : 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Txt_WhenSaveFails_CanCancelOrRetrySavingThePreparedCards(bool retry)
    {
        var deck = await CreateImportDeck();
        string path = Path.Combine(importDirectory.FullName, "cards.txt");
        await File.WriteAllTextAsync(path, "first - back one;second - back two");
        await using var db = factory.CreateDbContext();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER RejectImportedCards BEFORE INSERT ON Cards
            BEGIN
                SELECT RAISE(ABORT, 'Card save rejected by regression test');
            END;
            """);
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        dialogs.SetupSequence(dialog => dialog.ShowError(It.IsAny<string>(), "Error", DialogButtons.RetryCancel))
            .Returns(() =>
            {
                db.Cards.Any().Should().BeFalse();
                db.Set<Note>().Any().Should().BeFalse();
                if (!retry)
                    return DialogResult.Cancel;

                db.Database.ExecuteSqlRaw("DROP TRIGGER RejectImportedCards");
                File.WriteAllText(path, "invalid replacement");
                return DialogResult.Retry;
            })
            .Returns(DialogResult.Cancel);
        var service = Helpers.CreateImportService(factory, dialogs.Object);

        var result = await service.TryImportTxtAsync(path, " - ", NoteSeparator.SemiColon, deck);

        result.Should().Be(retry ? new ImportResult(2, 2) : (ImportResult?)null);
        dialogs.Verify(dialog => dialog.ShowError(It.IsAny<string>(), "Error", DialogButtons.RetryCancel), Times.Once);
        dialogs.VerifyNoOtherCalls();
        (await db.Cards.CountAsync()).Should().Be(retry ? 2 : 0);
        (await db.Set<Note>().CountAsync()).Should().Be(retry ? 2 : 0);
    }

    [Fact]
    public async Task Csv_WhenFileIsLocked_CanCancelWithoutSavingAnyRows()
    {
        string path = Path.Combine(importDirectory.FullName, "cards.csv");
        await File.WriteAllTextAsync(path, "Front content,Back content\r\nfront,back\r\n");
        using var lockStream = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        await AssertCsvImportCanceled(path);
    }

    [Fact]
    public async Task Csv_WhenContentIsCorrectedOnRetry_RereadsTheFileAndSavesOnce()
    {
        var deck = await CreateImportDeck();
        string path = Path.Combine(importDirectory.FullName, "cards.csv");
        const string validContent = "Front content,Back content,Tags,Due date\r\nfront,back,first-tag,29/11/2026\r\n";
        await File.WriteAllTextAsync(path, validContent + "other,back,second-tag,31/02/2026\r\n");
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        dialogs.SetupSequence(dialog => dialog.ShowError(It.IsAny<string>(), "Error", DialogButtons.RetryCancel))
            .Returns(() =>
            {
                File.WriteAllText(path, validContent);
                return DialogResult.Retry;
            })
            .Returns(DialogResult.Cancel);
        var service = Helpers.CreateImportService(factory, dialogs.Object);

        (await service.TryImportCsvAsync(path, deck)).Should().Be(new ImportResult(1, 1));

        dialogs.Verify(dialog => dialog.ShowError(It.IsAny<string>(), "Error", DialogButtons.RetryCancel), Times.Once);
        dialogs.VerifyNoOtherCalls();
        await using var db = factory.CreateDbContext();
        var card = (await db.Cards.Include(card => card.Tags).ToArrayAsync()).Should().ContainSingle().Subject;
        card.Tags.Should().ContainSingle().Which.Name.Should().Be("first-tag");
        (await db.Set<Note>().CountAsync()).Should().Be(1);
        (await db.Tags.CountAsync()).Should().Be(1);
    }

    [Theory]
    [InlineData(FileFormat.csv, false)]
    [InlineData(FileFormat.csv, true)]
    [InlineData(FileFormat.txt, false)]
    [InlineData(FileFormat.txt, true)]
    public async Task Import_WhenPathIsMissingOrADirectory_ShowsInvalidPath(FileFormat format, bool isDirectory)
    {
        string path = Path.Combine(importDirectory.FullName, $"cards.{format}");
        if (isDirectory)
            Directory.CreateDirectory(path);

        var dbFactory = new Mock<IDbContextFactory<AppDbContext>>(MockBehavior.Strict);
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        dialogs.Setup(dialog => dialog.ShowInvalidPath());
        var session = new Mock<ILastSessionService>();
        var service = Helpers.CreateImportService(dbFactory.Object, dialogs.Object, lastSession: session.Object);
        var deck = new Deck();

        var result = format switch
        {
            FileFormat.csv => await service.TryImportCsvAsync(path, deck),
            FileFormat.txt => await service.TryImportTxtAsync(path, " - ", NoteSeparator.SemiColon, deck),
            _ => throw new ArgumentOutOfRangeException(nameof(format))
        };

        result.Should().BeNull();
        session.VerifyNoOtherCalls();
        dialogs.Verify(dialog => dialog.ShowInvalidPath(), Times.Once);
        dialogs.VerifyNoOtherCalls();
        dbFactory.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(".txt")]
    [InlineData(".csv")]
    [InlineData(".flamepkg")]
    public async Task Import_WhenExtensionIsIncorrect_RejectsBeforeReading(string format)
    {
        string path = Path.Combine(importDirectory.FullName, "cards.invalid");
        await File.WriteAllTextAsync(path, "invalid content");
        var dbFactory = new Mock<IDbContextFactory<AppDbContext>>(MockBehavior.Strict);
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        dialogs.Setup(dialog => dialog.ShowError(
            $"Given path has incorrect file extension - .invalid, while the chosen format was {format}",
            "Error", DialogButtons.OK)).Returns(DialogResult.OK);
        var service = Helpers.CreateImportService(dbFactory.Object, dialogs.Object);

        object? result = format switch
        {
            ".txt" => await service.TryImportTxtAsync(path, " - ", NoteSeparator.Enter, new Deck()),
            ".csv" => await service.TryImportCsvAsync(path, new Deck()),
            ".flamepkg" => await service.TryReadFlameAsync(path),
            _ => throw new ArgumentOutOfRangeException(nameof(format))
        };

        result.Should().BeNull();
        dialogs.VerifyAll();
        dialogs.VerifyNoOtherCalls();
        dbFactory.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(FileFormat.txt, "")]
    [InlineData(FileFormat.csv, "")]
    [InlineData(FileFormat.csv, "Front content,Back content\r\n")]
    public async Task Import_WhenFileHasNoCards_ReportsZeroWithoutWriting(FileFormat format, string content)
    {
        string path = Path.Combine(importDirectory.FullName, $"cards.{format}");
        await File.WriteAllTextAsync(path, content);
        var dbFactory = new Mock<IDbContextFactory<AppDbContext>>(MockBehavior.Strict);
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        const string message = "File at given path doesn't have any cards to import.";
        dialogs.Setup(dialog => dialog.ShowInfo(message, "Info", DialogButtons.OK)).Returns(DialogResult.OK);
        var service = Helpers.CreateImportService(dbFactory.Object, dialogs.Object);
        var deck = new Deck();

        var result = format == FileFormat.csv
            ? await service.TryImportCsvAsync(path, deck)
            : await service.TryImportTxtAsync(path, " - ", NoteSeparator.Enter, deck);

        result.Should().Be(new ImportResult(0, 0));
        dialogs.Verify(dialog => dialog.ShowInfo(message, "Info", DialogButtons.OK), Times.Once);
        dialogs.VerifyNoOtherCalls();
        dbFactory.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(FileFormat.csv, "Front content,Back content,Tags,Due date,State\r\n"
        + "keep front,keep back,keep-tag,,New\r\n"
        + ",back,skip-tag,31/02/2026,unknown\r\n"
        + "front,\u00A0,skip-tag,,\r\n"
        + ", ,skip-tag,,\r\n", 4)]
    [InlineData(FileFormat.txt, "keep front - keep back;; - back;front - \u00A0; - ;", 5)]
    public Task Import_SkipsRowsWithEitherSideBlankAndReportsTheTotal(FileFormat format, string content, int totalRows)
        => Helpers.RunOnSta(async () =>
    {
        var deck = await CreateImportDeck();
        string path = Path.Combine(importDirectory.FullName, $"cards.{format}");
        await File.WriteAllTextAsync(path, content);
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        var service = Helpers.CreateImportService(factory, dialogs.Object);

        var result = format == FileFormat.csv
            ? await service.TryImportCsvAsync(path, deck)
            : await service.TryImportTxtAsync(path, " - ", NoteSeparator.SemiColon, deck);

        result.Should().Be(new ImportResult(1, totalRows));
        dialogs.VerifyNoOtherCalls();
        await using var db = factory.CreateDbContext();
        var card = await db.Cards.Include(card => card.Note).SingleAsync();
        var note = card.Note.Should().BeOfType<StandardNote>().Subject;
        XamlSerializer.GetPlainText(note.FrontContent).Should().Be("keep front");
        XamlSerializer.GetPlainText(note.BackContent).Should().Be("keep back");
        var tags = await db.Tags.Select(tag => tag.Name).ToArrayAsync();
        tags.Should().Equal(format == FileFormat.csv ? ["keep-tag"] : Array.Empty<string>());
    });

    [Theory]
    [InlineData(FileFormat.csv, "Front content,Back content\r\nfront,\r\n,back\r\n")]
    [InlineData(FileFormat.txt, "front - ; - back;")]
    public async Task Import_WhenAllRowsAreSkipped_ReportsTheirCountWithoutOpeningDatabase(FileFormat format, string content)
    {
        string path = Path.Combine(importDirectory.FullName, $"cards.{format}");
        await File.WriteAllTextAsync(path, content);
        var dbFactory = new Mock<IDbContextFactory<AppDbContext>>(MockBehavior.Strict);
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        var service = Helpers.CreateImportService(dbFactory.Object, dialogs.Object);
        var deck = new Deck();

        var result = format == FileFormat.csv
            ? await service.TryImportCsvAsync(path, deck)
            : await service.TryImportTxtAsync(path, " - ", NoteSeparator.SemiColon, deck);

        result.Should().Be(new ImportResult(0, 2));
        dbFactory.VerifyNoOtherCalls();
        dialogs.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Csv_WithDeckColumn_ImportsIntoSelectedDeck()
    {
        var targetDeck = await CreateImportDeck();
        await using var db = factory.CreateDbContext();
        db.Decks.Add(Deck.CreateNew("Source deck", targetDeck.UserId, parentId: null));
        await db.SaveChangesAsync();

        string path = Path.Combine(importDirectory.FullName, "cards.csv");
        await File.WriteAllTextAsync(path, "Front content,Deck,Back content\r\nfront,Source deck,back\r\n");
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        var service = Helpers.CreateImportService(factory, dialogs.Object);

        (await service.TryImportCsvAsync(path, targetDeck)).Should().Be(new ImportResult(1, 1));

        var imported = await db.Cards.SingleAsync();
        imported.DeckId.Should().Be(targetDeck.Id);
        (await db.Decks.CountAsync()).Should().Be(2);
    }

    private async Task AssertCsvImportCanceled(string path)
    {
        var deck = await CreateImportDeck();
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        dialogs.Setup(dialog => dialog.ShowError(It.IsAny<string>(), "Error", DialogButtons.RetryCancel))
            .Returns(DialogResult.Cancel);
        var service = Helpers.CreateImportService(factory, dialogs.Object);

        (await service.TryImportCsvAsync(path, deck)).Should().BeNull();

        dialogs.Verify(dialog => dialog.ShowError(It.IsAny<string>(), "Error", DialogButtons.RetryCancel), Times.Once);
        dialogs.VerifyNoOtherCalls();
        await using var db = factory.CreateDbContext();
        (await db.Cards.AnyAsync()).Should().BeFalse();
        (await db.Set<Note>().AnyAsync()).Should().BeFalse();
        (await db.Tags.AnyAsync()).Should().BeFalse();
        (await db.Set<Dictionary<string, object>>("CardEntityTag").AnyAsync()).Should().BeFalse();
    }

    private async Task<Deck> CreateImportDeck()
    {
        var seeder = new TestsDbSeeder(factory);
        await seeder.SeedDefault();
        var user = seeder.SeedUser();
        var preset = DeckOptions.CreateNew("Import preset", user.Id) with
        {
            Scheduling = DeckOptions.SchedulingOpt.Default with
            {
                LearningStages = new LearningStages(7, 13, 29),
                GraduateDayCount = 4
            }
        };
        var options = Helpers.GetMapper().Map<DeckOptionsEntity>(preset);
        var deck = new Deck { Name = "Import deck", UserId = user.Id, Options = options };
        await using var db = factory.CreateDbContext();
        db.Decks.Add(deck);
        await db.SaveChangesAsync();
        return deck;
    }

    private Task<CardEntity> Import(params (string Header, string Value)[] columns)
        => ImportFile(FileFormat.csv, "front", "back", new UTF8Encoding(false), columns);

    private async Task<CardEntity> ImportFile(FileFormat format, string front, string back, Encoding encoding,
        params (string Header, string Value)[] columns)
    {
        var deck = await CreateImportDeck();

        string path = Path.Combine(importDirectory.FullName, $"cards.{format}");
        if (format == FileFormat.csv)
        {
            using var writer = new StringWriter();
            using var csv = new CsvWriter(writer, CultureInfo.InvariantCulture);
            foreach (string header in new[] { "Front content", "Back content" }.Concat(columns.Select(c => c.Header)))
                csv.WriteField(header);
            csv.NextRecord();
            foreach (string value in new[] { front, back }.Concat(columns.Select(c => c.Value)))
                csv.WriteField(value);
            csv.NextRecord();
            csv.Flush();
            await File.WriteAllTextAsync(path, writer.ToString(), encoding);
        }
        else
        {
            await File.WriteAllTextAsync(path, front + " - " + back, encoding);
        }

        var service = Helpers.CreateImportService(factory, Mock.Of<IDialogService>());

        var result = format == FileFormat.csv
            ? await service.TryImportCsvAsync(path, deck)
            : await service.TryImportTxtAsync(path, " - ", NoteSeparator.SemiColon, deck);
        result.Should().Be(new ImportResult(1, 1));

        await using var verificationDb = factory.CreateDbContext();
        return await verificationDb.Cards.Include(c => c.Note).SingleAsync();
    }

    private static void AssertLoadableContent(string xaml, string expected)
    {
        var document = XamlSerializer.FromXaml(xaml);
        new TextRange(document.ContentStart, document.ContentEnd).Text
            .Should().Be(expected.ReplaceLineEndings(Environment.NewLine) + Environment.NewLine);
    }

    public void Dispose()
    {
        factory.Dispose();
        importDirectory.Delete(recursive: true);
    }
}