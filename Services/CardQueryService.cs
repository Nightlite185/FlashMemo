using System.ComponentModel;
using FlashMemo.Model;
using FlashMemo.Model.Persistence;
using FlashMemo.Repositories;
using Microsoft.EntityFrameworkCore;

namespace FlashMemo.Services;

public class CardQueryService(IDbContextFactory<AppDbContext> factory, ICountingService counter,
    IUserOptionsService userOptService, SafetyNet net)
    : DbDependentClass(factory), ICardQueryService
{
    #region Public methods
    /// <inheritdoc/>
    public async Task<bool?> TryHasDuplicates(Note note, long userId)
    {
        var hash = note.HashedContent;
        if (hash is null) return false;

        var result = await net.TryUnsafe<bool>(async () =>
        {
            await using var db = GetDb;

            var noteType = db.Model.FindEntityType(note.GetType())
                ?.GetDiscriminatorValue() as string
                    ?? throw new NotSupportedException(
                    $"Unmapped note type: {note.GetType().Name}");

            return await db.Cards
                .Where(c => c.UserId == userId && c.NoteId != note.Id)
                .Select(c => c.Note)
                .AnyAsync(n => EF.Property<string>(n, "NoteType") == noteType
                    && n.HashedContent != null
                    && n.HashedContent.SequenceEqual(hash));
        }, actionTried: "check for duplicate cards", retry: true);

        return result.Success ? result.Value : null;
    }
    public async Task<IList<CardEntity>> GetCardsWhere(Filters filters, CardsOrder order, SortingDirection dir)
    {
        await using var db = GetDb;

        byte offset = await userOptService
            .GetDayStartOffset(filters.UserId);

        IQueryable<CardEntity> baseQuery = db.Cards;
        
        var filtersQuery = filters.ToExpression(offset);

        var cards = await baseQuery
            .Where(filtersQuery)
            .SortAnyCards(order, dir)
            .Include(c => c.Deck)
            .Include(c => c.Tags)
            .ToListAsync();

        if (filters.IntervalDays is int interval and > 0)
        {
            cards = [..cards.Where(c => 
                c.Interval.Days == interval)];
        }

        cards.ShuffleIf(order == CardsOrder.Random);

        return cards;
    }
    public async Task<(ICollection<CardEntity>, CardsCount)> GetForStudy(long deckId, long userId) 
    {
        await using var db = GetDb;

        byte offset = await userOptService
            .GetDayStartOffset(userId);

        var groupedQueries = (await db
            .AllCardsInDeckQAsync(deckId))
            .ForStudy(offset)
            .GroupByStateQ();

        var rootDeck = await db.Decks
            .AsNoTracking()
            .Include(d => d.Options)
            .SingleAsync(d => d.Id == deckId);

        var sortOpt = rootDeck.Options.Sorting;
        ApplySortQuery(groupedQueries, sortOpt);

        var takings = await ApplyLimitsQuery(
            rootDeck.UserId, groupedQueries, 
            rootDeck.Options);

        var materialized = await MaterializeQuery(groupedQueries, takings);

        ShuffleIfRandom(materialized, rootDeck.Options.Sorting);

        var finalCollection = MergeByState(
            materialized, sortOpt);

        return (finalCollection, (CardsCount)materialized);
    }
    public async Task<IList<CardEntity>> GetAllFromUser(long userId)
    {
        await using var db = GetDb;
        return await db.Cards
            .AsNoTracking()
            .Where(c => c.UserId == userId)
            .Include(c => c.Deck)
            .Include(c => c.Tags)
            .ToListAsync();
    }
    public async Task<IList<CardEntity>> GetAllFromDeck(long deckId)
    {
        await using var db = GetDb;

        var cardsQuery = await db
            .AllCardsInDeckQAsync(deckId);

        return await cardsQuery
            .AsNoTracking()
            .ToListAsync();
    }
    #endregion

    #region private methods
    private async Task<LessonReviewTake> ApplyLimitsQuery(long userId, CardsByStateQ cardsQ, DeckOptionsEntity deckOpt)
    {
        var takings = await counter.CalculateTakings(
            userId, cardsQ, deckOpt);

        cardsQ.Reviews = cardsQ.Reviews
            .Take(takings.Reviews);

        cardsQ.Lessons = cardsQ.Lessons
            .Take(takings.Lessons);

        return takings;
    }
    private static void ApplySortQuery(CardsByStateQ cardsQ, DeckOptionsEntity.SortingOpt opt)
    {
        cardsQ.Learning = cardsQ.Learning
            .OrderBy(c => c.Due);

        cardsQ.Lessons = cardsQ.Lessons
            .SortLessons(opt);
        
        cardsQ.Reviews = cardsQ.Reviews
            .SortReviews(opt);
    }
    private static ICollection<CardEntity> MergeByState(CardsByState cards, DeckOptionsEntity.SortingOpt sortOpt)
    {
        return sortOpt.CardStateOrder switch
        {
            CardStateOrder.NewThenReviews
                => [..cards.Learning
                    .Concat(cards.Lessons)
                    .Concat(cards.Reviews)],

            CardStateOrder.ReviewsThenNew
                => [..cards.Learning
                    .Concat(cards.Reviews)
                    .Concat(cards.Lessons)],

            CardStateOrder.Mix
                => [..cards.Learning
                    .Concat(cards.Reviews
                        .Concat(cards.Lessons)
                        .Shuffle())],

            _ => throw new InvalidEnumArgumentException(
                nameof(sortOpt.CardStateOrder), (int)sortOpt.CardStateOrder, typeof(CardStateOrder))
        };
    }
    private static void ShuffleIfRandom(CardsByState cards, DeckOptionsEntity.SortingOpt sortOpt)
    {
        cards.Lessons.ShuffleIf(
            sortOpt.LessonsOrder == LessonOrder.Random);

        cards.Reviews.ShuffleIf(
            sortOpt.ReviewsOrder == ReviewOrder.Random);
    }
    private static async Task<CardsByState> MaterializeQuery(CardsByStateQ query, LessonReviewTake takings)
    {
        return new()
        {
            Learning = await query.Learning
                .AsNoTracking()
                .Include(card => card.Deck)
                .Include(card => card.Tags)
                .ToListAsync(),

            Lessons = (takings.Lessons != 0) 
                ? await query.Lessons
                    .AsNoTracking()
                    .Include(card => card.Deck)
                    .Include(card => card.Tags)
                    .ToListAsync()
                : [],

            Reviews = (takings.Reviews != 0) 
                ? await query.Reviews
                    .AsNoTracking()
                    .Include(card => card.Deck)
                    .Include(card => card.Tags)
                    .ToListAsync()
                : []
        };
    }
    #endregion
}
public readonly struct CardsCount
{
    public static explicit operator CardsCount(CardsByState cbs)
    {
        return new()
        {
            Lessons = cbs.Lessons.Count,
            Learning = cbs.Learning.Count,
            Reviews = cbs.Reviews.Count
        };
    }

    public readonly int Lessons { get; init; }
    public readonly int Learning { get; init; }
    public readonly int Reviews { get; init; }
}
public class CardsByStateQ
{
    public required IQueryable<CardEntity> Lessons { get; set; }
    public required IQueryable<CardEntity> Learning { get; set; }
    public required IQueryable<CardEntity> Reviews { get; set; }
}
public readonly struct CardsByState
{
    public readonly List<CardEntity> Lessons { get; init; }
    public readonly List<CardEntity> Learning { get; init; }
    public readonly List<CardEntity> Reviews { get; init; }
}

public record struct LessonReviewTake(int Lessons, int Reviews);