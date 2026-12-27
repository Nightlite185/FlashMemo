using FlashMemo.Model.Domain;
using FlashMemo.Model.Persistence;
using FlashMemo.Repositories;
using FlashMemo.Services;
using FlashMemo.ViewModel.Factories;
using FlashMemo.ViewModel.Windows;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace FlashMemo.Tests.ServiceTests;

public sealed class DbSeederTests : IDisposable
{
    private readonly string testDirectory = Path.Combine(
        Path.GetTempPath(), "FlashMemo.Tests", Guid.NewGuid().ToString("N"));
    private string DataDirectory => Path.Combine(testDirectory, "Data");
    private string DatabasePath => Path.Combine(DataDirectory, AppDbContext.DbFileName);

    [Fact]
    public async Task TrySeedAsync_OnFreshNestedDirectory_CreatesDatabaseMigratesAndSeedsRequiredRows()
    {
        Directory.Exists(DataDirectory).Should().BeFalse();
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);

        await using (var db = CreateContext(DatabasePath))
        {
            var seeder = new DbSeeder(
                db, Helpers.GetMapper(), Helpers.GetSafetyNet(dialogs.Object), DataDirectory);

            (await seeder.TrySeedAsync()).Should().BeTrue();
            (await seeder.TrySeedAsync()).Should().BeTrue();
        }

        await using var verificationDb = CreateContext(DatabasePath);

