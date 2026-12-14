using FlashMemo.Model.Persistence;
using FlashMemo.Services;
using FlashMemo.Tests.Fakes.Model;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace FlashMemo.Tests.ServiceTests;

public class CardQueryServiceTests
{
    [Fact]
    public async Task GetAllFromUser_IncludesBrowseDataAndOnlyTheRequestedUsersCards()
    {
        using var factory = new FakeDbFactory();
        await new TestsDbSeeder(factory).SeedDefault();
        var deck = new Deck { Id = 1, UserId = 7, Name = "Deck", OptionsId = -1 };
        var otherDeck = new Deck { Id = 2, UserId = 8, Name = "Other deck", OptionsId = -1 };
        var tag = new Tag { Id = 1, UserId = 7, Name = "Tag" };
        var card = CardEntity.CreateNew(StandardNote.CreateHashless("Front", "Back"), deck, [tag]);

        await using (var db = factory.CreateDbContext())
        {
            db.Users.AddRange(
                new UserEntity { Id = 7, Name = "User", Options = UserOptions.CreateDefault() },
                new UserEntity { Id = 8, Name = "Other user", Options = UserOptions.CreateDefault() });
            db.Decks.AddRange(deck, otherDeck);
            db.Cards.AddRange(card,
                CardEntity.CreateNew(StandardNote.CreateHashless("Other", "Card"), otherDeck, []));
            await db.SaveChangesAsync();
        }

        var cards = await new CardQueryService(factory, null!, null!, Helpers.GetSafetyNet()).GetAllFromUser(7);

        var loaded = cards.Should().ContainSingle().Subject;
        loaded.Id.Should().Be(card.Id);
        loaded.Deck.Name.Should().Be("Deck");
        loaded.Note.Should().BeOfType<StandardNote>().Which.FrontContent.Should().Be("Front");
        loaded.Tags.Should().ContainSingle().Which.Name.Should().Be("Tag");
    }

    [Theory]
    [InlineData("Front", "Back", true)]
    [InlineData("Different", "Back", false)]
    [InlineData("Front", "Different", false)]
    [InlineData("Back", "Front", false)]
    public Task TryHasDuplicates_MatchesBothSidesAndIgnoresInlineFormatting(string front, string back, bool matches)
        => Helpers.RunOnSta(async () =>
    {
        using var factory = new FakeDbFactory();
        var seeder = new TestsDbSeeder(factory);
        await seeder.SeedDefault();
        seeder.SeedUser();
        var deck = seeder.SeedDeck();
        var serializer = new XamlNoteSerializer();
        var hasher = new NoteHasher(serializer, Helpers.GetSafetyNet(), factory, NullLogger<NoteHasher>.Instance);
        var saved = new StandardNote
        {
            FrontContent = """
                <FlowDocument xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                    <Paragraph><Bold>Front</Bold></Paragraph>
                </FlowDocument>
                """,
            BackContent = """
                <FlowDocument xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                    <Paragraph><Italic>Back</Italic></Paragraph>
                </FlowDocument>
                """
        };
        var candidate = serializer.Deserialize(front, back);
        hasher.TryRegenerate(saved).Should().BeTrue();
        hasher.TryRegenerate(candidate).Should().BeTrue();

        await using (var db = factory.CreateDbContext())
        {
            db.Cards.Add(CardEntity.CreateNew(saved, deck, []));
            await db.SaveChangesAsync();
        }

        var query = new CardQueryService(factory, null!, null!, Helpers.GetSafetyNet());
        (await query.TryHasDuplicates(candidate, deck.UserId)).Should().Be(matches);
    });

