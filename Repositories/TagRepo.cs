using FlashMemo.Model.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.Sqlite;

namespace FlashMemo.Repositories;

public class TagRepo(IDbContextFactory<AppDbContext> factory): DbDependentClass(factory), ITagRepo
{
    private const int SqliteUniqueConstraint = 2067;

    public async Task<ICollection<Tag>> GetFromUser(long userId)
    {
        await using var db = GetDb;
        return await db.Tags
            .Where(t => t.UserId == userId)
            .AsNoTracking()
            .ToArrayAsync();
    }
    public async Task<ICollection<Tag>> GetFromCard(long cardId)
    {
        await using var db = GetDb;
        return await db.Cards
            .AsNoTracking()
            .Include(c => c.Tags)
            .Where(c => c.Id == cardId)
            .Select(c => c.Tags)
            .SingleAsync();
    }
    public async Task<(Tag Tag, bool alreadyExisted)> GetOrCreate(Tag newTag)
    {
        await using var db = GetDb;

        // Query db's own name collation, rather than trusting a window's cached suggestions.
        Task<Tag?> findExisting() => db.Tags.AsNoTracking()
            .SingleOrDefaultAsync(t => t.UserId == newTag.UserId && t.Name == newTag.Name);

        if (await findExisting() is Tag existing)
            return (existing, true);

        await db.Tags.AddAsync(newTag);

        try
        {
            await db.SaveChangesAsync();
            return (newTag, false);
        }

        catch (DbUpdateException e) when (e.InnerException is SqliteException { SqliteExtendedErrorCode: SqliteUniqueConstraint })
        {
            // Another caller may have created this same user/name after our lookup.
            // Other persistence failures still propagate to the caller's SafetyNet.
            if (await findExisting() is Tag concurrent)
                return (concurrent, true);

            throw;
        }
    }
    public async Task Remove(long tagId)
    {
        await using var db = GetDb;
        await db.Tags
            .Where(t => t.Id == tagId)
            .ExecuteDeleteAsync();
    }
    public async Task Remove(IEnumerable<long> ids)
    {
        await using var db = GetDb;
        await db.Tags
            .Where(t => ids.Contains(t.Id))
            .ExecuteDeleteAsync();
    }
    /// <inheritdoc/>
    /// <exception cref="DbUpdateConcurrencyException"></exception>
    public async Task<bool> TryRename(long id, string newName)
    {
        await using var db = GetDb;

        try
        {
            int updated = await db.Tags
                .Where(tag => tag.Id == id)
                .ExecuteUpdateAsync(opt => opt
                .SetProperty(t => t.Name, newName));

            if (updated == 0)
                throw new DbUpdateConcurrencyException(
                "The tag no longer exists.");

            return true;
        }

        catch (SqliteException e)
        when (e.SqliteExtendedErrorCode == SqliteUniqueConstraint){ 
            return false; 
        }
    }
    public async Task<Tag> GetById(long tagId)
    {
        await using var db = GetDb;
        return await db.Tags
            .AsNoTracking()
            .SingleAsync(t => t.Id == tagId);
    }
    public async Task<IReadOnlyCollection<Tag>> GetInvalidTags(long userId)
    {
        return (await GetFromUser(userId))
            .Where(t => !t.HasValidName())
            .ToArray();
    }
}