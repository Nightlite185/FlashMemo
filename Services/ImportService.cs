using System.Globalization;
using System.IO;
using CsvHelper;
using FlashMemo.Helpers;
using FlashMemo.Model.Domain;
using FlashMemo.Model.Persistence;
using FlashMemo.Repositories;
using FlashMemo.ViewModel.Bases;
using Microsoft.EntityFrameworkCore;

namespace FlashMemo.Services;

/// <summary>Provides methods for importing cards. Those methods handle their own exceptions and shouldnt be wrapped in another layer of net from the VM.</summary>
public class ImportService(IDbContextFactory<AppDbContext> dbFactory, IDialogService dialogs, SafetyNet net, INoteSerializer serializer) : DbDependentClass(dbFactory)
{
    #region public methods
    public async Task<bool> TryImportTxtAsync(string path, string fieldSep, NoteSeparator noteSep, IDeckMeta deck)
    {
        if (!AssertValidPath(path))
            return false;

        var read = await net.TryUnsafe(
            action: () => File.ReadAllTextAsync(path),
            actionTried: "read the file at given path",
            retry: true);

        if (!read.Success) return false;

        var notes = read.Value
            .Split(noteSep.ToChar())
            .Select(c => c.Split(fieldSep))
            .ToArray();

        var cards = new List<CardEntity>(capacity: notes.Length);

        foreach(var note in notes)
        {
            if (note.Length != 2)
            {
                InvalidContentDialog();
                return false;
            }
            
            cards.Add(CardEntity.CreateNew(
                note: serializer.Deserialize(note[0], note[1]),
                deck, tags: []
            ));
        }

        return await TryAddCards(cards);
    }

    public async Task<bool> TryImportCsvAsync(string path, IDeckMeta deck)
    {
        if (!AssertValidPath(path))
            return false;

        using var reader = new StreamReader(path);
        using var csv = new CsvReader(reader, CultureInfo.InvariantCulture);
        csv.Context.RegisterClassMap<CsvImportMap>();
        
        var dtos = csv.GetRecords<CsvImportDTO>().ToArray();

        var process = await net.TryUnsafe(
            action: () => ProcessDTOs(dtos, deck),
            actionTried: "process the csv rows given in the file.",
            retry: true);

        if (!process.Success) return false;

        if (!await TryAddTags(process.Value.NewTagsFound))
            return false; // TODO: maybe add a dialog asking if they wanna proceed without tags instead of giving cards up.

        if (!await TryAddCards(process.Value.NewCards))
            return false;

        return true;
    }

    public async Task<bool> TryImportFlameAsync(string path, long deckId)
    {
        if (!AssertValidPath(path))
            return false;

        throw new NotImplementedException();
    }
    #endregion
    
    #region private helpers
    private void InvalidContentDialog()
    {
        dialogs.ShowError(
            "content at given path has invalid format. Make sure it matches the separators given.");
    }

    private bool AssertValidPath(string path)
    {
        if (!Path.Exists(path))
        {
            dialogs.ShowInvalidPath();
            return false;
        }

        return true;
    }

