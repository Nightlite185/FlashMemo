using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Threading;
using FlashMemo.Helpers;
using FlashMemo.Model;
using FlashMemo.Model.Domain;
using FlashMemo.Model.Persistence;
using FlashMemo.Repositories;
using FlashMemo.Services;
using FlashMemo.Tests.Fakes.Model;
using FlashMemo.ViewModel.Wrappers;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace FlashMemo.Tests.ServiceTests;

public sealed class FlamePackageTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("FlashMemo-FlamePackageTests-");
    private readonly Mock<IDialogService> dialogs = new(MockBehavior.Strict);
    private readonly Mock<IUserRepo> users = new(MockBehavior.Strict);
    private readonly Mock<ILastSessionService> session = new();
    private string PackagePath => Path.Combine(directory.FullName, "profile.flamePKG");

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Transfer_ValidatesOffDispatcherAndShowsErrorsOnDispatcher(bool export) => Helpers.RunOnSta(async () =>
    {
        var dispatcher = Dispatcher.CurrentDispatcher;
        var validationStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseValidation = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var profile = CreateProfile("Invalid profile");
        profile.Id = 1;

        var logs = new Mock<ICollection<CardLog>>(MockBehavior.Strict);
        IEnumerable<CardLog> invalidLogs = [new CardLog()];
        logs.Setup(collection => collection.GetEnumerator()).Returns(() =>
        {
            bool isBackground = !dispatcher.CheckAccess();
            validationStarted.TrySetResult(isBackground);
            // Let inline validation finish so a regression fails the assertion below.
            if (isBackground)
                releaseValidation.Task.GetAwaiter().GetResult();

            return invalidLogs.GetEnumerator();
        });
        profile.CardLogs = logs.Object;

        const string error = "The profile contains missing or duplicate entity IDs.";
        dialogs.Setup(service => service.ShowError(error, "Error", DialogButtons.OK))
            .Callback(() => dispatcher.VerifyAccess())
            .Returns(DialogResult.OK);
        users.Setup(service => service.GetWithEverything(profile.Id)).ReturnsAsync(profile);
        var database = new Mock<IDbContextFactory<AppDbContext>>(MockBehavior.Strict);
        var importer = Helpers.CreateImportService(database.Object, dialogs.Object);
        var exporter = CreateExporter(users.Object);

        Task<bool> transfer = export
            ? exporter.TryExportFlame(profile.Id, PackagePath)
            : importer.TryImportUserAsync(profile);
        try
        {
            (await validationStarted.Task.WaitAsync(TimeSpan.FromSeconds(10))).Should().BeTrue();
            await dispatcher.InvokeAsync(() => transfer.IsCompleted.Should().BeFalse());
        }
        finally
        {
            releaseValidation.TrySetResult();
        }

        (await transfer).Should().BeFalse();
        dialogs.VerifyAll();
        dialogs.VerifyNoOtherCalls();
        database.VerifyNoOtherCalls();
        File.Exists(PackagePath).Should().BeFalse();
    });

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

        using (var json = await ReadPackageJsonAsync())
        {
            var root = json.RootElement;
            var tag = root.GetProperty(nameof(UserEntity.Tags)).GetProperty("$values")[0];
            var log = root.GetProperty(nameof(UserEntity.CardLogs)).GetProperty("$values")[0];
            string? userReference = root.GetProperty("$id").GetString();
            tag.GetProperty(nameof(Tag.User)).GetProperty("$ref").GetString().Should().Be(userReference);
            log.GetProperty(nameof(CardLog.User)).GetProperty("$ref").GetString().Should().Be(userReference);
        }

        var importer = Helpers.CreateImportService(destination, dialogs.Object);
        var imported = await importer.TryReadFlameAsync(PackagePath);

        imported.Should().NotBeNull();
        imported!.Tags.Should().ContainSingle().Which.User.Should().BeSameAs(imported);
        imported.CardLogs.Should().ContainSingle().Which.User.Should().BeSameAs(imported);

        var destinationRepo = new UserRepo(destination);
        (await destinationRepo.GetAllAsync()).Should().BeEmpty();
        await AssertImportSucceeds(destination, imported);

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
        var imported = await importer.TryReadFlameAsync(PackagePath);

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
        await AssertImportSucceeds(destination, imported);
        dialogs.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ExportThenImport_IntoSameDatabase_GeneratesNewUserTagAndPresetIds()
    {
        using var database = new FakeDbFactory();
        await new TestsDbSeeder(database).SeedDefault();
        var repo = new UserRepo(database);
        var original = CreateProfile("Original profile");
        original.Tags.Add(new Tag { Name = "Unused tag" });
        original.DeckOptionPresets.Add(CreateCustomPreset());
        await repo.CreateNew(original);

        var imported = await ReadProfileCopy(database, repo, original);
        await AssertImportSucceeds(database, imported);

        imported.Id.Should().BePositive().And.NotBe(original.Id);
        var stored = await repo.GetWithEverything(imported.Id);
        var tag = stored.Tags.Should().ContainSingle().Which;
        tag.Id.Should().BePositive().And.NotBe(original.Tags.Single().Id);
        tag.UserId.Should().Be(stored.Id);
        var preset = stored.DeckOptionPresets.Should().ContainSingle().Which;
        preset.Id.Should().BePositive().And.NotBe(original.DeckOptionPresets.Single().Id);
        preset.UserId.Should().Be(stored.Id);
        (await repo.GetAllAsync()).Should().HaveCount(2);
        dialogs.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ExportThenImport_IntoSameDatabase_GeneratesNewIdForLogWithoutCard()
    {
        using var database = new FakeDbFactory();
        var repo = new UserRepo(database);
        var original = CreateProfile("Original profile");
        original.CardLogs.Add(new CardLog { Action = CardAction.Review });
        await repo.CreateNew(original);

        var imported = await ReadProfileCopy(database, repo, original);
        await AssertImportSucceeds(database, imported);

        var stored = await repo.GetWithEverything(imported.Id);
        var log = stored.CardLogs.Should().ContainSingle().Which;
        log.Id.Should().BePositive().And.NotBe(original.CardLogs.Single().Id);
        log.UserId.Should().Be(stored.Id);
        log.CardId.Should().BeNull();
        dialogs.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ExportThenImport_IntoSameDatabase_ReusesDefaultPreset()
    {
        using var database = new FakeDbFactory();
        await new TestsDbSeeder(database).SeedDefault();
        var repo = new UserRepo(database);
        var original = CreateProfile("Original profile");
        original.Decks.Add(Deck.CreateNew("Default deck", original.Id, null));
        await repo.CreateNew(original);

        var imported = await ReadProfileCopy(database, repo, original);
        await AssertImportSucceeds(database, imported);

        var stored = await repo.GetWithEverything(imported.Id);
        var deck = stored.Decks.Should().ContainSingle().Which;
        deck.Id.Should().BePositive().And.NotBe(original.Decks.Single().Id);
        deck.UserId.Should().Be(stored.Id);
        deck.ParentDeckId.Should().BeNull();
        deck.OptionsId.Should().Be(DeckOptions.DefaultId);
        stored.DeckOptionPresets.Should().BeEmpty();
        await using var verify = database.CreateDbContext();
        (await verify.DeckOptions.CountAsync()).Should().Be(1);
        dialogs.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExportThenImport_IntoSameDatabase_GeneratesIdsAndForeignKeysForEntireCollection(bool usesDefaultPreset)
    {
        using var database = new FakeDbFactory();
        await new TestsDbSeeder(database).SeedDefault();
        var repo = new UserRepo(database);
        var original = CreateProfile("Original collection");
        original.Options = original.Options with { DayStartOffset = 5, ShowReviewTimer = true };
        var preset = CreateCustomPreset();
        original.DeckOptionPresets.Add(preset);

        var sharedTag = new Tag { Name = "Shared tag" };
        original.Tags.Add(sharedTag);
        original.Tags.Add(new Tag { Name = "Unused tag" });

        var root = new Deck { Name = "Root", Options = preset };
        var child = new Deck { Name = "Child", ParentDeck = root, Options = preset };
        var grandchild = new Deck { Name = "Grandchild", ParentDeck = child, Options = preset };
        var empty = usesDefaultPreset
            ? Deck.CreateNew("Empty", original.Id, null)
            : new Deck { Name = "Empty", Options = preset };
        original.Decks = [root, child, grandchild, empty];
        var first = new CardEntity
        {
            User = original,
            Note = new XamlNoteSerializer().Deserialize("First question", "First answer"),
            Tags = [sharedTag],
            State = CardState.Review,
            Due = DateTime.Today.AddDays(7),
            Interval = TimeSpan.FromDays(7)
        };
        var second = new CardEntity
        {
            User = original,
            Note = new XamlNoteSerializer().Deserialize("Second question", "Second answer"),
            Tags = [sharedTag]
        };
        first.Note.HashedContent = [1, 2, 3];
        root.Cards.Add(first);
        child.Cards.Add(second);
        original.CardLogs.Add(new CardLog { Card = first, Action = CardAction.Review, NewCardState = CardState.Review });
        original.CardLogs.Add(new CardLog { Action = CardAction.Modify });
        await repo.CreateNew(original);

        AssertCollectionRelationships(await repo.GetWithEverything(original.Id), usesDefaultPreset);
        var imported = await ReadProfileCopy(database, repo, original);
        AssertCollectionRelationships(imported, usesDefaultPreset);
        await AssertImportSucceeds(database, imported);

        imported.Id.Should().BePositive().And.NotBe(original.Id);
        var stored = await repo.GetWithEverything(imported.Id);
        var source = await repo.GetWithEverything(original.Id);
        var originalCards = source.Decks.SelectMany(deck => deck.Cards).ToArray();
        var storedCards = stored.Decks.SelectMany(deck => deck.Cards).ToArray();
        AssertFreshIds(stored.Decks.Select(deck => deck.Id), source.Decks.Select(deck => deck.Id));
        AssertFreshIds(storedCards.Select(card => card.Id), originalCards.Select(card => card.Id));
        AssertFreshIds(storedCards.Select(card => card.NoteId), originalCards.Select(card => card.NoteId));
        AssertFreshIds(stored.Tags.Select(tag => tag.Id), source.Tags.Select(tag => tag.Id));
        AssertFreshIds(stored.CardLogs.Select(log => log.Id), source.CardLogs.Select(log => log.Id));
        AssertFreshIds(stored.DeckOptionPresets.Select(options => options.Id),
            source.DeckOptionPresets.Select(options => options.Id));

        stored.Name.Should().Be(imported.Name);
        source.Name.Should().Be(original.Name);
        stored.Decks.SelectMany(deck => deck.Cards).Single(card => card.State == CardState.Review)
            .Due.Should().Be(first.Due);
        AssertCollectionRelationships(stored, usesDefaultPreset);
        AssertCollectionRelationships(source, usesDefaultPreset);

        await using var verify = database.CreateDbContext();
        (await verify.Users.CountAsync()).Should().Be(2);
        (await verify.Decks.CountAsync()).Should().Be(8);
        (await verify.Cards.CountAsync()).Should().Be(4);
        (await verify.Set<Note>().CountAsync()).Should().Be(4);
        (await verify.Tags.CountAsync()).Should().Be(4);
        (await verify.CardLogs.CountAsync()).Should().Be(4);
        (await verify.DeckOptions.CountAsync()).Should().Be(3);
        (await verify.DeckOptions.CountAsync(options => options.Id == DeckOptions.DefaultId)).Should().Be(1);
        dialogs.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(12)]
    [InlineData(128)]
    public async Task ExportThenImport_PreservesOverlappingTagAssignments(int cardCount)
    {
        using var database = new FakeDbFactory();
        await new TestsDbSeeder(database).SeedDefault();
        var repo = new UserRepo(database);
        var original = CreateProfile("Overlapping tags");
        var deck = Deck.CreateNew("Study", original.Id, null);
        original.Decks.Add(deck);
        var tags = Enumerable.Range(0, cardCount + 1).Select(i => new Tag { Name = $"Topic {i}" }).ToArray();
        original.Tags = [.. tags];

        // Each card shares one tag with its previous neighbor and one with its next.
        var serializer = new XamlNoteSerializer();
        for (int i = 0; i < cardCount; i++)
            deck.Cards.Add(new CardEntity
            {
                User = original,
                Note = serializer.Deserialize($"Question {i}", "Answer"),
                Tags = [tags[i], tags[i + 1]]
            });
        await repo.CreateNew(original);

        var imported = await ReadProfileCopy(database, repo, original);
        await AssertImportSucceeds(database, imported);

        var restored = await repo.GetWithEverything(imported.Id);
        var cards = restored.Decks.Single().Cards;
        cards.Should().HaveCount(cardCount);
        var restoredTags = restored.Tags.ToDictionary(tag => tag.Name);
        restoredTags.Should().HaveCount(tags.Length);
        for (int i = 0; i < cardCount; i++)
        {
            string front = serializer.Deserialize($"Question {i}", "Answer").FrontContent;
            var card = cards.Single(c => ((StandardNote)c.Note).FrontContent == front);
            var firstTag = restoredTags[tags[i].Name];
            var secondTag = restoredTags[tags[i + 1].Name];
            card.Tags.Should().HaveCount(2);
            card.Tags.Should().Contain(tag => ReferenceEquals(tag, firstTag));
            card.Tags.Should().Contain(tag => ReferenceEquals(tag, secondTag));
        }
        dialogs.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ExportThenImport_CanCountAndReviewRestoredLearningCard()
    {
        using var database = new FakeDbFactory();
        var repo = new UserRepo(database);
        var profile = await CreateStoredGraph();
        profile.Options = profile.Options with { DayStartOffset = UserOptions.MaxDayStartOffset };
        var card = profile.Decks.SelectMany(d => d.Cards).Single();
        card.Due = DateTime.Today.AddDays(-1);
        card.State = CardState.Learning;
        card.LearningStage = LearningStage.II;
        card.Interval = card.Deck.Options.Scheduling.LearningStages.II;

        users.Setup(service => service.GetWithEverything(profile.Id)).ReturnsAsync(profile);
        (await CreateExporter(users.Object).TryExportFlame(profile.Id, PackagePath)).Should().BeTrue();
        var importer = Helpers.CreateImportService(database, dialogs.Object);
        var imported = await importer.TryReadFlameAsync(PackagePath);
        imported.Should().NotBeNull();
        await AssertImportSucceeds(database, imported!);

        var counter = new CountingService(database, Mock.Of<IDeckOptionsService>(), new UserOptionsService(database));
        var builder = new UserVMBuilder(database, repo, counter);
        (await builder.BuildAllCounted()).Should().ContainSingle().Which.ReadyForReview.Should().Be(1);

        var restored = await repo.GetWithEverything(imported!.Id);
        restored.Options.DayStartOffset.Should().Be(profile.Options.DayStartOffset);
        var learning = restored.Decks.SelectMany(d => d.Cards).Single();
        learning.Due.Should().Be(card.Due);
        learning.Interval.Should().Be(card.Interval);
        learning.LearningStage.Should().Be(card.LearningStage);
        var mapper = Helpers.GetMapper();
        var options = mapper.Map<DeckOptions>(learning.Deck.Options);
        var forecast = Scheduler.GetForecast(new CardVM(learning), options.Scheduling, restored.Options);
        forecast.Hard.Interval.Should().Be(learning.Interval);
        forecast.Good.LearningStage.Should().Be(LearningStage.III);
        var reviewed = mapper.Map<Card>(learning);
        reviewed.Review(forecast.Good);
        reviewed.LearningStage.Should().Be(LearningStage.III);
        dialogs.VerifyNoOtherCalls();
    }

    [Fact]
    public Task ExportThenImport_OverwrittenBackupRestoresEditorContent() => Helpers.RunOnSta(async () =>
    {
        using var source = new FakeDbFactory();
        using var destination = new FakeDbFactory();
        var profile = await CreateStoredGraph();
        await AssertImportSucceeds(source, profile);
        var repo = new UserRepo(source);
        var exporter = CreateExporter(repo);
        (await exporter.TryExportFlame(profile.Id, PackagePath)).Should().BeTrue();

        var editor = new RichTextBox();
        editor.Document.Blocks.Clear();
        editor.Document.Blocks.Add(new Paragraph(new Underline(new Run("Reference"))));
        string front = XamlSerializer.ToXaml(editor.Document);
        XamlSerializer.GetPlainText(front).Should().Be("Reference");
        await using (var db = source.CreateDbContext())
        {
            (await db.Set<StandardNote>().SingleAsync()).FrontContent = front;
            await db.SaveChangesAsync();
        }

        AllowOverwrite(DialogResult.Yes);
        (await exporter.TryExportFlame(profile.Id, PackagePath)).Should().BeTrue();
        var importer = Helpers.CreateImportService(destination, dialogs.Object);
        var imported = await importer.TryReadFlameAsync(PackagePath);
        imported.Should().NotBeNull();
        await AssertImportSucceeds(destination, imported!);

        await using var verify = destination.CreateDbContext();
        (await verify.Set<StandardNote>().SingleAsync()).FrontContent.Should().Be(front);
        dialogs.Verify(service => service.ShowWarning(It.IsAny<string>(), "Overwrite?", DialogButtons.YesNo), Times.Once);
        dialogs.VerifyNoOtherCalls();
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Export_WhenNoteCannotBeRestored_PreservesTheLastUsableBackup(bool invalidFront) => Helpers.RunOnSta(async () =>
    {
        var profile = await CreateStoredGraph();
        var deck = profile.Decks.Single(deck => deck.Name == "Root");
        var note = (StandardNote)deck.Cards.Single().Note;
        string originalFront = note.FrontContent;
        string originalBack = note.BackContent;
        users.Setup(repo => repo.GetWithEverything(profile.Id)).ReturnsAsync(profile);
        var exporter = CreateExporter(users.Object);
        (await exporter.TryExportFlame(profile.Id, PackagePath)).Should().BeTrue();
        byte[] backup = await File.ReadAllBytesAsync(PackagePath);

        var editor = new RichTextBox();
        editor.Document.Blocks.Clear();
        editor.Document.Blocks.Add(new Paragraph(new Hyperlink(new Run("Reference"))));
        string unsupportedContent = XamlSerializer.ToXaml(editor.Document);
        XamlSerializer.GetPlainText(unsupportedContent).Should().Be("Reference");
        if (invalidFront)
            note.FrontContent = unsupportedContent;
        else
            note.BackContent = unsupportedContent;

        string side = invalidFront ? "front" : "back";
        AllowOverwrite(DialogResult.Yes);
        dialogs.Setup(service => service.ShowError(It.Is<string>(message =>
            message.Contains($"{side} of note {note.Id} in deck \"{deck.Name}\"") &&
            message.Contains("can't restore")), "Error", DialogButtons.OK)).Returns(DialogResult.OK);

        (await exporter.TryExportFlame(profile.Id, PackagePath)).Should().BeFalse();
        (await File.ReadAllBytesAsync(PackagePath)).Should().Equal(backup);
        directory.GetFiles().Select(file => file.FullName).Should().Equal(PackagePath);
        session.Verify(cache => cache.UpdateLastExport(PackagePath), Times.Once);

        using var destination = new FakeDbFactory();
        var importer = Helpers.CreateImportService(destination, dialogs.Object);
        var restored = await importer.TryReadFlameAsync(PackagePath);
        restored.Should().NotBeNull();
        (await importer.TryImportUserAsync(restored!)).Should().BeTrue();
        await using var verify = destination.CreateDbContext();
        var restoredNote = await verify.Set<StandardNote>().SingleAsync();
        restoredNote.FrontContent.Should().Be(originalFront);
        restoredNote.BackContent.Should().Be(originalBack);
        dialogs.VerifyAll();
        dialogs.VerifyNoOtherCalls();
    });

    [Fact]
    public async Task RemoveImportedUser_DeletesOwnedDataAndPreservesOriginalProfile()
    {
        using var database = new FakeDbFactory();
        await new TestsDbSeeder(database).SeedDefault();
        var repo = new UserRepo(database);
        var original = CreateProfile("Original profile");
        var preset = CreateCustomPreset();
        var unusedPreset = CreateCustomPreset();
        unusedPreset.Name = "Unused preset";
        unusedPreset.Scheduling.LearningStages = new(5, 10, 20);
        original.DeckOptionPresets = [preset, unusedPreset];
        var root = new Deck { Name = "Root", Options = preset };
        var child = new Deck { Name = "Child", ParentDeck = root, Options = preset };
        original.Decks = [root, child];

        var tag = new Tag { Name = "Tag" };
        original.Tags.Add(tag);
        var serializer = new XamlNoteSerializer();
        var firstCard = new CardEntity
        {
            User = original,
            Note = serializer.Deserialize("First question", "First answer"),
            Tags = [tag]
        };
        root.Cards.Add(firstCard);
        child.Cards.Add(new CardEntity
        {
            User = original,
            Note = serializer.Deserialize("Second question", "Second answer")
        });
        original.CardLogs.Add(new CardLog { Card = firstCard, Action = CardAction.Review });
        original.CardLogs.Add(new CardLog { Action = CardAction.Modify });
        await repo.CreateNew(original);

        var imported = await ReadProfileCopy(database, repo, original);
        await AssertImportSucceeds(database, imported);
        var importedRoot = imported.Decks.Single(deck => deck.Name == "Root");

        await using (var setup = database.CreateDbContext())
        {
            setup.UserSessionCaches.AddRange(
                new UserSessionCache { UserId = imported.Id, LastUsedDeckId = importedRoot.Id },
                new UserSessionCache { UserId = original.Id, LastUsedDeckId = root.Id });
            (await setup.AppSessionData.SingleAsync()).LastLoadedUserId = imported.Id;
            await setup.SaveChangesAsync();
        }

        await repo.Remove(imported.Id);

        await using var verify = database.CreateDbContext();
        (await verify.Users.Select(user => user.Id).ToArrayAsync()).Should().Equal(original.Id);
        (await verify.Decks.Select(deck => deck.Id).ToArrayAsync()).Should().BeEquivalentTo(new[] { root.Id, child.Id });
        var cards = await verify.Cards.Include(card => card.Tags).ToArrayAsync();
        cards.Should().HaveCount(2).And.OnlyContain(card => card.UserId == original.Id);
        cards.Single(card => card.Id == firstCard.Id).Tags.Should().ContainSingle(t => t.Id == tag.Id);
        (await verify.Tags.Select(t => t.Id).ToArrayAsync()).Should().Equal(tag.Id);
        var logs = await verify.CardLogs.ToArrayAsync();
        logs.Should().HaveCount(2).And.OnlyContain(log => log.UserId == original.Id);
        var presetIds = await verify.DeckOptions.Select(options => options.Id).ToArrayAsync();
        presetIds.Should().BeEquivalentTo(new[] { DeckOptions.DefaultId, preset.Id, unusedPreset.Id });
        (await verify.Set<Note>().Select(note => note.Id).ToArrayAsync())
            .Should().BeEquivalentTo(original.Decks.SelectMany(deck => deck.Cards).Select(card => card.NoteId));
        var cache = await verify.UserSessionCaches.SingleAsync();
        cache.UserId.Should().Be(original.Id);
        cache.LastUsedDeckId.Should().Be(root.Id);
        (await verify.AppSessionData.SingleAsync()).LastLoadedUserId.Should().BeNull();
    }

    [Fact]
    public async Task RemoveImportedUser_WhenUserDeleteFails_RestoresNotesCardsAndLogLinks()
    {
        using var database = new FakeDbFactory();
        var profile = await CreateStoredGraph();
        await AssertImportSucceeds(database, profile);
        var repo = new UserRepo(database);
        var card = profile.Decks.SelectMany(d => d.Cards).Single();
        await using (var setup = database.CreateDbContext())
        {
            // Fail the second delete, after deleting Notes has already cascaded to Cards.
            await setup.Database.ExecuteSqlRawAsync("""
                CREATE TRIGGER RejectUserDeletion BEFORE DELETE ON Users
                BEGIN SELECT RAISE(ABORT, 'User delete failed'); END;
                """);
        }

        Func<Task> delete = () => repo.Remove(profile.Id);
        await delete.Should().ThrowAsync<SqliteException>().WithMessage("*User delete failed*");

        var restored = await repo.GetWithEverything(profile.Id);
        var remaining = restored.Decks.SelectMany(d => d.Cards).Should().ContainSingle().Which;
        remaining.Id.Should().Be(card.Id);
        remaining.Note.Id.Should().Be(card.NoteId);
        restored.CardLogs.Should().ContainSingle().Which.Card.Should().BeSameAs(remaining);
        var tag = restored.Tags.Should().ContainSingle().Which;
        remaining.Tags.Should().ContainSingle().Which.Should().BeSameAs(tag);
        dialogs.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Import_WhenSaveIsRetried_StoresOneCompleteProfile()
    {
        using var database = new FakeDbFactory();
        var profile = await CreateStoredGraph();
        await using var verify = database.CreateDbContext();
        await verify.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER RejectFirstSave BEFORE INSERT ON CardLogs
            BEGIN SELECT RAISE(ABORT, 'Log insert failed'); END;
            """);
        dialogs.SetupSequence(service => service.ShowError(It.Is<string>(message => message.Contains("persist the imported user")),
                "Error", DialogButtons.RetryCancel))
            .Returns(() =>
            {
                verify.Users.Any().Should().BeFalse();
                verify.Cards.Any().Should().BeFalse();
                verify.Set<Note>().Any().Should().BeFalse();
                verify.Database.ExecuteSqlRaw("DROP TRIGGER RejectFirstSave");
                return DialogResult.Retry;
            })
            .Returns(DialogResult.Cancel);
        var importer = Helpers.CreateImportService(database, dialogs.Object);

        (await importer.TryImportUserAsync(profile)).Should().BeTrue();

        (await verify.Users.SingleAsync()).Id.Should().Be(profile.Id);
        var stored = await new UserRepo(database).GetWithEverything(profile.Id);
        var card = stored.Decks.SelectMany(d => d.Cards).Should().ContainSingle().Which;
        card.Note.Id.Should().Be((await verify.Set<Note>().SingleAsync()).Id);
        stored.CardLogs.Should().ContainSingle().Which.Card.Should().BeSameAs(card);
        var tag = stored.Tags.Should().ContainSingle().Which;
        card.Tags.Should().ContainSingle().Which.Should().BeSameAs(tag);
        dialogs.Verify(service => service.ShowError(It.IsAny<string>(), "Error", DialogButtons.RetryCancel), Times.Once);
        dialogs.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task SaveCard_DatabaseRejectsAnExistingCardsNoteId()
    {
        using var database = new FakeDbFactory();
        var seeder = new TestsDbSeeder(database);
        await seeder.SeedDefault();
        var user = seeder.SeedUser();
        var deck = seeder.SeedDeck();
        await using var db = database.CreateDbContext();
        var firstCard = new CardEntity
        {
            UserId = user.Id,
            DeckId = deck.Id,
            Note = StandardNote.CreateHashless("Question", "Answer")
        };
        db.Cards.Add(firstCard);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        db.Cards.Add(new CardEntity { UserId = user.Id, DeckId = deck.Id, NoteId = firstCard.NoteId });
        var save = () => db.SaveChangesAsync();
        var failure = await save.Should().ThrowAsync<DbUpdateException>();
        failure.Which.InnerException.Should().BeOfType<SqliteException>()
            .Which.Message.Should().Contain("UNIQUE constraint failed: Cards.NoteId");
    }

    [Fact]
    public async Task Import_WhenSaveFails_RollsBackTheProfileAndItsRelatedRows()
    {
        using var source = new FakeDbFactory();
        using var destination = new FakeDbFactory();
        var original = CreateProfile("Existing profile");
        original.Tags.Add(new Tag { Name = "Existing tag" });
        await new UserRepo(destination).CreateNew(original);
        var profile = CreateProfile("Failed import");
        var newTag = new Tag { Name = "New tag" };
        profile.Tags.Add(newTag);
        profile.Tags.Add(new Tag { Name = "Duplicate" });
        profile.Tags.Add(new Tag { Name = "Another tag" });
        var preset = CreateCustomPreset();
        profile.DeckOptionPresets.Add(preset);
        var card = new CardEntity
        {
            User = profile,
            Note = new XamlNoteSerializer().Deserialize("Question", "Answer"),
            Tags = [newTag]
        };
        profile.Decks.Add(new Deck { Name = "Imported deck", Options = preset, Cards = [card] });
        profile.CardLogs.Add(new CardLog { Card = card, Action = CardAction.Review });

        var sourceRepo = new UserRepo(source);
        await sourceRepo.CreateNew(profile);
        profile = await sourceRepo.GetWithEverything(profile.Id);
        profile.Tags.Single(tag => tag.Name == "Another tag").Name = "Duplicate";

        dialogs.Setup(service => service.ShowError(It.Is<string>(message => message.Contains("persist the imported user")),
            "Error", DialogButtons.RetryCancel)).Returns(DialogResult.Cancel);

        var importer = Helpers.CreateImportService(destination, dialogs.Object);
        (await importer.TryImportUserAsync(profile)).Should().BeFalse();

        await using var verify = destination.CreateDbContext();
        (await verify.Users.Select(user => user.Name).ToArrayAsync()).Should().Equal(original.Name);
        (await verify.Tags.Select(tag => tag.Name).ToArrayAsync()).Should().Equal("Existing tag");
        (await verify.Decks.CountAsync()).Should().Be(0);
        (await verify.Cards.CountAsync()).Should().Be(0);
        (await verify.Set<Note>().CountAsync()).Should().Be(0);
        (await verify.CardLogs.CountAsync()).Should().Be(0);
        (await verify.DeckOptions.CountAsync()).Should().Be(0);
        dialogs.VerifyAll();
        dialogs.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("<Paragraph>", true)]
    [InlineData("<Paragraph><UnknownElement/></Paragraph>", false)]
    [InlineData("<Paragraph UnsupportedProperty=\"1\"/>", true)]
    [InlineData("<Paragraph><Run Text=\"{Binding Name}\"/></Paragraph>", false)]
    [InlineData("<Paragraph><Paragraph.Resources/></Paragraph>", true)]
    [InlineData("<Paragraph FontFamily=\"https://example.com/fonts/#Example\"/>", false)]
    [InlineData("<Paragraph xmlns:other=\"clr-namespace:System;assembly=mscorlib\"/>", true)]
    [InlineData("<Paragraph xml:base=\"https://example.com/\"/>", false)]
    [InlineData("<Paragraph><?annotation test?></Paragraph>", false)]
    [InlineData("<Paragraph><Run xmlns=\"urn:unknown\">text</Run></Paragraph>", true)]
    [InlineData("<Paragraph><Run xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" x:Name=\"Name\"/></Paragraph>", false)]
    [InlineData("<Paragraph FontSize=\"-1\"/>", true)]
    public async Task Import_RejectsInvalidOrUnsupportedNoteContent(string blocks, bool invalidFront)
    {
        using var destination = new FakeDbFactory();
        var profile = await CreateStoredGraph();
        var note = (StandardNote)profile.Decks.Single(deck => deck.Name == "Root").Cards.Single().Note;
        string invalid = $"<FlowDocument xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\">{blocks}</FlowDocument>";
        if (invalidFront)
            note.FrontContent = invalid;
        else
            note.BackContent = invalid;

        dialogs.Setup(service => service.ShowError(It.Is<string>(message => message.Contains("rich-text content")),
            "Error", DialogButtons.OK)).Returns(DialogResult.OK);

        var importer = Helpers.CreateImportService(destination, dialogs.Object);
        (await importer.TryImportUserAsync(profile)).Should().BeFalse();

        await using var verify = destination.CreateDbContext();
        await AssertEmptyCollectionAsync(verify);
        dialogs.VerifyAll();
        dialogs.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Read_WhenPackageIsMissingOrADirectory_LeavesImportHistoryUnchanged(bool isDirectory)
    {
        if (isDirectory) Directory.CreateDirectory(PackagePath);
        dialogs.Setup(service => service.ShowInvalidPath());
        var factory = new Mock<IDbContextFactory<AppDbContext>>(MockBehavior.Strict);
        var importer = Helpers.CreateImportService(factory.Object, dialogs.Object, lastSession: session.Object);

        (await importer.TryReadFlameAsync(PackagePath)).Should().BeNull();

        dialogs.Verify(service => service.ShowInvalidPath(), Times.Once);
        dialogs.VerifyNoOtherCalls();
        session.VerifyNoOtherCalls();
        factory.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("")]
    [InlineData("FLAME")]
    [InlineData("FLAMEPKG")]
    [InlineData("NOTFLAME\u0001{}")]
    [InlineData("{\"Name\":\"Unversioned profile\"}")]
    public async Task Read_WhenHeaderIsInvalid_ShowsSpecificErrorWithoutLogging(string content)
    {
        await File.WriteAllBytesAsync(PackagePath, Encoding.UTF8.GetBytes(content));

        await AssertHeaderRejected("The file has an invalid or incomplete FlamePKG header.");
    }

    [Theory]
    [InlineData((byte)0)]
    [InlineData((byte)2)]
    [InlineData(byte.MaxValue)]
    public async Task Read_WhenVersionIsUnsupported_ShowsSpecificErrorWithoutLogging(byte version)
    {
        await WritePackageJsonAsync("{", version);

        await AssertHeaderRejected(
            $"The file uses FlamePKG version {version}, but installed FlashMemo client supports version {IExportService.FlameVersion}.");
    }

    [Theory]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{\"Id\":\"invalid\"}")]
    [InlineData("{\"$ref\":\"missing\"}")]
    [InlineData("{\"DeckOptionPresets\":[{\"Scheduling\":{\"LearningStages\":{\"I\":\"00:04:00\",\"II\":\"00:08:00\"}}}]}")]
    public async Task Read_WhenJsonIsInvalid_RemembersFolderAndReturnsNullWhenRetryIsCancelled(string json)
    {
        var destination = new Mock<IDbContextFactory<AppDbContext>>(MockBehavior.Strict);
        await WritePackageJsonAsync(json);
        dialogs.Setup(service => service.ShowError(It.Is<string>(message => message.Contains("process the FlamePKG file")),
            "Error", DialogButtons.RetryCancel)).Returns(DialogResult.Cancel);

        var logger = new Mock<ILogger<SafetyNet>>();
        var importer = new ImportService(destination.Object, dialogs.Object, new SafetyNet(logger.Object, dialogs.Object),
            new XamlNoteSerializer(), Mock.Of<INoteHasher>(), session.Object, NullLogger<ImportService>.Instance);
        (await importer.TryReadFlameAsync(PackagePath)).Should().BeNull();
        session.Verify(cache => cache.UpdateLastImport(PackagePath), Times.Once);
        logger.Invocations.Where(call => call.Method.Name == nameof(ILogger.Log))
            .Select(call => call.Arguments[3]).OfType<Exception>().Should().ContainSingle();
        dialogs.VerifyAll();
        dialogs.VerifyNoOtherCalls();
        destination.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Read_RetriesFileAccessFailureAndImportsEmptyProfile()
    {
        using var source = new FakeDbFactory();
        using var destination = new FakeDbFactory();
        var repo = new UserRepo(source);
        var profile = await repo.CreateNew(CreateProfile("Empty profile"));
        (await CreateExporter(repo).TryExportFlame(profile.Id, PackagePath)).Should().BeTrue();

        using var locked = new FileStream(PackagePath, FileMode.Open, FileAccess.Read, FileShare.None);
        dialogs.Setup(service => service.ShowError(It.Is<string>(message => message.Contains("process the FlamePKG file")),
            "Error", DialogButtons.RetryCancel)).Callback(() =>
            {
                session.Verify(cache => cache.UpdateLastImport(It.IsAny<string>()), Times.Never);
                locked.Dispose();
            }).Returns(DialogResult.Retry);

        var importer = Helpers.CreateImportService(destination, dialogs.Object, lastSession: session.Object);
        var imported = await importer.TryReadFlameAsync(PackagePath);
        imported.Should().NotBeNull();
        session.Verify(cache => cache.UpdateLastImport(PackagePath), Times.Once);
        (await importer.TryImportUserAsync(imported!)).Should().BeTrue();

        var stored = await new UserRepo(destination).GetWithEverything(imported!.Id);
        stored.Decks.Should().BeEmpty();
        stored.Tags.Should().BeEmpty();
        stored.CardLogs.Should().BeEmpty();
        stored.DeckOptionPresets.Should().BeEmpty();
        dialogs.VerifyAll();
        dialogs.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Import_RejectsAnIncompleteJsonObject()
    {
        using var destination = new FakeDbFactory();
        await WritePackageJsonAsync("{}");
        dialogs.Setup(service => service.ShowError(It.Is<string>(message => message.Contains("missing required data")),
            "Error", DialogButtons.OK)).Returns(DialogResult.OK);

        var importer = Helpers.CreateImportService(destination, dialogs.Object);
        var imported = await importer.TryReadFlameAsync(PackagePath);
        imported.Should().NotBeNull();
        (await importer.TryImportUserAsync(imported!)).Should().BeFalse();

        await using var verify = destination.CreateDbContext();
        await AssertEmptyCollectionAsync(verify);
        dialogs.VerifyAll();
        dialogs.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("Missing options", "missing required data")]
    [InlineData("Missing learning stage", "missing a learning stage")]
    [InlineData("Missing deck collection", "missing required data")]
    [InlineData("Missing preset settings", "missing required data")]
    [InlineData("Missing note content", "missing required data")]
    [InlineData("Shared note", "Each card must have its own note")]
    [InlineData("Duplicate deck ID", "duplicate entity IDs")]
    [InlineData("Different card owner", "invalid profile or deck relationship")]
    [InlineData("Wrong parent ID", "invalid parent or child relationship")]
    [InlineData("Missing preset", "preset outside the profile")]
    [InlineData("Different tag owner", "A tag belongs to a different profile")]
    [InlineData("Missing log card", "invalid profile or card relationship")]
    [InlineData("Duplicate card ID", "duplicate card IDs")]
    [InlineData("Mismatched note ID", "invalid note, tag or review log relationship")]
    [InlineData("Tag outside profile", "invalid note, tag or review log relationship")]
    [InlineData("Missing log back-reference", "invalid profile or card relationship")]
    [InlineData("Missing child back-reference", "invalid parent or child relationship")]
    [InlineData("Missing preset back-reference", "invalid preset assignment")]
    [InlineData("Owned Default preset", "invalid profile or deck relationship")]
    [InlineData("Circular parents", "circular deck hierarchy")]
    public async Task Import_RejectsBrokenProfileGraph(string problem, string expectedError)
    {
        using var destination = new FakeDbFactory();
        var profile = await CreateStoredGraph();
        var root = profile.Decks.Single(deck => deck.Name == "Root");
        var child = profile.Decks.Single(deck => deck.Name == "Child");
        var card = root.Cards.Single();

        switch (problem)
        {
            case "Missing options":
                profile.Options = null!;
                break;
            case "Missing learning stage":
                card.State = CardState.Learning;
                card.Due = DateTime.Today;
                break;
            case "Missing deck collection":
                profile.Decks = null!;
                break;
            case "Missing preset settings":
                root.Options.Scheduling.LearningStages = null!;
                break;
            case "Missing note content":
                ((StandardNote)card.Note).FrontContent = null!;
                break;
            case "Shared note":
            case "Duplicate card ID":
                bool sharedNote = problem == "Shared note";
                var note = sharedNote ? card.Note : new XamlNoteSerializer().Deserialize("Second", "Answer");
                if (!sharedNote) note.Id = card.NoteId + 1;
                child.Cards.Add(new CardEntity
                {
                    Id = sharedNote ? card.Id + 1 : card.Id,
                    User = profile,
                    UserId = profile.Id,
                    Deck = child,
                    DeckId = child.Id,
                    Note = note,
                    NoteId = note.Id
                });
                break;
            case "Duplicate deck ID":
                child.Id = root.Id;
                break;
            case "Different card owner":
                card.User = new UserEntity { Id = profile.Id, Name = "Different profile" };
                break;
            case "Wrong parent ID":
                child.ParentDeckId = child.Id;
                break;
            case "Missing preset":
                profile.DeckOptionPresets.Clear();
                break;
            case "Different tag owner":
                profile.Tags.Single().UserId++;
                break;
            case "Missing log card":
                profile.CardLogs.Single().Card = null;
                break;
            case "Mismatched note ID":
                card.NoteId++;
                break;
            case "Tag outside profile":
                profile.Tags.Clear();
                break;
            case "Missing log back-reference":
                card.CardLogs.Clear();
                break;
            case "Missing child back-reference":
                root.ChildrenDecks.Clear();
                break;
            case "Missing preset back-reference":
                root.Options.Decks.Remove(child);
                break;
            case "Owned Default preset":
                profile.DeckOptionPresets.Clear();
                root.Options.Id = DeckOptions.DefaultId;
                root.OptionsId = child.OptionsId = DeckOptions.DefaultId;
                break;
            case "Circular parents":
                root.ParentDeck = child;
                root.ParentDeckId = child.Id;
                child.ChildrenDecks.Add(root);
                break;
            default:
                throw new ArgumentException("Unknown test case.", nameof(problem));
        }

        // Construct the malformed package directly to exercise import validation.
        await WritePackageJsonAsync(JsonSerializer.Serialize(profile, new JsonSerializerOptions
        {
            ReferenceHandler = ReferenceHandler.Preserve
        }));
        dialogs.Setup(service => service.ShowError(It.Is<string>(message => message.Contains(expectedError)),
            "Error", DialogButtons.OK)).Returns(DialogResult.OK);

        var importer = Helpers.CreateImportService(destination, dialogs.Object);
        var imported = await importer.TryReadFlameAsync(PackagePath);
        imported.Should().NotBeNull();
        (await importer.TryImportUserAsync(imported!)).Should().BeFalse();
        imported!.Id.Should().Be(profile.Id);

        await using var verify = destination.CreateDbContext();
        await AssertEmptyCollectionAsync(verify);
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
        using var json = await ReadPackageJsonAsync();
        json.RootElement.GetRawText().Should().NotContain("\"LastFilters\"");
        var importer = Helpers.CreateImportService(destination, dialogs.Object);
        var imported = await importer.TryReadFlameAsync(PackagePath);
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
        original.Id = 7;
        var replacement = CreateProfile("Short name");
        replacement.Id = 7;
        users.SetupSequence(repo => repo.GetWithEverything(7))
            .ReturnsAsync(original)
            .ReturnsAsync(replacement);
        AllowOverwrite(DialogResult.Yes);
        var exporter = CreateExporter(users.Object);

        (await exporter.TryExportFlame(7, PackagePath)).Should().BeTrue();
        long originalSize = new FileInfo(PackagePath).Length;
        (await exporter.TryExportFlame(7, PackagePath)).Should().BeTrue();

        new FileInfo(PackagePath).Length.Should().BeLessThan(originalSize);
        using var json = await ReadPackageJsonAsync();
        json.RootElement.GetProperty(nameof(UserEntity.Name)).GetString().Should().Be(replacement.Name);
        directory.GetFiles().Should().ContainSingle(file => file.FullName == PackagePath);
        session.Verify(cache => cache.UpdateLastExport(PackagePath), Times.Exactly(2));
    }

    [Fact]
    public async Task Export_WhenExtensionIsIncorrect_RejectsBeforeLoadingProfile()
    {
        string path = Path.ChangeExtension(PackagePath, ".txt");
        dialogs.Setup(service => service.ShowError(
            "Given path has incorrect file extension - .txt, while the chosen format was .flamepkg",
            "Error", DialogButtons.OK)).Returns(DialogResult.OK);

        (await CreateExporter(users.Object).TryExportFlame(7, path)).Should().BeFalse();

        File.Exists(path).Should().BeFalse();
        dialogs.VerifyAll();
        dialogs.VerifyNoOtherCalls();
        users.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Export_WhenOverwriteIsDeclined_KeepsTheExistingBackup()
    {
        await WritePackageJsonAsync("{\"Name\":\"Previous backup\"}");
        byte[] backup = await File.ReadAllBytesAsync(PackagePath);
        AllowOverwrite(DialogResult.No);

        (await CreateExporter(users.Object).TryExportFlame(7, PackagePath)).Should().BeFalse();

        (await File.ReadAllBytesAsync(PackagePath)).Should().Equal(backup);
        directory.GetFiles().Should().ContainSingle(file => file.FullName == PackagePath);
        users.VerifyNoOtherCalls();
        session.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Export_WhenDestinationIsLocked_PreservesBackupAndCleansUpTemporaryFile()
    {
        var profile = await CreateStoredGraph();
        users.Setup(repo => repo.GetWithEverything(profile.Id)).ReturnsAsync(profile);
        AllowOverwrite(DialogResult.Yes);
        dialogs.Setup(service => service.ShowError(It.Is<string>(message => message.Contains("write")),
            "Error", DialogButtons.OK)).Returns(DialogResult.OK);
        await WritePackageJsonAsync("{\"Name\":\"Previous backup\"}");
        var backup = await File.ReadAllBytesAsync(PackagePath);

        // A reader allows the existence check but prevents replacement on Windows.
        await using (var locked = File.Open(PackagePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            (await CreateExporter(users.Object).TryExportFlame(profile.Id, PackagePath)).Should().BeFalse();

        (await File.ReadAllBytesAsync(PackagePath)).Should().Equal(backup);
        directory.GetFiles().Select(file => file.FullName).Should().Equal(PackagePath);
        session.VerifyNoOtherCalls();
        users.VerifyAll();
        dialogs.VerifyAll();
        dialogs.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("Missing card ID", "missing or duplicate card IDs")]
    [InlineData("Mismatched note ID", "invalid note, tag or review log relationship")]
    [InlineData("Missing learning stage", "missing a learning stage")]
    public async Task Export_WhenProfileStateIsInvalid_KeepsTheExistingBackup(string problem, string expectedError)
    {
        var profile = await CreateStoredGraph();
        users.Setup(repo => repo.GetWithEverything(profile.Id)).ReturnsAsync(profile);
        var exporter = CreateExporter(users.Object);
        (await exporter.TryExportFlame(profile.Id, PackagePath)).Should().BeTrue();
        byte[] backup = await File.ReadAllBytesAsync(PackagePath);

        var card = profile.Decks.Single(deck => deck.Name == "Root").Cards.Single();
        switch (problem)
        {
            case "Missing card ID":
                card.Id = 0;
                break;
            case "Mismatched note ID":
                card.NoteId++;
                break;
            case "Missing learning stage":
                card.State = CardState.Learning;
                card.Due = DateTime.Today;
                break;
            default:
                throw new ArgumentException("Unknown test case.", nameof(problem));
        }

        AllowOverwrite(DialogResult.Yes);
        dialogs.Setup(service => service.ShowError(It.Is<string>(message => message.Contains(expectedError)),
            "Error", DialogButtons.OK)).Returns(DialogResult.OK);

        (await exporter.TryExportFlame(profile.Id, PackagePath)).Should().BeFalse();
        (await File.ReadAllBytesAsync(PackagePath)).Should().Equal(backup);
        directory.GetFiles().Select(file => file.FullName).Should().Equal(PackagePath);
        session.Verify(cache => cache.UpdateLastExport(PackagePath), Times.Once);
        dialogs.VerifyAll();
        dialogs.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Export_WhenSerializationFails_KeepsTheExistingBackupAndDeletesTheTemporaryFile()
    {
        await WritePackageJsonAsync("{\"Name\":\"Previous backup\"}");
        byte[] backup = await File.ReadAllBytesAsync(PackagePath);
        AllowOverwrite(DialogResult.Yes);
        dialogs.Setup(service => service.ShowError(It.Is<string>(message => message.Contains("write the loaded user data")),
            "Error", DialogButtons.OK)).Returns(DialogResult.OK);

        // Fill the JSON buffer before the non-finite multiplier makes serialization fail.
        var profile = await CreateStoredGraph();
        profile.Name = new string('x', 64 * 1024);
        profile.DeckOptionPresets.Single().Scheduling.GoodMultiplier = double.NaN;
        users.Setup(repo => repo.GetWithEverything(profile.Id)).ReturnsAsync(profile);

        (await CreateExporter(users.Object).TryExportFlame(profile.Id, PackagePath)).Should().BeFalse();

        (await File.ReadAllBytesAsync(PackagePath)).Should().Equal(backup);
        directory.GetFiles().Should().ContainSingle(file => file.FullName == PackagePath);
        dialogs.Verify(service => service.ShowError(It.IsAny<string>(), "Error", DialogButtons.OK), Times.Once);
        session.Verify(cache => cache.UpdateLastExport(It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task Import_RejectsDayStartAfterNoonAndKeepsExistingProfileAvailable()
    {
        using var database = new FakeDbFactory();
        var repo = new UserRepo(database);
        var existing = await repo.CreateNew(CreateProfile("Existing profile"));
        var imported = await CreateStoredGraph();
        imported.Options = imported.Options with { DayStartOffset = UserOptions.MaxDayStartOffset + 1 };

        const string error = "The profile's day start must be between 0 and 12 hours after midnight.";
        dialogs.Setup(service => service.ShowError(error, "Error", DialogButtons.OK)).Returns(DialogResult.OK);
        var importer = Helpers.CreateImportService(database, dialogs.Object);

        (await importer.TryImportUserAsync(imported)).Should().BeFalse();

        var options = new UserOptionsService(database);
        var counter = new CountingService(database, Mock.Of<IDeckOptionsService>(), options);
        var builder = new UserVMBuilder(database, repo, counter);
        (await builder.BuildAllCounted()).Should().ContainSingle(user => user.Id == existing.Id)
            .Which.Name.Should().Be(existing.Name);
        (await repo.GetAllAsync()).Should().ContainSingle().Which.Options.Should().Be(existing.Options);
        dialogs.VerifyAll();
        dialogs.VerifyNoOtherCalls();
    }

    private async Task WritePackageJsonAsync(string json, byte version = IExportService.FlameVersion)
    {
        await using var stream = File.Create(PackagePath);
        await stream.WriteAsync(Encoding.UTF8.GetBytes("FLAMEPKG"));
        stream.WriteByte(version);
        await stream.WriteAsync(Encoding.UTF8.GetBytes(json));
    }

    private async Task<JsonDocument> ReadPackageJsonAsync()
    {
        await using var stream = File.OpenRead(PackagePath);
        var magic = Encoding.UTF8.GetBytes("FLAMEPKG");
        var header = new byte[magic.Length + 1];
        await stream.ReadExactlyAsync(header);
        header[..^1].Should().Equal(magic);
        header[^1].Should().Be(IExportService.FlameVersion);

        return await JsonDocument.ParseAsync(stream);
    }

    private async Task AssertHeaderRejected(string message)
    {
        var dbFactory = new Mock<IDbContextFactory<AppDbContext>>(MockBehavior.Strict);
        var logger = new Mock<ILogger<SafetyNet>>();
        dialogs.Setup(service => service.ShowError(message, "Error", DialogButtons.OK)).Returns(DialogResult.OK);
        var importer = new ImportService(dbFactory.Object, dialogs.Object, new SafetyNet(logger.Object, dialogs.Object),
            new XamlNoteSerializer(), Mock.Of<INoteHasher>(), session.Object, NullLogger<ImportService>.Instance);

        (await importer.TryReadFlameAsync(PackagePath)).Should().BeNull();

        dialogs.VerifyAll();
        dialogs.VerifyNoOtherCalls();
        logger.VerifyNoOtherCalls();
        dbFactory.VerifyNoOtherCalls();
        session.VerifyNoOtherCalls();
    }

    private static async Task AssertEmptyCollectionAsync(AppDbContext db)
    {
        (await db.Users.CountAsync()).Should().Be(0);
        (await db.Decks.CountAsync()).Should().Be(0);
        (await db.Cards.CountAsync()).Should().Be(0);
        (await db.Set<Note>().CountAsync()).Should().Be(0);
        (await db.Tags.CountAsync()).Should().Be(0);
        (await db.CardLogs.CountAsync()).Should().Be(0);
        (await db.DeckOptions.CountAsync()).Should().Be(0);
    }

    private async Task<UserEntity> ReadProfileCopy(FakeDbFactory database, UserRepo repo, UserEntity original)
    {
        (await CreateExporter(repo).TryExportFlame(original.Id, PackagePath)).Should().BeTrue();
        var importer = Helpers.CreateImportService(database, dialogs.Object);
        var imported = await importer.TryReadFlameAsync(PackagePath);
        imported.Should().NotBeNull();
        imported!.Name = "Restored profile";
        return imported;
    }

    private async Task AssertImportSucceeds(FakeDbFactory database, UserEntity profile)
    {
        var logger = new Mock<ILogger<SafetyNet>>();
        dialogs.Setup(service => service.ShowError(It.IsAny<string>(), "Error", DialogButtons.OK))
            .Returns(DialogResult.OK);
        var importer = new ImportService(database, dialogs.Object, new SafetyNet(logger.Object, dialogs.Object),
            new XamlNoteSerializer(), Mock.Of<INoteHasher>(), session.Object, NullLogger<ImportService>.Instance);

        var saved = await importer.TryImportUserAsync(profile);

        // Include the database exception that SafetyNet handles in the failed test's output.
        var error = logger.Invocations
            .Where(call => call.Method.Name == nameof(ILogger.Log))
            .Select(call => call.Arguments[3])
            .OfType<Exception>()
            .SingleOrDefault();
        saved.Should().BeTrue("the imported profile should be saved, database error: {0}",
            error?.GetBaseException().Message ?? "none");
    }

    private static DeckOptionsEntity CreateCustomPreset()
        => Helpers.GetMapper().Map<DeckOptionsEntity>(DeckOptions.CreateNew("Custom preset", 0));

    private static async Task<UserEntity> CreateStoredGraph()
    {
        using var database = new FakeDbFactory();
        var repo = new UserRepo(database);
        var profile = CreateProfile("Profile with complete relationships");
        var preset = CreateCustomPreset();
        profile.DeckOptionPresets.Add(preset);
        var tag = new Tag { Name = "Tag" };
        profile.Tags.Add(tag);
        var root = new Deck { Name = "Root", Options = preset };
        var child = new Deck { Name = "Child", ParentDeck = root, Options = preset };
        profile.Decks = [root, child];
        var card = new CardEntity
        {
            User = profile,
            Note = new XamlNoteSerializer().Deserialize("Question", "Answer"),
            Tags = [tag]
        };
        root.Cards.Add(card);
        profile.CardLogs.Add(new CardLog { Card = card, Action = CardAction.Review });

        await repo.CreateNew(profile);
        return await repo.GetWithEverything(profile.Id);
    }

    private static void AssertFreshIds(IEnumerable<long> newIds, IEnumerable<long> originalIds)
    {
        newIds.Should().OnlyContain(id => id > 0).And.OnlyHaveUniqueItems();
        newIds.Intersect(originalIds).Should().BeEmpty();
    }

    private static void AssertCollectionRelationships(UserEntity user, bool usesDefaultPreset)
    {
        user.Options.DayStartOffset.Should().Be(5);
        user.Options.ShowReviewTimer.Should().BeTrue();
        var preset = user.DeckOptionPresets.Should().ContainSingle().Which;
        preset.UserId.Should().Be(user.Id);
        preset.User.Should().BeSameAs(user);
        preset.Name.Should().Be("Custom preset");

        user.Decks.Should().HaveCount(4).And.OnlyContain(deck =>
            deck.UserId == user.Id && ReferenceEquals(deck.User, user));
        var root = user.Decks.Single(deck => deck.Name == "Root");
        var child = user.Decks.Single(deck => deck.Name == "Child");
        var grandchild = user.Decks.Single(deck => deck.Name == "Grandchild");
        var empty = user.Decks.Single(deck => deck.Name == "Empty");
        root.ParentDeckId.Should().BeNull();
        empty.ParentDeckId.Should().BeNull();
        child.ParentDeckId.Should().Be(root.Id);
        child.ParentDeck.Should().BeSameAs(root);
        root.ChildrenDecks.Should().ContainSingle().Which.Should().BeSameAs(child);
        grandchild.ParentDeckId.Should().Be(child.Id);
        grandchild.ParentDeck.Should().BeSameAs(child);
        child.ChildrenDecks.Should().ContainSingle().Which.Should().BeSameAs(grandchild);
        grandchild.ChildrenDecks.Should().BeEmpty();
        empty.ChildrenDecks.Should().BeEmpty();
        root.OptionsId.Should().Be(preset.Id);
        child.OptionsId.Should().Be(preset.Id);
        grandchild.OptionsId.Should().Be(preset.Id);
        root.Options.Should().BeSameAs(preset);
        child.Options.Should().BeSameAs(preset);
        grandchild.Options.Should().BeSameAs(preset);
        empty.OptionsId.Should().Be(usesDefaultPreset ? DeckOptions.DefaultId : preset.Id);
        if (usesDefaultPreset)
        {
            empty.Options.Id.Should().Be(DeckOptions.DefaultId);
            empty.Options.UserId.Should().BeNull();
            empty.Options.Decks.Should().ContainSingle().Which.Should().BeSameAs(empty);
        }
        else empty.Options.Should().BeSameAs(preset);
        preset.Decks.Should().HaveCount(usesDefaultPreset ? 3 : 4).And.OnlyContain(deck =>
            user.Decks.Any(owned => ReferenceEquals(owned, deck)) && ReferenceEquals(deck.Options, preset));
        grandchild.Cards.Should().BeEmpty();
        empty.Cards.Should().BeEmpty();

        var first = root.Cards.Should().ContainSingle().Which;
        var second = child.Cards.Should().ContainSingle().Which;
        first.DeckId.Should().Be(root.Id);
        second.DeckId.Should().Be(child.Id);
        first.Deck.Should().BeSameAs(root);
        second.Deck.Should().BeSameAs(child);
        foreach (var card in new[] { first, second })
        {
            card.UserId.Should().Be(user.Id);
            card.User.Should().BeSameAs(user);
            card.NoteId.Should().Be(card.Note.Id);
            card.Note.Id.Should().BePositive();
        }
        first.State.Should().Be(CardState.Review);
        first.Interval.Should().Be(TimeSpan.FromDays(7));
        first.Note.HashedContent.Should().Equal(1, 2, 3);
        second.Note.HashedContent.Should().BeNull();
        ((StandardNote)first.Note).FrontContent.Should().Contain("First question");
        ((StandardNote)first.Note).BackContent.Should().Contain("First answer");
        ((StandardNote)second.Note).FrontContent.Should().Contain("Second question");
        ((StandardNote)second.Note).BackContent.Should().Contain("Second answer");

        user.Tags.Should().HaveCount(2).And.OnlyContain(tag =>
            tag.UserId == user.Id && ReferenceEquals(tag.User, user));
        var shared = user.Tags.Single(tag => tag.Name == "Shared tag");
        user.Tags.Should().Contain(tag => tag.Name == "Unused tag");
        first.Tags.Should().ContainSingle().Which.Should().BeSameAs(shared);
        second.Tags.Should().ContainSingle().Which.Should().BeSameAs(shared);

        user.CardLogs.Should().HaveCount(2).And.OnlyContain(log =>
            log.UserId == user.Id && ReferenceEquals(log.User, user));
        var linkedLog = user.CardLogs.Single(log => log.Action == CardAction.Review);
        linkedLog.CardId.Should().Be(first.Id);
        linkedLog.Card.Should().BeSameAs(first);
        first.CardLogs.Should().ContainSingle().Which.Should().BeSameAs(linkedLog);
        second.CardLogs.Should().BeEmpty();
        user.CardLogs.Single(log => log.Action == CardAction.Modify).CardId.Should().BeNull();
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
            Helpers.GetSafetyNet(dialogs.Object), repo, session.Object);

    private void AllowOverwrite(DialogResult answer)
        => dialogs.Setup(service => service.ShowWarning(It.IsAny<string>(), "Overwrite?", DialogButtons.YesNo))
            .Returns(answer);

    public void Dispose() => directory.Delete(recursive: true);
}