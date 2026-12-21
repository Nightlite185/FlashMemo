using FlashMemo.Model.Domain;

namespace FlashMemo.Model.Persistence
{
    public enum CardAction { Review, Modify, Reschedule, Bury, Suspend, Relocate, Forget }
    public class CardLog(): IEntity
    {
        public long Id { get; set; }
        public long? CardId { get; set; }
        public long UserId { get; set; }
        public UserEntity User { get; set; } = null!;
        public CardEntity? Card { get; set; }
        public CardAction Action { get; set; }
        public Answers? Answer { get; set; }
        public int? AnswerTimeSeconds { get; set; }
        public CardState NewCardState { get; set; }
        public DateTime TimeStamp { get; set; }

        public static CardLog CreateReviewLog(CardEntity card, Answers ans, TimeSpan ansTime)
        {
            return new()
            {
                UserId = card.UserId,
                CardId = card.Id,
                Card = card,
                Action = CardAction.Review,
                Answer = ans,
                AnswerTimeSeconds = (int)ansTime.TotalSeconds,
                NewCardState = card.State,
                TimeStamp = DateTime.Now,
            };
        }

        public static CardLog CreateLog(CardEntity card, CardAction action)
        {
            return new()
            {
                UserId = card.UserId,
                CardId = card.Id,
                Card = card,
                Action = action,
                NewCardState = card.State,
                TimeStamp = DateTime.Now,
            };
        }
    }
}
