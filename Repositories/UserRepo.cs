using FlashMemo.Model.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FlashMemo.Repositories;

public class UserRepo(IDbContextFactory<AppDbContext> dbFactory): DbDependentClass(dbFactory), IUserRepo
{
    public async Task<ICollection<UserEntity>> GetAllAsync()
    {
        await using var db = GetDb;

        return await db.Users
            .AsNoTracking()
            .ToArrayAsync();
    }

    /// <returns>The graph of user's entire collection; cards, decks, logs, tags, deck option presets, etc.</returns>
    public async Task<UserEntity> GetWithEverything(long userId)
    {
        await using var db = GetDb;

        return await db.Users
            .AsTracking()
            .AsSplitQuery()
            .Include(u => u.DeckOptionPresets)
            .Include(u => u.Tags)
            .Include(u => u.CardLogs)
            .Include(u => u.Decks)
                .ThenInclude(d => d.ChildrenDecks)
            .Include(u => u.Decks)
                .ThenInclude(d => d.Cards)
                    .ThenInclude(c => c.CardLogs)
            .Include(u => u.Decks)
                .ThenInclude(d => d.Cards)
                    .ThenInclude(c => c.Tags)
            .Include(u => u.Decks)
                .ThenInclude(d => d.Options)
            
            .SingleAsync(u => u.Id == userId);
    }
    public async Task Remove(long userId)
    {
        await using var db = GetDb;

        await db.Users
            .Where(u => u.Id == userId)
            .ExecuteDeleteAsync();
    }
    public async Task Rename(long userId, string newName)
    {
        await using var db = GetDb;

        await db.Users
            .Where(u => u.Id == userId)
            .ExecuteUpdateAsync(u => u.SetProperty(
                u => u.Name, newName
            ));
    }
    public async Task<UserEntity> CreateNew(UserEntity toAdd)
    {
        await using var db = GetDb;

        await db.Users.AddAsync(toAdd);
        await db.SaveChangesAsync();
        return toAdd;
    }
}
