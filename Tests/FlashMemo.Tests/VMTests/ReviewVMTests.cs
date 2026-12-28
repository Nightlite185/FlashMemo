using FlashMemo.Model.Domain;
using FlashMemo.Model.Persistence;
using FlashMemo.Repositories;
using FlashMemo.Services;
using FlashMemo.Tests.Fakes.Model;
using FlashMemo.ViewModel.Factories;
using FlashMemo.ViewModel.Windows;
using FlashMemo.ViewModel.Wrappers;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.EntityFrameworkCore;
using Moq.AutoMock;

namespace FlashMemo.Tests.VMTests;

public class ReviewVMTests: IDisposable
{
    #region private things
    private readonly VMEventBus eventBus = new();
    private IDeckMeta deck = null!;
    private readonly FakeDbFactory factory = new();
    private async Task<ReviewVM> Init(bool seedCards = true)
    {
        const long userId = 7L;

        var seeder = new TestsDbSeeder(factory);
        var mocker = new AutoMocker();

        await seeder.SeedDefault();
        seeder.SeedUser();
        deck = seeder.SeedDeck();

        if (seedCards)
            SeedCards(deck);
        var mapper = Helpers.GetMapper();
        UserOptionsService userOptS = new(factory);
        DeckOptionsService deckOptS = new(factory, mapper);
        CountingService counter = new(factory, deckOptS, userOptS);

        var net = Helpers.GetSafetyNet();
        mocker.Use<IVMEventBus>(eventBus)
            .Use<IDeckOptionsService>(deckOptS)
            .Use<IUserOptionsService>(userOptS)
            .Use<ICardRepo>(new CardRepo(factory))
            .Use<ICardService>(new CardService(factory, mapper, NullLogger<CardService>.Instance))
            .Use<ICardQueryService>(new CardQueryService(factory, counter, userOptS, net))
            .Use(mapper)
            .Use(net);

        var vmf = mocker.CreateInstance<ReviewVMF>();
        var vm = await vmf.TryCreateAsync(userId, deck);
        vm.Should().NotBeNull();
        return vm!;
    }
    
    ///<summary>Seeds one of each state; 1 review, 1 new, and 1 learning.</summary>
    private void SeedCards(IDeckMeta deck)
    {
        var db = factory.CreateDbContext();
        var newCard = CardEntity.CreateNew(StandardNote.CreateHashless("", ""), deck, []);
        newCard.Id = 1;
        
        var reviewCard = new CardEntity()
        {
            State = CardState.Review,
            Due = DateTime.Today.AddDays(-1),
            DeckId = 7,
            UserId = 7,
            Id = 2,
            Interval = TimeSpan.FromDays(2),
            Note = StandardNote.CreateHashless("", ""),
        };

        var learningCard = new CardEntity()
        {
            State = CardState.Learning,
            Due = DateTime.Now.AddMinutes(-5),
            DeckId = 7,
            UserId = 7,
            Id = 3,
            LearningStage = LearningStage.I,
            Interval = DeckOptions.SchedulingOpt.DefLearningStages.I,
            Note = StandardNote.CreateHashless("", ""),
        };

        db.Cards.AddRange(
            newCard, 
            reviewCard, 
            learningCard);

        db.SaveChanges();
    }
    private static void CompareCount(ReviewVM vm, CardsCount expected)
    {
        vm.CardsCount.Should().BeEquivalentTo(expected, opt => 
        opt.ComparingByMembers<CardsCount>());
    }
    private static async Task AnswerGood(ReviewVM vm)
    {
        vm.RevealAnswerCommand.Execute(null);
        await vm.GoodAnswerCommand.ExecuteAsync(null);
    }
    private static async Task AnswerEasy(ReviewVM vm)
    {
        vm.RevealAnswerCommand.Execute(null);
        await vm.EasyAnswerCommand.ExecuteAsync(null);
    }
    #endregion

    [Fact] public async Task LoadsCardsWithCorrectOrderAndCount()
    {
        var vm = await Init();

        var DbCards = factory.CreateDbContext()
            .Cards.Include(card => card.Deck).Include(card => card.Tags).ToDictionary(c => c.State);

        var card1 = vm.CurrentCard?.SavedEntity;
        var card2 = vm.activeCards.Pop().SavedEntity;
        var card3 = vm.activeCards.Pop().SavedEntity;

        // according to card-by-state order from default deckOptions,
        // cards in vm's stack should be in following order:
        // 1. Learning, 2. Review, 3. Lessons

        // we are checking order and deep equality in the same time.
        card1.Should().BeEquivalentTo(DbCards[CardState.Learning], options => options.Excluding(card => card.Deck));
        card2.Should().BeEquivalentTo(DbCards[CardState.Review], options => options.Excluding(card => card.Deck));
        card3.Should().BeEquivalentTo(DbCards[CardState.New], options => options.Excluding(card => card.Deck));
        new[] { card1!, card2, card3 }.Should().OnlyContain(card => card.Deck.Id == deck.Id && card.Deck.Name == deck.Name);

        vm.CardsCount.Should().BeEquivalentTo(new CardsCount()
            {Learning = 1, Lessons  = 1, Reviews = 1}, 
            opt => opt.ComparingByMembers<CardsCount>());
    }

