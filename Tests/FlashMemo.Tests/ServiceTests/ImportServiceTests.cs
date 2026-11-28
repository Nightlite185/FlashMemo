using System.Globalization;
using System.Windows.Documents;
using CsvHelper;
using FlashMemo.Helpers;
using FlashMemo.Model.Domain;
using FlashMemo.Model.Persistence;
using FlashMemo.Services;
using FlashMemo.Tests.Fakes.Model;
using FlashMemo.ViewModel.Bases;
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
    public Task MissingOrNewState_IgnoresOtherSchedulingFieldsAndPreservesMetadata(string? state)
        => Helpers.RunOnSta(async () =>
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
        XamlSerializer.GetPlainText(((StandardNote)card.Note).FrontContent).Should().Be("front");
        XamlSerializer.GetPlainText(((StandardNote)card.Note).BackContent).Should().Be("back");
    });

    [Theory]
    [InlineData("", LearningStage.I, 7)]
    [InlineData("I", LearningStage.I, 7)]
    [InlineData("II", LearningStage.II, 13)]
    [InlineData("III", LearningStage.III, 29)]
    public Task Learning_UsesStageAndTargetDeckInterval(string stage, LearningStage expectedStage, int minutes)
        => Helpers.RunOnSta(async () =>
    {
        var card = await Import(("State", "Learning"), ("Learning stage", stage),
            ("Interval days", "12"), ("Due date", "29/11/2026"));

        card.State.Should().Be(CardState.Learning);
        card.LearningStage.Should().Be(expectedStage);
        card.Interval.Should().Be(TimeSpan.FromMinutes(minutes));
        card.Due.Should().Be(new DateTime(2026, 11, 29));
    });

    [Fact]
    public Task Review_PreservesPositiveIntervalAndDueDateAndIgnoresLearningStage()
        => Helpers.RunOnSta(async () =>
    {
        var card = await Import(("State", "Review"), ("Learning stage", "II"),
            ("Interval days", "12"), ("Due date", "25/11/2026"));

        card.State.Should().Be(CardState.Review);
        card.LearningStage.Should().BeNull();
        card.Interval.Should().Be(TimeSpan.FromDays(12));
        card.Due.Should().Be(new DateTime(2026, 11, 25));
    });

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("-2")]
    public Task Review_WithoutPositiveInterval_UsesTargetDeckGraduationInterval(string? interval)
        => Helpers.RunOnSta(async () =>
    {
        var columns = new List<(string, string)> { ("State", "Review") };
        if (interval is not null)
            columns.Add(("Interval days", interval));

        var card = await Import(columns.ToArray());

        card.State.Should().Be(CardState.Review);
        card.LearningStage.Should().BeNull();
        card.Interval.Should().Be(TimeSpan.FromDays(4));
    });

    [Theory]
    [InlineData("Learning", CardState.Learning)]
    [InlineData("Review", CardState.Review)]
    public Task NonNewState_WithoutSchedulingColumns_IsDueNowAndCanBeReviewed(string state, CardState expectedState)
        => Helpers.RunOnSta(async () =>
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
    });

    [Fact]
    public Task ContentOnly_UsesNewCardDefaults() => Helpers.RunOnSta(async () =>
    {
        var card = await Import();

        card.State.Should().Be(CardState.New);
        card.LearningStage.Should().BeNull();
        card.Due.Should().BeNull();
        card.Interval.Should().Be(TimeSpan.Zero);
    });

    [Theory]
    [InlineData(FileFormat.csv)]
    [InlineData(FileFormat.txt)]
    public Task Import_PersistsXamlThatReviewAndEditorCanLoad(FileFormat format)
        => Helpers.RunOnSta(async () =>
    {
        const string front = "  Żółw 🐢, \"quoted\" & <Bold>literal</Bold>\r\nsecond line\n\nlast line  ";
        const string back = "<FlowDocument xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"><Paragraph>literal XAML</Paragraph></FlowDocument>\n日本語\tanswer";

        var card = await ImportFile(format, front, back);

        var note = card.Note.Should().BeOfType<StandardNote>().Subject;
        AssertLoadableContent(note.FrontContent, front);
        AssertLoadableContent(note.BackContent, back);
    });

    private Task<CardEntity> Import(params (string Header, string Value)[] columns)
        => ImportFile(FileFormat.csv, "front", "back", columns);

    private async Task<CardEntity> ImportFile(FileFormat format, string front, string back,
        params (string Header, string Value)[] columns)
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

        string path = Path.Combine(importDirectory.FullName, $"cards.{format}");
        if (format == FileFormat.csv)
        {
            using var writer = new StringWriter();
            using var csv = new CsvWriter(writer, CultureInfo.InvariantCulture);
            foreach (string header in new[] { "Front content", "Back content" }.Concat(columns.Select(c => c.Header)))
                csv.WriteField(header);
            csv.NextRecord();
            foreach (string value in new[] { front, back }.Concat(columns.Select(c => c.Value)))
                csv.WriteField(value);
            csv.NextRecord();
            csv.Flush();
            await File.WriteAllTextAsync(path, writer.ToString());
        }
        else
        {
            await File.WriteAllTextAsync(path, front + " - " + back);
        }

        var service = new ImportService(factory, Mock.Of<IDialogService>(), Helpers.GetSafetyNet(), new XamlNoteSerializer());

        bool success = format == FileFormat.csv
            ? await service.TryImportCsvAsync(path, deck)
            : await service.TryImportTxtAsync(path, " - ", NoteSeparator.SemiColon, deck);
        success.Should().BeTrue();

        await using var verificationDb = factory.CreateDbContext();
        return await verificationDb.Cards.Include(c => c.Note).SingleAsync();
    }

    private static void AssertLoadableContent(string xaml, string expected)
    {
        var document = XamlSerializer.FromXaml(xaml);
        new TextRange(document.ContentStart, document.ContentEnd).Text
            .Should().Be(expected.ReplaceLineEndings(Environment.NewLine) + Environment.NewLine);
    }

    public void Dispose()
    {
        factory.Dispose();
        importDirectory.Delete(recursive: true);
    }
}