        File.Exists(DatabasePath).Should().BeTrue();
        (await verificationDb.Database.GetAppliedMigrationsAsync()).Should().NotBeEmpty();
        (await verificationDb.DeckOptions.SingleAsync()).Id.Should().Be(-1);
        (await verificationDb.AppSessionData.SingleAsync()).Id.Should().Be(-1);
        dialogs.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task TrySeedAsync_OnExistingDatabase_EnablesTagConfirmationAndPreservesSavedData()
    {
        Directory.CreateDirectory(DataDirectory);
        await using (var db = CreateContext(DatabasePath))
        {
            await db.GetService<IMigrator>().MigrateAsync("20260916131324_InitialCreate");
            await db.Database.ExecuteSqlRawAsync("""
                INSERT INTO Users (Id, Name, Created, Options_DayStartOffset,
                    Options_ShowReviewTimer, Options_TimerStopsOnReveal,
                    Options_IncludeLessonsInReviewLimit, Options_IntervalScalingOnOverdueness,
                    Options_ShowHeatmap, Options_ConfirmCardDeletion, Options_ConfirmDeckDeletion,
                    Options_ConfirmPresetDeletion, Options_ConfirmUserDeletion)
                VALUES (7, 'Existing user', '2026-09-16', 6, 1, 0, 1, 0, 0, 0, 1, 0, 1);
                INSERT INTO AppSessionData (Id, LastLoadedUserId) VALUES (-1, 7);
                INSERT INTO Tags (Id, UserId, Name) VALUES (3, 7, 'Existing tag');
                """);
        }

        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        await using (var db = CreateContext(DatabasePath))
        {
            var seeder = new DbSeeder(
                db, Helpers.GetMapper(), Helpers.GetSafetyNet(dialogs.Object), DataDirectory);

            (await seeder.TrySeedAsync()).Should().BeTrue();
            (await seeder.TrySeedAsync()).Should().BeTrue();
        }

        await using var verificationDb = CreateContext(DatabasePath);
        (await verificationDb.Database.GetPendingMigrationsAsync()).Should().BeEmpty();
        var user = await verificationDb.Users.SingleAsync();
        user.Id.Should().Be(7);
        user.Name.Should().Be("Existing user");
        user.Options.Should().Be(new UserOptions
        {
            DayStartOffset = 6,
            ShowReviewTimer = true,
            IncludeLessonsInReviewLimit = true,
            ConfirmDeckDeletion = true,
            ConfirmUserDeletion = true,
            ConfirmTagDeletion = true,
            CheckDuplicates = true
        });
        var session = await verificationDb.AppSessionData.SingleAsync();
        session.LastLoadedUserId.Should().Be(user.Id);
        session.LastImportDir.Should().BeNull();
        session.LastExportDir.Should().BeNull();
        var tag = await verificationDb.Tags.SingleAsync();
        tag.Name.Should().Be("Existing tag");
        tag.UserId.Should().Be(user.Id);
        dialogs.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("20261208180902_AddConfirmTagDeletion")]
    [InlineData("20261212191146_AddDuplicateCardDetection")]
    public Task Upgrade_LegacyProfilesCanLogInAndDeleteDecksAndProfiles(string migration) => Helpers.RunOnSta(async () =>
    {
        Directory.CreateDirectory(DataDirectory);
        var factory = new Mock<IDbContextFactory<AppDbContext>>();
        factory.Setup(f => f.CreateDbContext()).Returns(() => CreateContext(DatabasePath));
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        var serializer = new XamlNoteSerializer();
        var candidate = serializer.Deserialize("  Legacy front  ", "Legacy back\n");

        await using (var db = factory.Object.CreateDbContext())
        {
            await db.GetService<IMigrator>().MigrateAsync(migration);
            await db.Database.ExecuteSqlRawAsync("INSERT INTO AppSessionData (Id) VALUES (-1);");
        }

        await new TestsDbSeeder(factory.Object).SeedDefault();
        await using (var db = factory.Object.CreateDbContext())
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO Users (Id, Name, Created, Options_DayStartOffset,
                    Options_ShowReviewTimer, Options_TimerStopsOnReveal,
                    Options_IncludeLessonsInReviewLimit, Options_IntervalScalingOnOverdueness,
                    Options_ShowHeatmap, Options_ConfirmCardDeletion, Options_ConfirmDeckDeletion,
                    Options_ConfirmPresetDeletion, Options_ConfirmUserDeletion, Options_ConfirmTagDeletion)
                VALUES (7, 'Existing user', '2026-09-16', 6, 1, 0, 1, 0, 0, 0, 1, 0, 1, 1),
                    (8, 'Other user', '2026-09-16', 6, 1, 0, 1, 0, 0, 0, 1, 0, 1, 1);
                INSERT INTO Decks (Id, Name, Created, UserId, OptionsId)
                VALUES (7, 'Existing deck', '2026-09-16', 7, -1), (8, 'Other deck', '2026-09-16', 8, -1);
                INSERT INTO Notes (Id, NoteType, FrontContent, BackContent)
                VALUES (7, 'Standard', {candidate.FrontContent}, {candidate.BackContent}),
                    (8, 'Standard', {candidate.FrontContent}, {candidate.BackContent});
                INSERT INTO Cards (Id, UserId, NoteId, DeckId, Created, IsBuried, IsSuspended, Interval, State)
                VALUES (7, 7, 7, 7, '2026-09-16', 0, 0, '00:00:00', 0), (8, 8, 8, 8, '2026-09-16', 0, 0, '00:00:00', 0);
                INSERT INTO Tags (Id, UserId, Name) VALUES (7, 7, 'Legacy tag'), (8, 8, 'Other tag');
                INSERT INTO CardEntityTag (CardsId, TagsId) VALUES (7, 7), (8, 8);
                INSERT INTO CardLogs (Id, UserId, CardId, Action, NewCardState, TimeStamp)
                VALUES (7, 7, 7, 0, 0, '2026-09-16'), (8, 8, 8, 0, 0, '2026-09-16');
                INSERT INTO UserSessionCaches (UserId, LastUsedDeckId) VALUES (8, 8);
                """);
            var presets = new DeckOptionsService(factory.Object, Helpers.GetMapper());
            var custom = await presets.CreateNew(DeckOptions.CreateNew("Other preset", 8));
            await presets.AssignToDeck(8, custom.Id);

            var seeder = new DbSeeder(db, Helpers.GetMapper(), Helpers.GetSafetyNet(dialogs.Object), DataDirectory);
            (await seeder.TrySeedAsync()).Should().BeTrue();
        }

        var boot = new Mock<IMainWindowBootstrapper>(MockBehavior.Strict);
        MainVM? active = null;
        boot.Setup(service => service.EnsureReadyForSwitch()).Returns(true);
        boot.Setup(service => service.ActivateMainVM(It.IsAny<MainVM>())).Callback<MainVM>(vm => active = vm);

        // Use the startup services with the migrated test database and a headless main-window handoff.
        var registrations = App.ConfigureServices(Path.Combine(testDirectory, "Logs"));
        registrations.AddSingleton<IDbContextFactory<AppDbContext>>(factory.Object);
        registrations.AddScoped(_ => CreateContext(DatabasePath));
        registrations.AddSingleton<IDialogService>(dialogs.Object);
        registrations.AddSingleton<IMainWindowBootstrapper>(boot.Object);
        await using var services = registrations.BuildServiceProvider();
        var session = services.GetRequiredService<ILastSessionService>();
        await session.LoadAppSessionAsync();
        var hasher = services.GetRequiredService<INoteHasher>();
        hasher.TryRegenerate(candidate).Should().BeTrue();
        var query = services.GetRequiredService<ICardQueryService>();
        (await query.TryHasDuplicates(candidate, 7)).Should().BeFalse();

        try
        {
            var login = services.GetRequiredService<ILoginService>();
            (await login.ChangeUser(7)).Should().BeTrue();
            var main = active.Should().BeOfType<MainVM>().Subject;
            main.UserId.Should().Be(7);
            session.LastUserId.Should().Be(7);
            var decks = main.CurrentDisplay.Should().BeOfType<DecksVM>().Subject;
            var deck = decks.DeckTree.Should().ContainSingle().Which;
            deck.Id.Should().Be(7);

            (await query.TryHasDuplicates(candidate, 7)).Should().BeTrue();
            (await query.TryHasDuplicates(candidate, 8)).Should().BeFalse();
            await using (var verification = factory.Object.CreateDbContext())
            {
                (await verification.Database.GetPendingMigrationsAsync()).Should().BeEmpty();
                (await verification.AppSessionData.SingleAsync()).LastLoadedUserId.Should().Be(7);
                var notes = await verification.Set<StandardNote>().ToDictionaryAsync(note => note.Id);
                notes[7].HashedContent.Should().Equal(candidate.HashedContent!);
                notes[7].FrontContent.Should().Be(candidate.FrontContent);
                notes[7].BackContent.Should().Be(candidate.BackContent);
                notes[8].HashedContent.Should().BeNull();

                var card = await verification.Cards.Include(c => c.User).Include(c => c.Tags)
                    .Include(c => c.CardLogs).SingleAsync(c => c.Id == 7);
                card.User.Id.Should().Be(7);
                card.Tags.Select(tag => tag.Id).Should().Equal(7L);
                card.CardLogs.Select(log => log.Id).Should().Equal(7L);
            }

            dialogs.Setup(service => service.ShowWarning(It.Is<string>(message => message.Contains("Existing deck")),
                "Delete deck?", DialogButtons.YesNo)).Returns(DialogResult.Yes);
            decks.SelectedDecks.Add(deck);
            await decks.RemoveDeckCommand.ExecuteAsync(null);
            decks.DeckTree.Should().BeEmpty();
            await using (var verification = factory.Object.CreateDbContext())
            {
                var otherDeck = await verification.Decks.Include(d => d.Options).SingleAsync();
                otherDeck.Id.Should().Be(8);
                otherDeck.Options.UserId.Should().Be(8);
                otherDeck.Options.Name.Should().Be("Other preset");
                (await verification.UserSessionCaches.SingleAsync(cache => cache.UserId == 8))
                    .LastUsedDeckId.Should().Be(otherDeck.Id);
                (await verification.Cards.Select(c => c.Id).ToArrayAsync()).Should().Equal(8L);
                (await verification.CardLogs.SingleAsync(log => log.Id == 7)).CardId.Should().BeNull();
                (await verification.Tags.CountAsync()).Should().Be(2);
            }

            var builder = services.GetRequiredService<IUserVMBuilder>();
            var chooser = new UserSelectVM(services.GetRequiredService<IUserRepo>(), builder,
                login, session, services.GetRequiredService<IUserOptionsService>(), NullLogger<UserSelectVM>.Instance,
                dialogs.Object, services.GetRequiredService<SafetyNet>(), services.GetRequiredService<FlameExportVMF>(),
                services.GetRequiredService<FlameImportVMF>(), currentUserId: 7)
            {
                Users = [.. await builder.BuildAllCounted()]
            };
            var other = chooser.Users.Single(user => user.Id == 8);
            other.CardCount.Should().Be(1);
            dialogs.Setup(service => service.ShowWarning(It.Is<string>(message => message.Contains("Other user")),
                "Delete user?", DialogButtons.YesNo)).Returns(DialogResult.Yes);
            await chooser.RemoveUserCommand.ExecuteAsync(other);
            chooser.Users.Should().ContainSingle().Which.Id.Should().Be(7);

            await using var remaining = factory.Object.CreateDbContext();
            (await remaining.Users.Select(user => user.Id).ToArrayAsync()).Should().Equal(7L);
            (await remaining.Decks.CountAsync()).Should().Be(0);
            (await remaining.Cards.CountAsync()).Should().Be(0);
            (await remaining.Set<Note>().AnyAsync(note => note.Id == 8)).Should().BeFalse();
            (await remaining.DeckOptions.SingleAsync()).Id.Should().Be(DeckOptions.DefaultId);
            (await remaining.UserSessionCaches.AnyAsync(cache => cache.UserId == 8)).Should().BeFalse();
            (await remaining.Tags.Select(tag => tag.UserId).ToArrayAsync()).Should().Equal(7L);
            var orphan = await remaining.CardLogs.SingleAsync();
            orphan.UserId.Should().Be(7);
            orphan.CardId.Should().BeNull();
            (await remaining.AppSessionData.SingleAsync()).LastLoadedUserId.Should().Be(7);
            dialogs.VerifyAll();
            dialogs.VerifyNoOtherCalls();
            boot.VerifyAll();
            boot.VerifyNoOtherCalls();
        }
        finally { active?.OnClosed(); }
    });

    [Theory]
    [InlineData("directory")]
    [InlineData("migration")]
    [InlineData("preset seed")]
    [InlineData("session seed")]
    public async Task TrySeedAsync_OnFailure_LogsExplainsAndReturnsFalseWithoutRetrying(string failingStep)
    {
        Directory.CreateDirectory(testDirectory);

        if (failingStep == "directory")
            await File.WriteAllTextAsync(DataDirectory, "A file blocks the data directory.");
        else
            Directory.CreateDirectory(DataDirectory);

        if (failingStep == "migration")
            await File.WriteAllTextAsync(DatabasePath, "This is not a SQLite database.");

        await using var db = CreateContext(DatabasePath);

        if (failingStep is "preset seed" or "session seed")
        {
            await db.Database.MigrateAsync();
            string triggerSql = failingStep == "preset seed"
                ? "CREATE TRIGGER FailSeed BEFORE INSERT ON DeckOptions BEGIN SELECT RAISE(ABORT, 'Seed failed'); END;"
                : "CREATE TRIGGER FailSeed BEFORE INSERT ON AppSessionData BEGIN SELECT RAISE(ABORT, 'Seed failed'); END;";
            await db.Database.ExecuteSqlRawAsync(triggerSql);
        }

        var logger = new Mock<ILogger<SafetyNet>>();
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        dialogs.Setup(service => service.ShowError(
                It.Is<string>(message => message.Contains("database") && message.Contains("will close")),
                "Error", DialogButtons.OK))
            .Returns(DialogResult.OK);
        var seeder = new DbSeeder(
            db, Helpers.GetMapper(), new SafetyNet(logger.Object, dialogs.Object), DataDirectory);

        (await seeder.TrySeedAsync()).Should().BeFalse();

        logger.Verify(log => log.Log(
            LogLevel.Error, It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(),
            It.Is<Exception>(error => error != null),
            It.IsAny<Func<It.IsAnyType, Exception?, string>>()), Times.Once);
        dialogs.Verify(service => service.ShowError(
            It.IsAny<string>(), "Error", DialogButtons.OK), Times.Once);
        dialogs.VerifyNoOtherCalls();

        if (failingStep is "preset seed" or "session seed")
        {
            await using var verificationDb = CreateContext(DatabasePath);
            (await verificationDb.AppSessionData.AnyAsync()).Should().BeFalse();
            (await verificationDb.DeckOptions.CountAsync())
                .Should().Be(failingStep == "session seed" ? 1 : 0);
        }
    }

    private static AppDbContext CreateContext(string databasePath)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite($"Data Source={databasePath};Pooling=False")
            .Options;

        return new AppDbContext(options);
    }

    public void Dispose()
    {
        string testRoot = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "FlashMemo.Tests"))
            + Path.DirectorySeparatorChar;
        string target = Path.GetFullPath(testDirectory);

        if (target.StartsWith(testRoot, StringComparison.OrdinalIgnoreCase)
            && Directory.Exists(target))
        {
            Directory.Delete(target, recursive: true);
        }
    }
}