    private async Task<bool> TryAddCards(IEnumerable<CardEntity> cards)
    {
        async Task save()
        {
            await using var db = GetDb;

            await db.Cards.AddRangeAsync(cards);
            await db.SaveChangesAsync();
        }

        return await net.TryUnsafe(
            action: save,
            actionTried: "save the imported cards to database.",
            retry: false);
    }
    private async Task<bool> TryAddTags(IEnumerable<Tag> tags)
    {
        async Task save()
        {
            await using var db = GetDb;

            await db.Tags.AddRangeAsync(tags);
            await db.SaveChangesAsync();
        }

        return await net.TryUnsafe(
            action: save,
            actionTried: "add new tags (found on cards from import) to the database.",
            retry: false);
    }
    internal async Task<ProcessedCsvResult> ProcessDTOs(CsvImportDTO[] csvDtos, IDeckMeta targetDeck)
    {
        #region variables & setup
        var userId = targetDeck.UserId;
        var newTagsFound = new HashSet<Tag>();
        var cards = new List<CardEntity>(csvDtos.Length);

        await using var db = GetDb;

        var tagsByName = await db.Tags
            .Where(t => t.UserId == userId)
            .ToDictionaryAsync(t => GetTagKey(t.Name), StringComparer.Ordinal);

        var opt = await db.DeckOptions
            .SingleAsync(o => o.Id == targetDeck.OptionsId);
        #endregion
        
        foreach (var dto in csvDtos)
        {
            var cardTags = ProcessTags(
                dto.Tags, tagsByName,
                userId, newTagsFound);

            var note = serializer.Deserialize(
                dto.FrontContent, dto.BackContent);

            var card = CardEntity.CreateNew(
                note, targetDeck, cardTags);

            DtoToCard(dto, card, opt.Scheduling);

            cards.Add(card);
        }

        // returning tags that didnt exist so the caller can write them.
        // this method shouldnt write to db, for clarity and responsibility separation.
        return new(cards, newTagsFound);
    }
    private static IReadOnlySet<Tag> ProcessTags(string[] dtoTags, Dictionary<string, Tag> tagsByName,
                                                 long userId, HashSet<Tag> newTagsFound)
    {
        var tags = new HashSet<Tag>();

        foreach (string name in dtoTags)
        {
            string key = GetTagKey(name);

            if (!tagsByName.TryGetValue(key, out var tag))
            {
                tag = Tag.CreateNew(name, userId);
                tagsByName.Add(key, tag);
                newTagsFound.Add(tag);
            }

            tags.Add(tag);
        }

        return tags;
    }
    /// <summary>
    /// Creates a lookup key matching SQLite NOCASE, while preserving the original tag name.
    /// </summary>
    private static string GetTagKey(string name)
    {
        char[] chars = name.ToCharArray();

        for (int i = 0; i < chars.Length; i++)
        {
            ref char c = ref chars[i];

            // SQLite NOCASE ignores case only for ASCII letters (A-Z/a-z). Convert uppercase
            // A-Z to lowercase so "Study" and "STUDY" share the dictionary key "study".
            // Lowercase a-z already have the desired form. Leave digits, punctuation and all
            // non-ASCII characters unchanged: SQLite treats 'Ż' and 'ż' as distinct letters.
            // Lowercasing the whole name would incorrectly merge those non-ASCII names.
            if (c >= 'A' && c <= 'Z')
                c = char.ToLowerInvariant(c);
        }

        return new string(chars);
    }
    private static void DtoToCard(CsvImportDTO dto, CardEntity card, DeckOptionsEntity.SchedulingOpt opt)
    {
        var now = DateTime.Now;

        card.IsBuried = dto.IsBuried is true;
        card.IsSuspended = dto.IsSuspended is true;
        card.Created = dto.Created ?? DateTime.Now;
        card.LastModified = dto.LastModified;
        card.LastReviewed = dto.LastReviewed;
        
        // !!! === review state sensitive mapping === !!!
        switch (dto.State)
        {
            //! Missing state discards scheduling metadata and keeps the factory defaults.
            case null or CardState.New:
                return;

            case CardState.Learning:
                var stage = dto.LearningStage ?? LearningStage.I;
                if (!Enum.IsDefined(stage))
                    throw new ArgumentException("Invalid learning stage.", nameof(dto));

                card.State = CardState.Learning;
                card.LearningStage = stage;
                card.Due = dto.Due ?? now;
                card.Interval = dto.Interval ?? opt.LearningStages[stage];
                break;

            case CardState.Review:
                card.State = CardState.Review;
                card.LearningStage = null;
                card.Due = dto.Due ?? now;

                card.Interval = (dto.Interval is TimeSpan ts && ts > TimeSpan.Zero)
                    ? ts : TimeSpan.FromDays(opt.GraduateDayCount);

                break;

            default: throw new ArgumentException(
                "Invalid card state.", nameof(dto));
        }
    }
    #endregion

    internal readonly record struct ProcessedCsvResult(
        IReadOnlyList<CardEntity> NewCards,
        IReadOnlySet<Tag> NewTagsFound);
}