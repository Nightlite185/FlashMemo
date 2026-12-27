using System.IO;
using FlashMemo.Model;
using FlashMemo.Model.Persistence;
using FlashMemo.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace FlashMemo.Services;

public class LastSessionService(IDbContextFactory<AppDbContext> factory, ILogger<LastSessionService> logger) : DbDependentClass(factory), ILastSessionService
{
    #region variables & properties

    private AppSessionData appSession = null!;
    private UserSessionCache? userCache;

    //* ONLY Last user has eager saving - we dont wait till app close. Everything else waits.
    public long? LastUserId => appSession.LastLoadedUserId;
    public string? LastExportDir => appSession.LastExportDir;
    public string? LastImportDir => appSession.LastImportDir;

    public Filters? LastFilters
    {
        get => GetUserCache()?.LastFilters;
        set => GetUserCache()?.LastFilters = value;
    }
    public long? LastDeckId
    {
        get => GetUserCache()?.LastUsedDeckId;
        set => GetUserCache()?.LastUsedDeckId = value;
    }
    #endregion

    #region public methods
    public async Task LoadAppSessionAsync()
    {
        await using var db = GetDb;
        appSession = await db.AppSessionData.SingleAsync();
    }

    public async Task SaveStateAsync()
    {
        var savingCache = userCache;
        await using var db = GetDb;

        if (savingCache is not null)
        {
            bool exists = await db.UserSessionCaches
                .AnyAsync(cache => cache.UserId == savingCache.UserId);

            if (exists) db.UserSessionCaches
                .Update(savingCache);

            else db.UserSessionCaches
                .Add(savingCache);
        }

        await db.SaveChangesAsync();

        await db.AppSessionData.Where(s => s.Id == appSession.Id)
            .ExecuteUpdateAsync(opt => opt
                .SetProperty(s => s.LastImportDir, LastImportDir)
                .SetProperty(s => s.LastExportDir, LastExportDir));
    }

    //* Loading only changes in-memory state; SaveStateAsync persists it later.
    //* this methods handles its own failures.
    public async Task TryLoadUserCacheAsync(long userId)
    {
        UserSessionCache? loadedCache = null;
        
        try
        {
            await using var db = GetDb;
            loadedCache = await db.UserSessionCaches
                .AsNoTracking()
                .SingleOrDefaultAsync(cache => cache.UserId == userId);
        }

        catch (Exception e)
        {
            logger.LogError(e,
                "Failed to load the session cache for user {UserId}; using defaults", userId);
        }

        //* intentional trade-off: when the cache loading fails, replace it with defaults
        //* to avoid additional complexity and book-keeping.
        this.userCache = loadedCache ?? new UserSessionCache
        {
            UserId = userId,
            LastFilters = Filters.GetEmpty(userId)
        };
    }

    public Task SetLastUserAsync(long userId) => SaveLastUserAsync(userId);
    public Task ClearLastUserAsync() => SaveLastUserAsync(null);

    public void UpdateLastImport(string path)
        => TryUpdateDir(path, isImport: true);

    public void UpdateLastExport(string path)
        => TryUpdateDir(path, isImport: false);
    #endregion

    #region private methods
    private void TryUpdateDir(string path, bool isImport)
    {
        if (!Path.IsPathFullyQualified(path.AsSpan()))
            return;

        try
        {
            string? dir = Path.GetDirectoryName(Path.GetFullPath(path));
            if (dir is null) return;

            if (isImport) appSession.LastImportDir = dir;
            else appSession.LastExportDir = dir;
        }

        catch (Exception e)
        {
            logger.LogWarning(e,
                "Failed to update the last {Direction} directory", isImport ? "import" : "export");
        }
    }

    private UserSessionCache? GetUserCache()
    {
        if (userCache is not null)
            return userCache;

        logger.LogError("A user session cache must be loaded before it can be accessed.");
        return null;
    }

    private async Task SaveLastUserAsync(long? userId)
    {
        await using var db = GetDb;

        await db.AppSessionData.ExecuteUpdateAsync(opt => opt
            .SetProperty(p => p.LastLoadedUserId, userId));

        appSession.LastLoadedUserId = userId;
    }

    #endregion
}