    [Fact] public async Task ReviewsCardAndSavesCorrectly()
    {
        var vm = await Init();
        var card = vm.CurrentCard;

        card.Should().NotBeNull();

        var expectedSchedule = Scheduler.GetSchedule(
            card, DeckOptions.SchedulingOpt.Default, 
            UserOptions.CreateDefault(), Answers.Good);

        var expectedCard = new CardEntity()
        {
            State = expectedSchedule.State,
            LearningStage = expectedSchedule.LearningStage,
            Interval = expectedSchedule.Interval,
        };

        await AnswerGood(vm);

        var db = factory.CreateDbContext();

        var result = db.Cards.Where(c =>
            c.State == CardState.Learning)
            .Single();

        result.Should().BeEquivalentTo(expectedCard, opt => opt
            .Including(c => c.State)
            .Including(c => c.LearningStage)
            .Including(c => c.Interval));

        result.LastReviewed.Should().NotBeNull();
        result.LastReviewed.Value.Date.Should().Be(DateTime.Today);
    }

    [Fact] public async Task KeepsCorrectCountThroughoutSession()
    {
        var vm = await Init();

        // we have 1 learning, 1 review, 1 lesson in this exact order.

        var count1 = new CardsCount()
        { Learning = 1, Lessons = 1, Reviews = 1};

        var count2 = new CardsCount()
        { Learning = 1, Lessons = 1, Reviews = 0};

        var count3 = new CardsCount()
        { Learning = 1, Lessons = 0, Reviews = 0};

        var emptyCount4 = new CardsCount()
        { Learning = 0, Lessons = 0, Reviews = 0};

        vm.InitialCount.Should().Be(3);

        // good on learning I -> goes to learning pool (count should include it).
        await AnswerGood(vm);
        CompareCount(vm, count1);
        vm.ReviewedCount.Should().Be(0);

        // good on review -> out of the session.
        await AnswerGood(vm);
        CompareCount(vm, count2);
        vm.ReviewedCount.Should().Be(1);

        // easy on new -> out of the session.
        await AnswerEasy(vm);
        CompareCount(vm, count3);
        vm.ReviewedCount.Should().Be(2);

        // now only card left is the one from learning pool,
        // that should be popped early bc its the last one.
        await AnswerEasy(vm);
        CompareCount(vm, emptyCount4);
        vm.ReviewedCount.Should().Be(3);

        vm.IsSessionFinished.Should().BeTrue();
    }

    [Fact] public async Task LoadingEmptyDeck_HandledAndSessionFinished()
    {
        var vm = await Init(seedCards: false);

        vm.CurrentCard.Should().BeNull();
        vm.IsSessionFinished.Should().BeTrue();
    }
    
    [Fact] public async Task GracefullyHandlesDeletedCard()
    {
        var vm = await Init();

        var expectedCount = new CardsCount()
            {Learning = 0, Lessons = 1, Reviews = 1};

        CardVM forDeletion = vm.CurrentCard!;

        var db = factory.CreateDbContext();
        db.Cards.Where(c => c.Id == forDeletion.Id)
            .ExecuteDelete();

        await vm.ReloadDomain(eventBus);

        forDeletion.IsInvalid.Should().BeTrue();
        vm.CurrentCard.Should().NotBeNull();
        vm.CurrentCard.Id.Should().NotBe(forDeletion.Id);
        
        CompareCount(vm, expectedCount);
        vm.ReviewedCount.Should().Be(0);
        vm.InitialCount.Should().Be(2);
    }
    
    [Fact] public async Task NoReactionForNewCardAddedDuringSession()
    {
        var vm = await Init();

        int initialCount = vm.InitialCount;

        await AnswerEasy(vm);
        await AnswerEasy(vm);

        var db = factory.CreateDbContext();

        db.Cards.Add(
            CardEntity.CreateNew(
                StandardNote.CreateHashless("", ""),
                deck, []));

        db.SaveChanges();

        await vm.ReloadDomain(eventBus);

        // empty cuz we reviewed twice, and 3rd is already popped as current card.
        vm.activeCards.Should().BeEmpty();
        vm.CurrentCard.Should().NotBeNull();
        
        CompareCount(vm, new CardsCount()
            {Lessons = 1, Reviews = 0, Learning = 0});

        vm.InitialCount.Should().Be(initialCount);
        vm.ReviewedCount.Should().Be(2);
    }
    public void Dispose()
    {
        factory.Dispose();
    }
}