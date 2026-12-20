using System.Text.Json;
using FlashMemo.Model;
using FlashMemo.Model.Domain;
using FlashMemo.Model.Persistence;
using FlashMemo.Repositories;
using FlashMemo.Services;
using FlashMemo.Tests.Fakes.Model;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace FlashMemo.Tests.ServiceTests;

public sealed class FlamePackageTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("FlashMemo-FlamePackageTests-");
    private readonly Mock<IDialogService> dialogs = new(MockBehavior.Strict);
    private readonly Mock<IUserRepo> users = new(MockBehavior.Strict);
    private string PackagePath => Path.Combine(directory.FullName, "profile.flamePKG");

    [Fact]
    public async Task ExportThenImport_PreservesSharedReferencesAndCycles()
    {
        using var source = new FakeDbFactory();
        using var destination = new FakeDbFactory();
        var sourceRepo = new UserRepo(source);
        var profile = CreateProfile("Shared references");
        profile.Tags.Add(new Tag { Name = "Shared tag" });
        profile.CardLogs.Add(new CardLog { Action = CardAction.Review });
        await sourceRepo.CreateNew(profile);

        (await CreateExporter(sourceRepo).TryExportFlame(profile.Id, PackagePath)).Should().BeTrue();

        using (var json = JsonDocument.Parse(await File.ReadAllTextAsync(PackagePath)))
        {
            var root = json.RootElement;
            var tag = root.GetProperty(nameof(UserEntity.Tags)).GetProperty("$values")[0];
            var log = root.GetProperty(nameof(UserEntity.CardLogs)).GetProperty("$values")[0];
            string? userReference = root.GetProperty("$id").GetString();
            tag.GetProperty(nameof(Tag.User)).GetProperty("$ref").GetString().Should().Be(userReference);
            log.GetProperty(nameof(CardLog.User)).GetProperty("$ref").GetString().Should().Be(userReference);
        }

        var importer = Helpers.CreateImportService(destination, dialogs.Object);
        var imported = await importer.TryDeserializeFlameAsync(PackagePath);

        imported.Should().NotBeNull();
        imported!.Tags.Should().ContainSingle().Which.User.Should().BeSameAs(imported);
        imported.CardLogs.Should().ContainSingle().Which.User.Should().BeSameAs(imported);

        var destinationRepo = new UserRepo(destination);
        (await destinationRepo.GetAllAsync()).Should().BeEmpty();
        (await importer.TryImportUserAsync(imported)).Should().BeTrue();

        var stored = await destinationRepo.GetWithEverything(imported.Id);
        stored.Name.Should().Be(profile.Name);
        stored.Tags.Should().ContainSingle().Which.Name.Should().Be("Shared tag");
        stored.CardLogs.Should().ContainSingle().Which.Action.Should().Be(CardAction.Review);
        dialogs.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ExportThenImport_PreservesStandardNotesAndCustomPresetValues()
    {
        const string front = """
            <FlowDocument xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><Paragraph><Bold>Question</Bold></Paragraph></FlowDocument>
            """;
        const string back = """
            <FlowDocument xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><Paragraph><Italic>Answer</Italic></Paragraph></FlowDocument>
            """;
        const string unhashedFront = """
            <FlowDocument xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><Paragraph>Unhashed card</Paragraph></FlowDocument>
            """;
        byte[] hash = [0x00, 0x7f, 0xff];
        using var source = new FakeDbFactory();
        using var destination = new FakeDbFactory();
        var sourceRepo = new UserRepo(source);
        var profile = CreateProfile("Notes and presets");
        var preset = new DeckOptionsEntity
        {
            Name = "Custom preset",
            Scheduling = new() { LearningStages = new(7, 13, 29), GoodMultiplier = 2.5 },
            DailyLimits = new() { Lessons = 17, Reviews = 63 },
            Sorting = new()
            {
                LessonsOrder = LessonOrder.LastModified,
                ReviewsOrder = ReviewOrder.Interval,
                ReviewsSortDir = SortingDirection.Descending,
                LessonsSortDir = SortingDirection.Descending,
                CardStateOrder = CardStateOrder.Mix
            }
        };
        profile.DeckOptionPresets.Add(preset);
        profile.Decks.Add(new Deck
        {
            Name = "Notes deck",
            Options = preset,
            Cards =
            [
                new()
                {
                    User = profile,
                    Note = new StandardNote { FrontContent = front, BackContent = back, HashedContent = hash }
                },
                new() { User = profile, Note = new StandardNote { FrontContent = unhashedFront, BackContent = back } }
            ]
        });
        await sourceRepo.CreateNew(profile);

        (await CreateExporter(sourceRepo).TryExportFlame(profile.Id, PackagePath)).Should().BeTrue();
        var importer = Helpers.CreateImportService(destination, dialogs.Object);
        var imported = await importer.TryDeserializeFlameAsync(PackagePath);

        imported.Should().NotBeNull();
        var deck = imported!.Decks.Should().ContainSingle().Which;
        deck.Cards.Should().HaveCount(2).And.OnlyContain(card => card.Note is StandardNote);
        var notes = deck.Cards.Select(card => (StandardNote)card.Note);
        var formattedNote = notes.Should().ContainSingle(note => note.FrontContent == front).Which;
        formattedNote.BackContent.Should().Be(back);
        formattedNote.HashedContent.Should().Equal(hash);
        var unhashedNote = notes.Should().ContainSingle(note => note.FrontContent == unhashedFront).Which;
        unhashedNote.BackContent.Should().Be(back);
        unhashedNote.HashedContent.Should().BeNull();

        var importedPreset = imported.DeckOptionPresets.Should().ContainSingle().Which;
        deck.Options.Should().BeSameAs(importedPreset);
        importedPreset.Name.Should().Be(preset.Name);
        importedPreset.Scheduling.LearningStages.Should().Be(new LearningStages(7, 13, 29));
        importedPreset.Scheduling.GoodMultiplier.Should().Be(2.5);
        importedPreset.DailyLimits.Should().BeEquivalentTo(preset.DailyLimits);
        importedPreset.Sorting.Should().BeEquivalentTo(preset.Sorting);
        (await importer.TryImportUserAsync(imported)).Should().BeTrue();
        dialogs.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Import_WhenSaveFails_RollsBackTheProfileAndItsRelatedRows()
    {
        using var destination = new FakeDbFactory();
        var original = CreateProfile("Existing profile");
        original.Tags.Add(new Tag { Name = "Existing tag" });
        await new UserRepo(destination).CreateNew(original);
        var profile = CreateProfile("Failed import");
        profile.Tags.Add(new Tag { Name = "New tag" });
        profile.Tags.Add(new Tag { Name = "Duplicate" });
        profile.Tags.Add(new Tag { Name = "Duplicate" });
        profile.CardLogs.Add(new CardLog { Action = CardAction.Review });
        dialogs.Setup(service => service.ShowError(It.Is<string>(message => message.Contains("persist the imported user")),
            "Error", DialogButtons.OK)).Returns(DialogResult.OK);

        var importer = Helpers.CreateImportService(destination, dialogs.Object);
        (await importer.TryImportUserAsync(profile)).Should().BeFalse();

        await using var verify = destination.CreateDbContext();
        (await verify.Users.Select(user => user.Name).ToArrayAsync()).Should().Equal(original.Name);
        (await verify.Tags.Select(tag => tag.Name).ToArrayAsync()).Should().Equal("Existing tag");
        (await verify.CardLogs.ToArrayAsync()).Should().BeEmpty();
        dialogs.VerifyAll();
        dialogs.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ExportThenImport_ExcludesTheLastSessionCache()
    {
        using var source = new FakeDbFactory();
        using var destination = new FakeDbFactory();
        var sourceRepo = new UserRepo(source);
        var profile = await sourceRepo.CreateNew(CreateProfile("Profile with session"));
        await using (var db = source.CreateDbContext())
        {
            db.UserSessionCaches.Add(new UserSessionCache
            {
                UserId = profile.Id,
                LastFilters = Filters.GetEmpty(profile.Id)
            });
            await db.SaveChangesAsync();
        }

        (await CreateExporter(sourceRepo).TryExportFlame(profile.Id, PackagePath)).Should().BeTrue();
        (await File.ReadAllTextAsync(PackagePath)).Should().NotContain("\"LastFilters\"");
        var importer = Helpers.CreateImportService(destination, dialogs.Object);
        var imported = await importer.TryDeserializeFlameAsync(PackagePath);
        imported.Should().NotBeNull();
        (await importer.TryImportUserAsync(imported!)).Should().BeTrue();

        await using var restoredDb = destination.CreateDbContext();
        (await restoredDb.Users.CountAsync()).Should().Be(1);
        (await restoredDb.UserSessionCaches.CountAsync()).Should().Be(0);
        await using var sourceDb = source.CreateDbContext();
        var cache = await sourceDb.UserSessionCaches.SingleAsync();
        cache.UserId.Should().Be(profile.Id);
        cache.LastFilters.Should().NotBeNull();
        dialogs.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Export_WhenReplacementIsShorter_WritesOneCompletePackage()
    {
        var original = CreateProfile(new string('x', 1024));
        var replacement = CreateProfile("Short name");
        users.SetupSequence(repo => repo.GetWithEverything(7))
            .ReturnsAsync(original)
            .ReturnsAsync(replacement);
        AllowOverwrite(DialogResult.Yes);
        var exporter = CreateExporter(users.Object);

        (await exporter.TryExportFlame(7, PackagePath)).Should().BeTrue();
        long originalSize = new FileInfo(PackagePath).Length;
        (await exporter.TryExportFlame(7, PackagePath)).Should().BeTrue();

        new FileInfo(PackagePath).Length.Should().BeLessThan(originalSize);
        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(PackagePath));
        json.RootElement.GetProperty(nameof(UserEntity.Name)).GetString().Should().Be(replacement.Name);
        directory.GetFiles().Should().ContainSingle(file => file.FullName == PackagePath);
    }

    [Fact]
    public async Task Export_WhenOverwriteIsDeclined_KeepsTheExistingBackup()
    {
        const string backup = "previous backup";
        await File.WriteAllTextAsync(PackagePath, backup);
        AllowOverwrite(DialogResult.No);

        (await CreateExporter(users.Object).TryExportFlame(7, PackagePath)).Should().BeFalse();

        (await File.ReadAllTextAsync(PackagePath)).Should().Be(backup);
        directory.GetFiles().Should().ContainSingle(file => file.FullName == PackagePath);
        users.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Export_WhenSerializationFails_KeepsTheExistingBackupAndDeletesTheTemporaryFile()
    {
        const string backup = "previous backup";
        await File.WriteAllTextAsync(PackagePath, backup);
        AllowOverwrite(DialogResult.Yes);
        dialogs.Setup(service => service.ShowError(It.IsAny<string>(), "Error", DialogButtons.OK))
            .Returns(DialogResult.OK);

        // Fill the JSON buffer before the non-finite multiplier makes serialization fail.
        var profile = CreateProfile(new string('x', 64 * 1024));
        profile.DeckOptionPresets.Add(new DeckOptionsEntity
        {
            Name = "Invalid preset",
            Scheduling = new DeckOptionsEntity.SchedulingOpt { GoodMultiplier = double.NaN }
        });
        users.Setup(repo => repo.GetWithEverything(7)).ReturnsAsync(profile);

        (await CreateExporter(users.Object).TryExportFlame(7, PackagePath)).Should().BeFalse();

        (await File.ReadAllTextAsync(PackagePath)).Should().Be(backup);
        directory.GetFiles().Should().ContainSingle(file => file.FullName == PackagePath);
        dialogs.Verify(service => service.ShowError(It.IsAny<string>(), "Error", DialogButtons.OK), Times.Once);
    }

    private static UserEntity CreateProfile(string name)
    {
        var profile = UserEntity.Create(name);
        profile.Decks = [];
        profile.DeckOptionPresets = [];
        profile.Tags = [];
        profile.CardLogs = [];
        return profile;
    }

    private ExportService CreateExporter(IUserRepo repo)
        => new(new XamlNoteSerializer(), Mock.Of<ICardQueryService>(), dialogs.Object,
            Helpers.GetSafetyNet(dialogs.Object), repo);

    private void AllowOverwrite(DialogResult answer)
        => dialogs.Setup(service => service.ShowWarning(It.IsAny<string>(), "Overwrite?", DialogButtons.YesNo))
            .Returns(answer);

    public void Dispose() => directory.Delete(recursive: true);
}