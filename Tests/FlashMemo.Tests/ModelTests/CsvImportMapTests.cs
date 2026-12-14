using System.Globalization;
using CsvHelper;
using CsvHelper.TypeConversion;
using FlashMemo.Helpers;
using FlashMemo.Model.Domain;
using FlashMemo.Model.Persistence;
using FlashMemo.Services;
using FluentAssertions;
using Moq;

namespace FlashMemo.Tests.ModelTests;

public class CsvImportMapTests : IDisposable
{
    private DirectoryInfo? exportDirectory;

    [Theory]
    [InlineData("en-US", "en-US", false)]
    [InlineData("en-US", "de-DE", true)]
    [InlineData("de-DE", "en-US", true)]
    [InlineData("th-TH", "en-US", true)]
    public async Task ExportedColumns_AreReadIntoTypedPropertiesAcrossCultures(
        string exportCulture, string importCulture, bool hasHistory)
    {
        var originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(exportCulture);
            var card = new CardEntity
            {
                DeckId = 2,
                Deck = new Deck { Id = 2, Name = "Child" },
                Note = StandardNote.CreateHashless("Quoted \"front\", text\nnext line", "N/A"),
                Tags = [new Tag { Name = "first" }, new Tag { Name = "second" }],
                Due = hasHistory ? new DateTime(2026, 10, 29) : null,
                Interval = hasHistory ? TimeSpan.FromMinutes(12) : TimeSpan.FromDays(12),
                State = hasHistory ? CardState.Learning : CardState.New,
                IsSuspended = true,
                IsBuried = false,
                LearningStage = hasHistory ? LearningStage.II : null,
                Created = new DateTime(2026, 9, 1),
                LastModified = hasHistory ? new DateTime(2026, 10, 26) : null,
                LastReviewed = hasHistory ? new DateTime(2026, 10, 25) : null
            };
            CardEntity[] cards = [card];
            var serializer = new Mock<INoteSerializer>();
            serializer.Setup(service => service.Serialize(cards)).Returns(new[] { (card, card.Note) });
            CsvExportColumn[] columns =
            [
                new("Front content", dto => dto.FrontContent), new("Back content", dto => dto.BackContent),
                new("Deck", dto => dto.Deck), new("Due date", dto => dto.DueDate),
                new("Tags", dto => dto.Tags), new("Interval days", dto => dto.IntervalDays),
                new("State", dto => dto.State), new("Suspended?", dto => dto.IsSuspended),
                new("Buried?", dto => dto.IsBuried), new("Learning stage", dto => dto.LearningStage),
                new("Created date", dto => dto.CreatedDate), new("Last modified", dto => dto.LastModifiedDate),
                new("Last reviewed", dto => dto.LastReviewedDate)
            ];
            exportDirectory = Directory.CreateTempSubdirectory("FlashMemo-CsvImportMapTests-");
            string path = Path.Combine(exportDirectory.FullName, "cards.csv");
            var exporter = Helpers.CreateExportService(serializer.Object, cards);
            (await exporter.TryExportCsvAsync(path, 7, [], [], columns)).Should().Be(1);

            string content = await File.ReadAllTextAsync(path);
            content.Should().Contain(",01/09/2026,");
            if (hasHistory)
                content.Should().Contain(",29/10/2026,").And.Contain(",26/10/2026,25/10/2026");

            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(importCulture);
            var row = Read(content).Should().ContainSingle().Subject;

            row.FrontContent.Should().Be(((StandardNote)card.Note).FrontContent);
            row.BackContent.Should().Be("N/A");
            row.Tags.Should().Equal("first", "second");
            row.Due.Should().Be(card.Due);
            row.Interval.Should().Be(card.State == CardState.Learning ? null : card.Interval);
            row.State.Should().Be(card.State);
            row.IsSuspended.Should().BeTrue();
            row.IsBuried.Should().BeFalse();
            row.LearningStage.Should().Be(card.LearningStage);
            row.Created.Should().Be(card.Created);
            row.LastModified.Should().Be(card.LastModified);
            row.LastReviewed.Should().Be(card.LastReviewed);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }

    [Fact]
    public void ExportedTags_TrimLegacyNamesAndKeepInternalSpaces()
    {
        var card = new CardEntity
        {
            Tags = [new Tag { Name = " biology class " }, new Tag { Name = " lab  notes " }]
        };
        var note = StandardNote.CreateHashless("front", "back");

        var exported = new CsvExportDTO(card, note, "Deck");

        exported.Tags.Should().Be("biology class,lab  notes");
        card.Tags.Select(tag => tag.Name).Should().Equal(" biology class ", " lab  notes ");
    }

    [Fact]
    public void RequiredColumnsOnly_LeaveOptionalPropertiesNull()
    {
        var row = Read("Back content,Front content\r\nback,front\r\n")
            .Should().ContainSingle().Subject;

        row.Should().BeEquivalentTo(new CsvImportDTO { FrontContent = "front", BackContent = "back" });
    }

    [Theory]
    [InlineData("")]
    [InlineData("N/A")]
    public void EmptyOrUnavailableMetadata_IsReadAsNull(string value)
    {
        string content = "Front content,Back content,Due date,Interval days,State,Suspended?,Buried?,"
            + "Learning stage,Created date,Last modified,Last reviewed\r\n"
            + "front,back," + string.Join(",", Enumerable.Repeat(value, 9)) + "\r\n";

        var row = Read(content).Should().ContainSingle().Subject;

        row.Should().BeEquivalentTo(new CsvImportDTO { FrontContent = "front", BackContent = "back" });
    }

    [Theory]
    [InlineData("Front content")]
    [InlineData("Back content")]
    public void MissingContentColumn_IsRejected(string onlyColumn)
    {
        Action read = () => Read($"{onlyColumn}\r\ncontent\r\n");

        read.Should().Throw<HeaderValidationException>();
    }

    [Theory]
    [InlineData("Due date", "31/02/2026")]
    [InlineData("Due date", "12.05.2026")]
    [InlineData("Due date", "12-05-2026")]
    [InlineData("Interval days", "not-a-duration")]
    [InlineData("State", "Unknown")]
    [InlineData("Suspended?", "not-a-boolean")]
    [InlineData("Learning stage", "Unknown")]
    public void InvalidTypedMetadata_IsRejected(string column, string value)
    {
        Action read = () => Read($"Front content,Back content,{column}\r\nfront,back,{value}\r\n");

        read.Should().Throw<TypeConverterException>();
    }

    [Theory]
    [InlineData("first,second")]
    [InlineData("first, second")]
    [InlineData(" first , second ,, ")]
    [InlineData("\tfirst\u00A0,\r\nsecond\t")]
    public void Tags_AreSplitAndTrimmed(string value)
    {
        var row = Read($"Front content,Back content,Tags\r\nfront,back,\"{value}\"\r\n")
            .Should().ContainSingle().Subject;

        row.Tags.Should().Equal("first", "second");
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("\t,\r\n,\u00A0")]
    public void EmptyTags_AreReadAsAnEmptyArray(string value)
    {
        var row = Read($"Front content,Back content,Tags\r\nfront,back,\"{value}\"\r\n")
            .Should().ContainSingle().Subject;

        row.Tags.Should().BeEmpty();
    }

    public void Dispose() => exportDirectory?.Delete(recursive: true);

    private static List<CsvImportDTO> Read(string content)
    {
        using var reader = new StringReader(content);
        using var csv = new CsvReader(reader, CultureInfo.InvariantCulture);
        csv.Context.RegisterClassMap<CsvImportMap>();
        return csv.GetRecords<CsvImportDTO>().ToList();
    }
}