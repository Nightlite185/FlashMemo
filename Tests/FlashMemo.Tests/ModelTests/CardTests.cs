using FlashMemo.Model.Domain;
using FluentAssertions;

namespace FlashMemo.Tests.ModelTests;

public class CardTests
{
    [Fact]
    public void Review_OnNewCard_AppliesScheduleAndReviewTimestamps()
    {
        var card = TestCard.New();
        var schedule = new ScheduleInfo(
            TimeSpan.FromMinutes(8),
            CardState.Learning,
            LearningStage.II);
        var before = DateTime.Now;

        card.Review(schedule).Should().BeTrue();

        var after = DateTime.Now;
        card.State.Should().Be(CardState.Learning);
        card.LearningStage.Should().Be(LearningStage.II);
        card.Interval.Should().Be(TimeSpan.FromMinutes(8));
        card.LastReviewed.Should().BeOnOrAfter(before).And.BeOnOrBefore(after);
        card.Due.Should().BeOnOrAfter(before.Add(schedule.Interval))
            .And.BeOnOrBefore(after.Add(schedule.Interval));
    }

    [Fact]
    public void ValidateScheduling_RejectsNonNewCardWithoutDueDate()
    {
        var card = TestCard.With(CardState.Review, due: null, learningStage: null);

        Card.ValidateScheduling(card).Should().Contain("missing a due date");
    }

    [Theory]
    [InlineData(CardState.Learning, null, "missing a learning stage")]
    [InlineData(CardState.Review, LearningStage.I, "outside the Learning state")]
    [InlineData(CardState.Learning, (LearningStage)99, "invalid learning stage")]
    [InlineData((CardState)99, null, "invalid scheduling state")]
    public void ValidateScheduling_RejectsInvalidStateOrStage(CardState state, LearningStage? stage, string error)
    {
        var card = TestCard.With(state, DateTime.Today, stage);

        Card.ValidateScheduling(card).Should().Contain(error);
    }

    [Fact]
    public void Review_RejectsCardDueAfterToday()
    {
        var card = TestCard.With(
            CardState.Review,
            DateTime.Today.AddDays(1),
            learningStage: null);

        Card.ValidateScheduling(card).Should().BeNull();
        card.Review(ReviewSchedule()).Should().BeFalse();
        card.LastReviewed.Should().BeNull();
        card.Due.Should().Be(DateTime.Today.AddDays(1));
    }

    private static ScheduleInfo ReviewSchedule() => new(
        TimeSpan.FromDays(2),
        CardState.Review,
        LearningStage: null);

    private sealed class TestCard : Card
    {
        public static TestCard New() => new()
        {
            State = CardState.New,
            Due = null,
            LearningStage = null
        };

        public static TestCard With(
            CardState state,
            DateTime? due,
            LearningStage? learningStage) => new()
        {
            State = state,
            Due = due,
            LearningStage = learningStage
        };
    }
}