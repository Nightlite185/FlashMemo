using FlashMemo.Model.Persistence;
using FlashMemo.Services;
using FlashMemo.Tests.Fakes.Model;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace FlashMemo.Tests.ServiceTests;

[Collection("WPF")]
public class SessionExitTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExitSave_PersistsBothDirectoriesWithOrWithoutAnActiveProfile(bool hasProfile)
    {
        using var factory = new FakeDbFactory();
        await new TestsDbSeeder(factory).SeedDefault();
        var session = new LastSessionService(factory, NullLogger<LastSessionService>.Instance);
        await session.LoadAppSessionAsync();

        if (hasProfile)
        {
            await using var db = factory.CreateDbContext();
            var user = UserEntity.Create("Active profile");
            db.Users.Add(user);
            await db.SaveChangesAsync();
            await session.TryLoadUserCacheAsync(user.Id);
            await session.SetLastUserAsync(user.Id);
        }

        const string import = @"C:\FlashMemoTests\Import";
        const string export = @"C:\FlashMemoTests\Export";
        session.UpdateLastImport(Path.Combine(import, "profile.flamepkg"));
        session.UpdateLastExport(Path.Combine(export, "cards.csv"));
        session.LastImportDir.Should().Be(import);
        session.LastExportDir.Should().Be(export);

        await using (var db = factory.CreateDbContext())
        {
            var stored = await db.AppSessionData.SingleAsync();
            stored.LastImportDir.Should().BeNull();
            stored.LastExportDir.Should().BeNull();
        }

        IMainWindowBootstrapper bootstrapper = new MainWindowBootstrapper(null!, session,
            NullLogger<MainWindowBootstrapper>.Instance, Mock.Of<IDialogService>());
        await bootstrapper.SaveSessionOnExitAsync();

        await using var verification = factory.CreateDbContext();
        var saved = await verification.AppSessionData.SingleAsync();
        saved.LastImportDir.Should().Be(import);
        saved.LastExportDir.Should().Be(export);
        saved.LastLoadedUserId.Should().Be(session.LastUserId);
        (await verification.UserSessionCaches.AnyAsync()).Should().Be(hasProfile);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExitSave_WaitsForPersistenceAndOnlyLogsFailures(bool succeeds)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var session = new Mock<ILastSessionService>();
        session.Setup(service => service.SaveStateAsync()).Returns(completion.Task);
        var logger = new Mock<ILogger<MainWindowBootstrapper>>();
        var bootstrapper = new MainWindowBootstrapper(null!, session.Object, logger.Object,
            Mock.Of<IDialogService>());

        var saving = bootstrapper.SaveSessionOnExitAsync();
        saving.IsCompleted.Should().BeFalse();
        var failure = new IOException("Save failed");
        if (succeeds)
            completion.SetResult();
        else
            completion.SetException(failure);
        await saving;

        session.Verify(service => service.SaveStateAsync(), Times.Once);
        logger.Verify(service => service.Log(LogLevel.Error, It.IsAny<EventId>(),
            It.IsAny<It.IsAnyType>(), failure, It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            succeeds ? Times.Never() : Times.Once());
    }
}