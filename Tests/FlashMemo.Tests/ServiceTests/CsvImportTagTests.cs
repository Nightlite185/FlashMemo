using System.Globalization;
using CsvHelper;
using FlashMemo.Model.Domain;
using FlashMemo.Model.Persistence;
using FlashMemo.Services;
using FlashMemo.Tests.Fakes.Model;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace FlashMemo.Tests.ServiceTests;

public sealed class CsvImportTagTests : IDisposable
{
    private readonly FakeDbFactory factory = new();
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("FlashMemo-TagImportTests-");

    [Fact]
    public async Task ExistingCaseVariants_ReuseCanonicalTagAndKeepUsersSeparate()
    {
        var deck = await SeedDeck();
        var existing = Tag.CreateNew("Study", deck.UserId);
        await using (var db = factory.CreateDbContext())
        {
            db.Users.Add(new UserEntity { Id = 8, Name = "Other user", Options = UserOptions.CreateDefault() });
            db.Tags.AddRange(existing, Tag.CreateNew("Study", 8));
            await db.SaveChangesAsync();
        }

        var result = await Process(deck, ["study", "STUDY", "Study"]);

        result.NewTagsFound.Should().BeEmpty();
        var tag = result.NewCards.Should().ContainSingle().Subject.Tags.Should().ContainSingle().Subject;
        tag.Id.Should().Be(existing.Id);
        tag.Name.Should().Be("Study");
        tag.UserId.Should().Be(deck.UserId);
    }

    [Fact]
    public async Task NewCaseVariants_AcrossRowsAndWithinRow_ReuseOneTag()
    {
        var deck = await SeedDeck();

        var result = await Process(deck, ["Study", "study", "Study"], ["STUDY", "study"]);

        var tag = result.NewTagsFound.Should().ContainSingle().Subject;
        tag.Name.Should().Be("Study");
        result.NewCards.Should().HaveCount(2);
        foreach (var card in result.NewCards)
            card.Tags.Should().ContainSingle().Which.Should().BeSameAs(tag);

        await using var db = factory.CreateDbContext();
        (await db.Tags.AnyAsync()).Should().BeFalse("processing must not persist newly discovered tags");
    }

