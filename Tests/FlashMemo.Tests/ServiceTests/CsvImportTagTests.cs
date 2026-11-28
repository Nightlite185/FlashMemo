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
    [InlineData("Żtag", "żtag")]
    [InlineData("Ätag", "ätag")]
    [InlineData("Σtag", "σtag")]
    public async Task ExistingNonAsciiCaseVariants_StayDistinctUnderSqliteNoCase(string first, string second)
    {
        var deck = await SeedDeck();
        var firstTag = Tag.CreateNew(first, deck.UserId);
        var secondTag = Tag.CreateNew(second, deck.UserId);
        await using (var db = factory.CreateDbContext())
        {
            db.Tags.AddRange(firstTag, secondTag);
            await db.SaveChangesAsync();
        }

        string firstVariant = first.Replace("tag", "TAG");
        string secondVariant = second.Replace("tag", "TAG");
        var result = await Process(deck, [firstVariant, secondVariant, first]);

        result.NewTagsFound.Should().BeEmpty();
        var tags = result.NewCards.Should().ContainSingle().Subject.Tags;
        tags.Select(tag => tag.Id).Should().BeEquivalentTo([firstTag.Id, secondTag.Id]);
        await using var verificationDb = factory.CreateDbContext();
        (await verificationDb.Tags.SingleAsync(tag => tag.Name == firstVariant)).Id.Should().Be(firstTag.Id);
        (await verificationDb.Tags.SingleAsync(tag => tag.Name == secondVariant)).Id.Should().Be(secondTag.Id);
    }

    [Fact]
    public async Task NewNonAsciiCaseVariants_CreateDistinctTagsAndReuseAsciiVariants()
    {
        var deck = await SeedDeck();

        var result = await Process(deck, ["Żtag", "żtag", "ŻTAG", "żTAG"]);

        result.NewTagsFound.Select(tag => tag.Name).Should().BeEquivalentTo(["Żtag", "żtag"]);
        result.NewCards.Should().ContainSingle().Subject.Tags.Should().HaveCount(2);
        await using var db = factory.CreateDbContext();
        db.Tags.AddRange(result.NewTagsFound);
        await db.SaveChangesAsync();
        (await db.Tags.CountAsync()).Should().Be(2);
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
        string path = await WriteCsv(["study", "STUDY", "Fresh", "fresh"], ["Study", "FRESH"]);
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        var service = new ImportService(factory, dialogs.Object, Helpers.GetSafetyNet(dialogs.Object), new XamlNoteSerializer());

        (await service.TryImportCsvAsync(path, deck)).Should().BeTrue();

        dialogs.VerifyNoOtherCalls();
        await using var verificationDb = factory.CreateDbContext();
        var tags = await verificationDb.Tags.ToArrayAsync();
        tags.Should().HaveCount(2);
        if (seedExistingTag)
            tags.Should().ContainSingle(tag => tag.Id == existing.Id && tag.Name == "Study");
        var cards = await verificationDb.Cards.Include(card => card.Tags).ToArrayAsync();
        cards.Should().HaveCount(2);
        foreach (var card in cards)
            card.Tags.Select(tag => tag.Id).Should().BeEquivalentTo(tags.Select(tag => tag.Id));
        (await verificationDb.Set<Note>().CountAsync()).Should().Be(2);
    }

    [Fact]
    public async Task Import_WhenCardSaveFails_RollsBackNewTagsNotesAndRelationships()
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
        string path = await WriteCsv(["Study", "Fresh"]);
        var dialogs = new Mock<IDialogService>();
        var service = new ImportService(factory, dialogs.Object, Helpers.GetSafetyNet(dialogs.Object), new XamlNoteSerializer());

        (await service.TryImportCsvAsync(path, deck)).Should().BeFalse();

        dialogs.Verify(value => value.ShowError(It.IsAny<string>(), It.IsAny<string>(), DialogButtons.OK), Times.Once);
        await using var verificationDb = factory.CreateDbContext();
        (await verificationDb.Tags.ToArrayAsync()).Should().ContainSingle().Which.Id.Should().Be(existing.Id);
        (await verificationDb.Cards.AnyAsync()).Should().BeFalse();
        (await verificationDb.Set<Note>().AnyAsync()).Should().BeFalse();
        (await verificationDb.Set<Dictionary<string, object>>("CardEntityTag").AnyAsync()).Should().BeFalse();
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
        return await service.ProcessDTOs(db, tagRows.Select(tags => new CsvImportDTO
        {
            FrontContent = "front", BackContent = "back", Tags = tags
        }).ToArray(), deck);
    }

    public void Dispose()
    {
        factory.Dispose();
        directory.Delete(recursive: true);
    }
}