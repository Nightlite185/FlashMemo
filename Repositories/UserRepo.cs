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

        // Tracking fixup connects the loaded decks to their parents and logs to their cards.
        return await db.Users
            .AsTracking()
            .AsSplitQuery()
            .Include(u => u.DeckOptionPresets)
            .Include(u => u.Tags)
            .Include(u => u.CardLogs)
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
        await using var transaction = await db.Database.BeginTransactionAsync();

        // Cards hold the note foreign key, so deleting a card can't cascade to its note.
        var noteIds = db.Cards.Where(card => card.UserId == userId).Select(card => card.NoteId);
        await db.Set<Note>()
            .Where(note => noteIds.Contains(note.Id))
            .ExecuteDeleteAsync();

        await db.Users
            .Where(u => u.Id == userId)
            .ExecuteDeleteAsync();

        await transaction.CommitAsync();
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