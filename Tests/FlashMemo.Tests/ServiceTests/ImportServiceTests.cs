using FlashMemo.Model.Domain;
using FlashMemo.Model.Persistence;
using FlashMemo.Services;
using FlashMemo.Tests.Fakes.Model;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace FlashMemo.Tests.ServiceTests;

public sealed class ImportServiceTests : IDisposable
{
    private readonly FakeDbFactory factory = new();
    private readonly DirectoryInfo importDirectory = Directory.CreateTempSubdirectory("FlashMemo-ImportTests-");

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("N/A")]
    [InlineData("New")]
    public async Task MissingOrNewState_IgnoresOtherSchedulingFieldsAndPreservesMetadata(string? state)
    {
        var columns = new List<(string, string)>
        {
            ("Due date", "29/11/2026"), ("Interval days", "12"), ("Learning stage", "II"),
            ("Suspended?", "True"), ("Buried?", "True"), ("Created date", "01/09/2026"),
            ("Last modified", "01/10/2026"), ("Last reviewed", "25/11/2026")
        };
        if (state is not null)
            columns.Add(("State", state));

        var card = await Import(columns.ToArray());

        card.State.Should().Be(CardState.New);
        card.LearningStage.Should().BeNull();
        card.Due.Should().BeNull();
        card.Interval.Should().Be(TimeSpan.Zero);
        card.IsSuspended.Should().BeTrue();
        card.IsBuried.Should().BeTrue();
        card.Created.Should().Be(new DateTime(2026, 9, 1));
        card.LastModified.Should().Be(new DateTime(2026, 10, 1));
        card.LastReviewed.Should().Be(new DateTime(2026, 11, 25));
        ((StandardNote)card.Note).FrontContent.Should().Be("front");
        ((StandardNote)card.Note).BackContent.Should().Be("back");
    }

    [Theory]
    [InlineData("", LearningStage.I, 7)]
    [InlineData("I", LearningStage.I, 7)]
    [InlineData("II", LearningStage.II, 13)]
    [InlineData("III", LearningStage.III, 29)]
    public async Task Learning_UsesStageAndTargetDeckInterval(string stage, LearningStage expectedStage, int minutes)
    {
        var card = await Import(("State", "Learning"), ("Learning stage", stage),
            ("Interval days", "12"), ("Due date", "29/11/2026"));

        card.State.Should().Be(CardState.Learning);
        card.LearningStage.Should().Be(expectedStage);
        card.Interval.Should().Be(TimeSpan.FromMinutes(minutes));
        card.Due.Should().Be(new DateTime(2026, 11, 29));
    }

    [Fact]
    public async Task Review_PreservesPositiveIntervalAndDueDateAndIgnoresLearningStage()
    {
        var card = await Import(("State", "Review"), ("Learning stage", "II"),
            ("Interval days", "12"), ("Due date", "25/11/2026"));

        card.State.Should().Be(CardState.Review);
        card.LearningStage.Should().BeNull();
        card.Interval.Should().Be(TimeSpan.FromDays(12));
        card.Due.Should().Be(new DateTime(2026, 11, 25));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("-2")]
    public async Task Review_WithoutPositiveInterval_UsesTargetDeckGraduationInterval(string? interval)
    {
        var columns = new List<(string, string)> { ("State", "Review") };
        if (interval is not null)
            columns.Add(("Interval days", interval));

        var card = await Import(columns.ToArray());

        card.State.Should().Be(CardState.Review);
        card.LearningStage.Should().BeNull();
        card.Interval.Should().Be(TimeSpan.FromDays(4));
    }

    [Theory]
    [InlineData("Learning", CardState.Learning)]
    [InlineData("Review", CardState.Review)]
    public async Task NonNewState_WithoutSchedulingColumns_IsDueNowAndCanBeReviewed(string state, CardState expectedState)
    {
        var before = DateTime.Now;

        var card = await Import(("State", state));

        card.State.Should().Be(expectedState);
        card.Interval.Should().BeGreaterThan(TimeSpan.Zero);
        card.Due.Should().BeOnOrAfter(before).And.BeOnOrBefore(DateTime.Now);

        var reviewCard = Helpers.GetMapper().Map<Card>(card);
        var schedule = new ScheduleInfo(TimeSpan.FromDays(1), CardState.Review, null);
        Action review = () => reviewCard.Review(schedule);
        review.Should().NotThrow();
    }

    [Fact]
    public async Task ContentOnly_UsesNewCardDefaults()
    {
        var card = await Import();

        card.State.Should().Be(CardState.New);
        card.LearningStage.Should().BeNull();
        card.Due.Should().BeNull();
        card.Interval.Should().Be(TimeSpan.Zero);
    }

    private async Task<CardEntity> Import(params (string Header, string Value)[] columns)
    {
        await new TestsDbSeeder(factory).SeedDefault();
        var user = new TestsDbSeeder(factory).SeedUser();
        var preset = DeckOptions.CreateNew("Import preset", user.Id) with
        {
            Scheduling = DeckOptions.SchedulingOpt.Default with
            {
                LearningStages = new LearningStages(7, 13, 29),
                GraduateDayCount = 4
            }
        };
        var options = Helpers.GetMapper().Map<DeckOptionsEntity>(preset);
        var deck = new Deck { Name = "Import deck", UserId = user.Id, Options = options };
        await using (var db = factory.CreateDbContext())
        {
            db.Decks.Add(deck);
            await db.SaveChangesAsync();
        }

        string path = Path.Combine(importDirectory.FullName, "cards.csv");
        string headers = string.Join(",", new[] { "Front content", "Back content" }.Concat(columns.Select(c => c.Header)));
        string values = string.Join(",", new[] { "front", "back" }.Concat(columns.Select(c => c.Value)));
        await File.WriteAllTextAsync(path, headers + "\r\n" + values + "\r\n");
        var service = new ImportService(factory, Mock.Of<IDialogService>(), Helpers.GetSafetyNet());

        (await service.TryImportCsvAsync(path, deck)).Should().BeTrue();

        await using var verificationDb = factory.CreateDbContext();
        return await verificationDb.Cards.Include(c => c.Note).SingleAsync();
    }

    public void Dispose()
    {
        factory.Dispose();
        importDirectory.Delete(recursive: true);
    }
}