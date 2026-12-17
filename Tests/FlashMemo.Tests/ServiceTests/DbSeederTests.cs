using FlashMemo.Model.Persistence;
using FlashMemo.Services;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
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
        (await verificationDb.AppSessionData.SingleAsync()).LastLoadedUserId.Should().Be(user.Id);
        var tag = await verificationDb.Tags.SingleAsync();
        tag.Name.Should().Be("Existing tag");
        tag.UserId.Should().Be(user.Id);
        dialogs.VerifyNoOtherCalls();
    }

    [Fact]
    public Task Upgrade_BackfillsLegacyCardsForOnlyTheSelectedUser() => Helpers.RunOnSta(async () =>
    {
        Directory.CreateDirectory(DataDirectory);
        var factory = new Mock<IDbContextFactory<AppDbContext>>();
        factory.Setup(f => f.CreateDbContext()).Returns(() => CreateContext(DatabasePath));
        var serializer = new XamlNoteSerializer();
        var candidate = serializer.Deserialize("  Legacy front  ", "Legacy back\n");

        await using (var db = factory.Object.CreateDbContext())
            await db.GetService<IMigrator>().MigrateAsync("20261208180902_AddConfirmTagDeletion");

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
                INSERT INTO Tags (Id, UserId, Name) VALUES (7, 7, 'Legacy tag');
                INSERT INTO CardEntityTag (CardsId, TagsId) VALUES (7, 7);
                INSERT INTO CardLogs (Id, UserId, CardId, Action, NewCardState, TimeStamp)
                VALUES (7, 7, 7, 0, 0, '2026-09-16');
                """);
            await db.Database.MigrateAsync();
        }

        var net = Helpers.GetSafetyNet();
        var hasher = new NoteHasher(serializer, net, factory.Object, NullLogger<NoteHasher>.Instance);
        hasher.TryRegenerate(candidate).Should().BeTrue();
        var query = new CardQueryService(factory.Object, null!, null!, net);
        (await query.TryHasDuplicates(candidate, 7)).Should().BeFalse();

        await hasher.HashExistingNotes(7);

        (await query.TryHasDuplicates(candidate, 7)).Should().BeTrue();
        (await query.TryHasDuplicates(candidate, 8)).Should().BeFalse();
        await using var verification = factory.Object.CreateDbContext();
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