    [Fact]
    public async Task TryHasDuplicates_ExcludesTheCurrentNoteAndOtherUsersNotes()
    {
        using var factory = new FakeDbFactory();
        var seeder = new TestsDbSeeder(factory);
        await seeder.SeedDefault();
        seeder.SeedUser();
        var deck = seeder.SeedDeck();
        var otherUser = new UserEntity { Id = 8, Name = "Other user", Options = UserOptions.CreateDefault() };
        var otherDeck = Deck.CreateNew("Other deck", otherUser.Id, parentId: null);
        otherDeck.Id = 8;
        var saved = StandardNote.CreateHashless("Front", "Back");
        var other = StandardNote.CreateHashless("Front", "Back");
        var candidate = StandardNote.CreateHashless("Front", "Back");
        var hasher = new NoteHasher(null!, null!, factory, NullLogger<NoteHasher>.Instance);
        hasher.RegenerateFromPlainText(saved);
        hasher.RegenerateFromPlainText(other);
        hasher.RegenerateFromPlainText(candidate);

        await using (var db = factory.CreateDbContext())
        {
            db.Users.Add(otherUser);
            db.Decks.Add(otherDeck);
            db.Cards.AddRange(CardEntity.CreateNew(saved, deck, []), CardEntity.CreateNew(other, otherDeck, []));
            await db.SaveChangesAsync();
        }

        var query = new CardQueryService(factory, null!, null!, Helpers.GetSafetyNet());
        (await query.TryHasDuplicates(candidate, deck.UserId)).Should().BeTrue();
        (await query.TryHasDuplicates(candidate, otherUser.Id)).Should().BeTrue();
        (await query.TryHasDuplicates(saved, deck.UserId)).Should().BeFalse();
        (await query.TryHasDuplicates(other, otherUser.Id)).Should().BeFalse();
        (await query.TryHasDuplicates(StandardNote.CreateHashless("Front", "Back"), deck.UserId)).Should().BeFalse();
    }

    [Fact]
    public async Task TryHasDuplicates_RequiresTheSameMappedNoteType()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        var factory = new Mock<IDbContextFactory<AppDbContext>>();
        factory.Setup(f => f.CreateDbContext()).Returns(() => new ContextWithAnotherNoteType(options));
        await using (var db = factory.Object.CreateDbContext())
            await db.Database.EnsureCreatedAsync();

        var seeder = new TestsDbSeeder(factory.Object);
        await seeder.SeedDefault();
        seeder.SeedUser();
        var deck = seeder.SeedDeck();
        var candidate = StandardNote.CreateHashless("Front", "Back");
        new NoteHasher(null!, null!, factory.Object, NullLogger<NoteHasher>.Instance)
            .RegenerateFromPlainText(candidate);

        await using (var db = factory.Object.CreateDbContext())
        {
            var other = new OtherNote { HashedContent = candidate.HashedContent!.ToArray() };
            db.Cards.Add(CardEntity.CreateNew(other, deck, []));
            await db.SaveChangesAsync();
        }

        var query = new CardQueryService(factory.Object, null!, null!, Helpers.GetSafetyNet());
        (await query.TryHasDuplicates(candidate, deck.UserId)).Should().BeFalse();
        (await query.TryHasDuplicates(new OtherNote { HashedContent = candidate.HashedContent }, deck.UserId))
            .Should().BeTrue();
    }

    [Theory]
    [InlineData(DialogResult.Cancel, null, 1)]
    [InlineData(DialogResult.Retry, false, 2)]
    public async Task TryHasDuplicates_WhenLookupFails_LogsAndHonorsRetryOrCancel(
        DialogResult answer, bool? expected, int attempts)
    {
        using var dbFactory = new FakeDbFactory();
        var failure = new InvalidOperationException("Database unavailable");
        var factory = new Mock<IDbContextFactory<AppDbContext>>(MockBehavior.Strict);
        factory.SetupSequence(f => f.CreateDbContext())
            .Throws(failure)
            .Returns(dbFactory.CreateDbContext);
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        const string message = "Something went wrong while trying to check for duplicate cards";
        dialogs.Setup(d => d.ShowError(message, "Error", DialogButtons.RetryCancel)).Returns(answer);
        var logger = new Mock<ILogger<SafetyNet>>();
        var query = new CardQueryService(factory.Object, null!, null!, new SafetyNet(logger.Object, dialogs.Object));
        var candidate = StandardNote.CreateHashless("Front", "Back");
        candidate.HashedContent = [1];

        (await query.TryHasDuplicates(candidate, 7)).Should().Be(expected);

        factory.Verify(f => f.CreateDbContext(), Times.Exactly(attempts));
        dialogs.Verify(d => d.ShowError(message, "Error", DialogButtons.RetryCancel), Times.Once);
        logger.Verify(log => log.Log(LogLevel.Error, It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(),
            failure, It.IsAny<Func<It.IsAnyType, Exception?, string>>()), Times.Once);
    }

    private sealed class OtherNote : Note { }

    private sealed class ContextWithAnotherNoteType(DbContextOptions<AppDbContext> options) : AppDbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);
            builder.Entity<Note>().HasDiscriminator<string>("NoteType").HasValue<OtherNote>("Other");
        }
    }
}