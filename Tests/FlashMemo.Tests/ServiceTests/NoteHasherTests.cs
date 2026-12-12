using System.Security.Cryptography;
using FlashMemo.Model.Persistence;
using FlashMemo.Services;
using FlashMemo.Tests.Fakes.Model;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace FlashMemo.Tests.ServiceTests;

public class NoteHasherTests
{
    [Fact]
    public void RegenerateFromPlainText_OnlyReplacesTheHash()
    {
        const string front = " a\nb ";
        const string back = "c\rd\t ";
        var note = new StandardNote { Id = 19, FrontContent = front, BackContent = back, HashedContent = [0] };
        var hasher = new NoteHasher(null!, null!, null!, NullLogger<NoteHasher>.Instance);

        hasher.RegenerateFromPlainText(note);

        note.HashedContent.Should().Equal(SHA256.HashData("6: a\r\nb c\r\nd\t "u8));
        note.FrontContent.Should().Be(front);
        note.BackContent.Should().Be(back);
        note.Id.Should().Be(19);
    }

    [Theory]
    [InlineData(" front", "back")]
    [InlineData("front ", "back")]
    [InlineData("front\n", "back")]
    [InlineData("front", " back")]
    [InlineData("front", "back ")]
    [InlineData("front", "back\n")]
    [InlineData("Front", "back")]
    [InlineData("front", "Back")]
    public Task TryRegenerate_WhitespaceAndCaseAffectTheHash(string front, string back)
        => Helpers.RunOnSta(() =>
    {
        var serializer = new XamlNoteSerializer();
        var hasher = new NoteHasher(serializer, Helpers.GetSafetyNet(), null!, NullLogger<NoteHasher>.Instance);
        var original = serializer.Deserialize("front", "back");
        var changed = serializer.Deserialize(front, back);

        hasher.TryRegenerate(original).Should().BeTrue();
        hasher.TryRegenerate(changed).Should().BeTrue();

        original.HashedContent.Should().HaveCount(32);
        changed.HashedContent.Should().NotEqual(original.HashedContent!);
    });

    [Fact]
    public Task HashExistingNotes_MatchesTheHashOfANewNoteWithWhitespace() => Helpers.RunOnSta(async () =>
    {
        using var factory = new FakeDbFactory();
        var seeder = new TestsDbSeeder(factory);
        await seeder.SeedDefault();
        seeder.SeedUser();
        var deck = seeder.SeedDeck();
        var serializer = new XamlNoteSerializer();
        var hasher = new NoteHasher(serializer, Helpers.GetSafetyNet(), factory, NullLogger<NoteHasher>.Instance);
        var existing = serializer.Deserialize(" front ", "back\n");
        var candidate = serializer.Deserialize(" front ", "back\n");
        var withoutWhitespace = serializer.Deserialize("front", "back");

        await using (var db = factory.CreateDbContext())
        {
            db.Cards.Add(CardEntity.CreateNew(existing, deck, tags: []));
            await db.SaveChangesAsync();
        }

        hasher.TryRegenerate(candidate).Should().BeTrue();
        hasher.TryRegenerate(withoutWhitespace).Should().BeTrue();
        await hasher.HashExistingNotes(deck.UserId);

        await using var verification = factory.CreateDbContext();
        var saved = await verification.Set<StandardNote>().SingleAsync();
        saved.HashedContent.Should().Equal(candidate.HashedContent!);

        var query = new CardQueryService(factory, null!, null!);
        (await query.HasDuplicates(candidate, deck.UserId)).Should().BeTrue();
        (await query.HasDuplicates(withoutWhitespace, deck.UserId)).Should().BeFalse();
    });

    [Fact]
    public void RegenerateFromPlainText_RejectsUnsupportedNotes()
    {
        var note = new UnsupportedNote();
        var hasher = new NoteHasher(null!, null!, null!, NullLogger<NoteHasher>.Instance);

        Action regenerate = () => hasher.RegenerateFromPlainText(note);

        regenerate.Should().Throw<NotSupportedException>();
        note.HashedContent.Should().BeNull();
    }

    [Theory]
    [InlineData("<FlowDocument")]
    [InlineData("<Paragraph xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\">Wrong root</Paragraph>")]
    public Task HashExistingNotes_LogsUnreadableNoteAndSavesReadableHashes(string invalidFront)
        => Helpers.RunOnSta(async () =>
    {
        using var factory = new FakeDbFactory();
        var seeder = new TestsDbSeeder(factory);
        await seeder.SeedDefault();
        seeder.SeedUser();
        var deck = seeder.SeedDeck();
        var serializer = new XamlNoteSerializer();
        var logger = new Mock<ILogger<NoteHasher>>();
        var hasher = new NoteHasher(serializer, Helpers.GetSafetyNet(), factory, logger.Object);
        var first = serializer.Deserialize("first front", "first back");
        var unreadable = new StandardNote { FrontContent = invalidFront, BackContent = first.BackContent };
        var last = serializer.Deserialize("last front", "last back");

        await using (var db = factory.CreateDbContext())
        {
            db.Cards.AddRange(CardEntity.CreateNew(first, deck, tags: []),
                CardEntity.CreateNew(unreadable, deck, tags: []), CardEntity.CreateNew(last, deck, tags: []));
            await db.SaveChangesAsync();
        }

        await hasher.HashExistingNotes(deck.UserId);

        await using var verification = factory.CreateDbContext();
        var saved = await verification.Set<StandardNote>().ToDictionaryAsync(note => note.Id);
        saved[first.Id].HashedContent.Should().HaveCount(32);
        saved[last.Id].HashedContent.Should().HaveCount(32);
        saved[unreadable.Id].HashedContent.Should().BeNull();
        saved[unreadable.Id].FrontContent.Should().Be(invalidFront);
        logger.Verify(log => log.Log(LogLevel.Warning, It.IsAny<EventId>(),
            It.Is<It.IsAnyType>((state, _) => state.ToString() == $"Skipping unreadable note {unreadable.Id} during hash backfill"),
            It.IsAny<Exception>(), It.IsAny<Func<It.IsAnyType, Exception?, string>>()), Times.Once);
    });

    private sealed class UnsupportedNote : Note { }
}