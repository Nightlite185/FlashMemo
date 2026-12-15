using FlashMemo.Model.Domain;
using FlashMemo.Model.Persistence;

namespace FlashMemo.Repositories;

public interface ICardRepo
{
    Task DeleteCards(IEnumerable<long> cardIds);
    Task<CardEntity> AddCard(CardEntity card);
    /// <summary>Includes Deck nav property with it.</summary>
    Task<CardEntity?> GetById(long cardId);
    Task<IEnumerable<CardEntity>> GetByIds(IEnumerable<long> cardIds);
}

public interface IDeckRepo
{
    ///<summary>ONLY UPDATES SCALARS, does not touch navs.</summary>
    Task SaveEditedDeck(Deck updated);
    Task RenameDeck(long id, string name);
    Task<bool> Exists(long id);
    Task<Deck> AddNewDeck(Deck deck);
    Task<IReadOnlySet<long>> RemoveDeck(long deckId);
    Task<Deck> GetFromCard(long cardId);
    Task<Deck?> GetById(long id);

    ///<returns>ILookup with key being the parent deck's Id, and value being IEnumerable of its children decks</returns>
    Task<ILookup<long?, Deck>> ParentIdChildrenLookup(long userId);
    
    ///<returns>first deck from the db. If no decks found -> null</returns>
    Task<Deck?> GetFirst(long userId);
    Task<IDeckMeta> GetDeckMetaById(long deckId);
}

public interface ITagRepo
{
    Task<ICollection<Tag>> GetFromUser(long userId);
    Task<ICollection<Tag>> GetFromCard(long cardId);
    Task<(Tag Tag, bool alreadyExisted)> GetOrCreate(Tag newTag);
    Task Remove(long tagId);
    Task Remove(IEnumerable<long> ids);
    /// <returns>'true' if there weren't any name collisions and succeeded in renaming, 'false' if there were collisions, and no db write was performed.</returns>
    Task<bool> TryRename(long id, string newName);
    Task<Tag> GetById(long tagId);
    Task<IReadOnlyCollection<Tag>> GetInvalidTags(long userId);
}

public interface IUserRepo
{
    Task<UserEntity> CreateNew(UserEntity toAdd);
    Task<ICollection<UserEntity>> GetAllAsync();
    Task<UserEntity> GetWithEverything(long userId);
    Task Rename(long userId, string newName);
    Task Remove(long userId);
}