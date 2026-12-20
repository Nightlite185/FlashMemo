using System.Runtime.CompilerServices;
using FlashMemo.Model.Persistence;
using FlashMemo.Services;
using FlashMemo.ViewModel.Wrappers;
using FluentAssertions;
using Moq;

namespace FlashMemo.Tests.ServiceTests;

public class UserVMBuilderTests
{
    private static readonly DateTime Created = new(2026, 12, 17);

    [Theory]
    [InlineData(false, 0, 0, 0)]
    [InlineData(true, 12, 3, 5)]
    public void BuildRow_CopiesMetadataAndDoesNotRetainTheProfileGraph(
        bool counted, int cards, int decks, int readyForReview)
    {
        var (row, profile) = BuildRow(counted);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        profile.TryGetTarget(out _).Should().BeFalse();
        row.Id.Should().Be(7);
        row.Name.Should().Be("Imported profile");
        row.Created.Should().Be(Created);
        row.CardCount.Should().Be(cards);
        row.DeckCount.Should().Be(decks);
        row.ReadyForReview.Should().Be(readyForReview);
        GC.KeepAlive(row);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (UserVM Row, WeakReference<UserEntity> Profile) BuildRow(bool counted)
    {
        var profile = UserEntity.Create("Imported profile");
        profile.Id = 7;
        profile.Created = Created;
        profile.Decks = [new Deck { User = profile, Name = "Imported deck" }];
        profile.Tags = [new Tag { User = profile, Name = "Imported tag" }];
        var counter = new Mock<ICountingService>(MockBehavior.Strict);
        counter.Setup(service => service.AllCards(7)).ReturnsAsync(12);
        counter.Setup(service => service.AllDecks(7)).ReturnsAsync(3);
        counter.Setup(service => service.AllReviewableCards(7)).ReturnsAsync(5);
        var builder = new UserVMBuilder(null!, null!, counter.Object);

        var row = counted ? builder.BuildCounted(profile).GetAwaiter().GetResult() : builder.BuildUncounted(profile);
        return (row, new WeakReference<UserEntity>(profile));
    }
}