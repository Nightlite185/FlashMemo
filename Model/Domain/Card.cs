namespace FlashMemo.Model.Domain;

public enum CardState { New, Learning, Review }
public enum Answers { Again, Hard, Good, Easy }

public record struct ScheduleInfo(
    TimeSpan Interval, 
    CardState State, 
    LearningStage? LearningStage);

public class Card: ICard
{
    #region Properties
    public long Id { get; private init; }
    public long DeckId { get; set; }
    public bool IsBuried { get; protected set; }
    public bool IsSuspended { get; protected set; }
    private bool IsDueNow => Due <= DateTime.Now;
    private bool IsDueToday => Due.HasValue
        && Due.Value.Date <= DateTime.Today;
    public CardState State { get; protected set; }
    public TimeSpan Interval { get; protected set; }
    public DateTime Created { get; protected set; }
    public DateTime? LastModified { get; protected set; }
    public DateTime? Due { get; protected set; }
    public DateTime? LastReviewed { get; protected set; }
    public LearningStage? LearningStage { get; protected set; }
    #endregion

    #region Methods
    /// <returns><see langword="true"/> if the schedule was applied in memory; 
    /// <see langword="false"/> if the card is due on a future day.</returns>
    public bool Review(ScheduleInfo s)
    {
        if (Due is not null && !IsDueNow && !IsDueToday)
            return false;

        var now = DateTime.Now;
        Due = now.Add(s.Interval);
        LastReviewed = now;

        Interval = s.Interval;
        State = s.State;
        LearningStage = s.LearningStage;
        return true;
    }

    /// <summary>Checks that the card's scheduling fields are consistent.</summary>
    /// <returns>An error message if the scheduling data is invalid, or <see langword="null"/> if it is valid.</returns>
    public static string? ValidateScheduling(ICard card)
    {
        if (!Enum.IsDefined(card.State))
            return $"The card has an invalid scheduling state ({card.State}).";

        if (card.LearningStage is { } stage && !Enum.IsDefined(stage))
            return $"The card has an invalid learning stage ({stage}).";

        if (card.Due is null && card.State != CardState.New)
            return "The card is missing a due date.";

        if (card.State is CardState.Learning && card.LearningStage is null)
            return "The card is missing a learning stage.";

        if (card.State is not CardState.Learning && card.LearningStage is not null)
            return "The card has a learning stage while being outside the Learning state.";

        return null;
    }
    #endregion
}