    [Theory]
    [InlineData("Żółw")]
    [InlineData("Study\u00A0notes")]
    [InlineData("Study\tnotes")]
    public async Task Import_WhenTagContainsInvalidCharacters_RejectsTheFileBeforeDatabaseWork(string tagName)
    {
        string path = await WriteCsv(["Study"], [tagName]);
        var dbFactory = new Mock<IDbContextFactory<AppDbContext>>(MockBehavior.Strict);
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        const string message = "The CSV has an invalid value in the 'Tags' column."
            + " Tag names must use ASCII characters without commas.";
        dialogs.Setup(dialog => dialog.ShowError(message, "Error", DialogButtons.OK)).Returns(DialogResult.OK);
        var service = new ImportService(dbFactory.Object, dialogs.Object, Helpers.GetSafetyNet(dialogs.Object), new XamlNoteSerializer());

        (await service.TryImportCsvAsync(path, new Deck())).Should().BeNull();

        dialogs.Verify(dialog => dialog.ShowError(message, "Error", DialogButtons.OK), Times.Once);
        dbFactory.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Import_ValidTagsStillWorkWhenLegacyTagsExist()
    {
        var deck = await SeedDeck();
        await using var db = factory.CreateDbContext();
        db.Tags.Add(new Tag { Name = "Żółw, legacy", UserId = deck.UserId });
        await db.SaveChangesAsync();
        string path = await WriteCsv(["Study"]);
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        var service = new ImportService(factory, dialogs.Object, Helpers.GetSafetyNet(dialogs.Object), new XamlNoteSerializer());

        (await service.TryImportCsvAsync(path, deck)).Should().Be(new ImportResult(1, 1));

        var names = await db.Tags.Select(tag => tag.Name).ToArrayAsync();
        names.Should().BeEquivalentTo(["Study", "Żółw, legacy"]);
        dialogs.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task TagOwnedByAnotherUser_IsNotReused()
    {
        var deck = await SeedDeck();
        await using (var db = factory.CreateDbContext())
        {
            db.Users.Add(new UserEntity { Id = 8, Name = "Other user", Options = UserOptions.CreateDefault() });
            db.Tags.Add(Tag.CreateNew("Study", 8));
            await db.SaveChangesAsync();
        }

        var result = await Process(deck, ["study"]);

        var tag = result.NewTagsFound.Should().ContainSingle().Subject;
        tag.Name.Should().Be("study");
        tag.UserId.Should().Be(deck.UserId);
        result.NewCards.Should().ContainSingle().Subject.Tags.Should().ContainSingle().Which.Should().BeSameAs(tag);
    }

    private async Task<Deck> SeedDeck()
    {
        var seeder = new TestsDbSeeder(factory);
        await seeder.SeedDefault();
        seeder.SeedUser();
        return seeder.SeedDeck();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Import_PersistsSharedTagsAndRelationshipsWithoutReinsertingTags(bool seedExistingTag)
    {
        var deck = await SeedDeck();
        var existing = Tag.CreateNew("Study", deck.UserId);
        if (seedExistingTag)
        {
            await using var db = factory.CreateDbContext();
            db.Tags.Add(existing);
            await db.SaveChangesAsync();
        }
        string path = await WriteCsv(
            ["\tstudy", "STUDY", "  Fresh  topics\u00A0", "fresh  topics"],
            ["Study\r\n", " FRESH  TOPICS "]);
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        var service = new ImportService(factory, dialogs.Object, Helpers.GetSafetyNet(dialogs.Object), new XamlNoteSerializer());

        (await service.TryImportCsvAsync(path, deck)).Should().Be(new ImportResult(2, 2));

        dialogs.VerifyNoOtherCalls();
        await using var verificationDb = factory.CreateDbContext();
        var tags = await verificationDb.Tags.ToArrayAsync();
        tags.Select(tag => tag.Name).Should().BeEquivalentTo([seedExistingTag ? "Study" : "study", "Fresh  topics"]);
        if (seedExistingTag)
            tags.Should().ContainSingle(tag => tag.Id == existing.Id && tag.Name == "Study");
        var cards = await verificationDb.Cards.Include(card => card.Tags).ToArrayAsync();
        cards.Should().HaveCount(2);
        foreach (var card in cards)
            card.Tags.Select(tag => tag.Id).Should().BeEquivalentTo(tags.Select(tag => tag.Id));
        (await verificationDb.Set<Note>().CountAsync()).Should().Be(2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Import_WhenCardSaveFails_RollsBackBeforeCancelOrRetry(bool retry)
    {
        var deck = await SeedDeck();
        var existing = Tag.CreateNew("Study", deck.UserId);
        await using (var db = factory.CreateDbContext())
        {
            db.Tags.Add(existing);
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlRawAsync("""
                CREATE TRIGGER RejectImportedCards BEFORE INSERT ON Cards
                BEGIN
                    SELECT RAISE(ABORT, 'Card save rejected by regression test');
                END;
                """);
        }
        string path = await WriteCsv(["Study", "Fresh"], ["study", "fresh"]);
        await using var verificationDb = factory.CreateDbContext();
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        dialogs.SetupSequence(value => value.ShowError(It.IsAny<string>(), "Error", DialogButtons.RetryCancel))
            .Returns(() =>
            {
                AssertRolledBack();
                if (!retry)
                    return DialogResult.Cancel;

                verificationDb.Database.ExecuteSqlRaw("DROP TRIGGER RejectImportedCards");
                File.Delete(path);
                return DialogResult.Retry;
            })
            .Returns(DialogResult.Cancel);
        var service = new ImportService(factory, dialogs.Object, Helpers.GetSafetyNet(dialogs.Object), new XamlNoteSerializer());

        var result = await service.TryImportCsvAsync(path, deck);

        dialogs.Verify(value => value.ShowError(It.IsAny<string>(), "Error", DialogButtons.RetryCancel), Times.Once);
        dialogs.VerifyNoOtherCalls();
        if (!retry)
        {
            result.Should().BeNull();
            AssertRolledBack();
            return;
        }

        result.Should().Be(new ImportResult(2, 2));
        var tags = await verificationDb.Tags.AsNoTracking().ToArrayAsync();
        tags.Select(tag => tag.Name).Should().BeEquivalentTo(["Study", "Fresh"]);
        tags.Should().ContainSingle(tag => tag.Id == existing.Id && tag.Name == "Study");
        var cards = await verificationDb.Cards.Include(card => card.Tags).ToArrayAsync();
        cards.Should().HaveCount(2);
        foreach (var card in cards)
            card.Tags.Select(tag => tag.Id).Should().BeEquivalentTo(tags.Select(tag => tag.Id));
        (await verificationDb.Set<Note>().CountAsync()).Should().Be(2);

        void AssertRolledBack()
        {
            verificationDb.Tags.AsNoTracking().ToArray().Should().ContainSingle().Which.Id.Should().Be(existing.Id);
            verificationDb.Cards.Any().Should().BeFalse();
            verificationDb.Set<Note>().Any().Should().BeFalse();
            verificationDb.Set<Dictionary<string, object>>("CardEntityTag").Any().Should().BeFalse();
        }
    }

    private async Task<string> WriteCsv(params string[][] tagRows)
    {
        string path = Path.Combine(directory.FullName, "cards.csv");
        using var writer = new StringWriter();
        using var csv = new CsvWriter(writer, CultureInfo.InvariantCulture);
        csv.WriteField("Front content");
        csv.WriteField("Back content");
        csv.WriteField("Tags");
        csv.NextRecord();
        foreach (var tags in tagRows)
        {
            csv.WriteField("front");
            csv.WriteField("back");
            csv.WriteField(string.Join(",", tags));
            csv.NextRecord();
        }
        csv.Flush();
        await File.WriteAllTextAsync(path, writer.ToString());
        return path;
    }

    private async Task<ImportService.ProcessedCsvResult> Process(Deck deck, params string[][] tagRows)
    {
        await using var db = factory.CreateDbContext();
        var service = new ImportService(factory, Mock.Of<IDialogService>(), Helpers.GetSafetyNet(), new XamlNoteSerializer());
        var result = await service.TryProcessDTOs(db, tagRows.Select(tags => new CsvImportDTO
        {
            FrontContent = "front", BackContent = "back", Tags = tags
        }).ToArray(), deck);

        return result ?? throw new InvalidOperationException("CSV test rows failed to process.");
    }

    public void Dispose()
    {
        factory.Dispose();
        directory.Delete(recursive: true);
    }
}