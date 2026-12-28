using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Unicode;
using CsvHelper;
using CsvHelper.TypeConversion;
using FlashMemo.Helpers;
using FlashMemo.Model.Domain;
using FlashMemo.Model.Persistence;
using FlashMemo.Repositories;
using FlashMemo.ViewModel.Bases;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace FlashMemo.Services;

/// <summary>Provides methods for importing cards. Those methods handle their own exceptions and shouldn't be wrapped in another layer of net from the VM.</summary>
public class ImportService(IDbContextFactory<AppDbContext> dbFactory, IDialogService dialogs, SafetyNet net,
                            INoteSerializer serializer, INoteHasher noteHasher, ILastSessionService lastSession,
                            ILogger<ImportService> logger): DbDependentClass(dbFactory), IImportService
{
    private static readonly TimeSpan MaxImportedInterval = TimeSpan.FromDays(3_650);
    private static readonly JsonSerializerOptions jsonOptions = new()
    {
        ReferenceHandler = ReferenceHandler.Preserve,
        RespectRequiredConstructorParameters = true
    };

    #region .TXT import
    public async Task<ImportResult?> TryImportTxtAsync(string path, string fieldSep, NoteSeparator noteSep, IDeckMeta deck)
    {
        if (!AssertValidPath(path, ".txt"))
            return null;

        var read = await net.TryUnsafe(
            action: () => ReadImportText(path),
            actionTried: "read the file at given path",
            retry: true);

        if (!read.Success || read.Value is not string content)
            return null;

        var text = PrepareTxtContent(content, noteSep);
        if (text is null) return new ImportResult(0, 0);

        var records = text.Split(noteSep.ToChar());
        var notes = ParseTxtRecords(records, fieldSep);
        if (notes is null) return null;

        if (notes.Count == 0)
            return new ImportResult(0, records.Length);

        var prepared = net.TryUnsafeSync(
            action: () => notes.Select(note => CardEntity.CreateNew(
                CreateImportedNote(note.front, note.back), deck, tags: [])).ToArray(),
            actionTried: "convert the text file into cards",
            retry: false);

        if (!prepared.Success) return null;

        await using var db = GetDb;
        bool saveSuccess = await TryAddCards(
            db, prepared.Value, retrySave: true);

        return saveSuccess ? new ImportResult(
            prepared.Value.Length, records.Length)
        : null;
    }
    private string? PrepareTxtContent(string content, NoteSeparator noteSep)
    {
        char delimiter = noteSep.ToChar();
        string text = noteSep == NoteSeparator.Enter
            ? content.ReplaceLineEndings("\n")
            : content;

        // TXT export writes a separator after the last note as well.
        if (text.EndsWith(delimiter))
            text = text[..^1];

        if (text.Length == 0)
        {
            NoCardsFoundDialog();
            return null;
        }

        return text;
    }
    private List<(string front, string back)>? ParseTxtRecords(IEnumerable<string> records, string fieldSep)
    {
        var notes = new List<(string front, string back)>();

        foreach (string record in records)
        {
            if (string.IsNullOrWhiteSpace(record))
                continue;

            var fields = record.Split(fieldSep);

            if (fields.Length != 2)
            {
                InvalidContentDialog();
                return null;
            }

            (var f1, var f2) = (fields[0], fields[1]);

            if (HasNoteContent(f1, f2))
                notes.Add((f1, f2));
        }

        return notes;
    }
    private void InvalidContentDialog() => dialogs.ShowError(
        "content at given path has invalid format. Make sure it matches the separators given.");
    #endregion

    #region .CSV import
    /// <summary>
    /// Offers retry or cancel for CSV read failures. Invalid encoding and invalid states, stages, intervals, or tags get an OK dialog.
    /// Canceling or rejecting the file returns <see langword="null"/> before any database writes.
    /// </summary>
    public async Task<ImportResult?> TryImportCsvAsync(string path, IDeckMeta deck)
    {
        if (!AssertValidPath(path, ".csv"))
            return null;

        var read = await net.TryUnsafe(
            action: () => ReadCsvRows(path),
            actionTried: "process the csv file; it may have been corrupted, or has invalid formatting.",
            retry: true);

        if (!read.Success || read.Value is not { } parsed)
            return null;

        var (rows, totalRows, invalidColumn) = parsed;
        
        if (invalidColumn is not null)
        {
            string message = $"The CSV has an invalid value in the '{invalidColumn}' column.";

            if (invalidColumn == "Tags")
                message += " Tag names must use ASCII characters without commas.";

            if (invalidColumn == CsvImportMap.IntervalDaysColumn)
                message += $" Intervals must be between 0 and {MaxImportedInterval.Days} days.";

            dialogs.ShowError(message);
            return null;
        }

        if (totalRows == 0)
            NoCardsFoundDialog();

        if (rows.Count == 0)
            return new ImportResult(0, totalRows);

        await using var db = GetDb;

        if (await TryProcessDTOs(db, rows, deck) is not { } processed)
            return null;

        if (!await TryAddTags(db, processed.NewTagsFound)
        || !await TryAddCards(db, processed.NewCards, retrySave: true))
            return null;

        return new ImportResult(processed.NewCards.Count, totalRows);
    }
    private async Task<CsvReadResult?> ReadCsvRows(string path)
    {
        var content = await ReadImportText(path);
        if (content is null) return null;

        using var reader = new StringReader(content);
        using var csv = new CsvReader(reader, CultureInfo.InvariantCulture);
        csv.Context.RegisterClassMap<CsvImportMap>();

        if (!await csv.ReadAsync())
            return new([], 0, null);

        csv.ReadHeader();
        csv.ValidateHeader<CsvImportDTO>();

        var rows = new List<CsvImportDTO>();
        int totalRows = 0;
        
        try
        {
            while (await csv.ReadAsync())
            {
                totalRows++;
                // Skip blank notes before parsing their optional metadata.
                if (!HasNoteContent(csv.GetField(CsvImportMap.FrontContentColumn),
                                    csv.GetField(CsvImportMap.BackContentColumn)))
                    continue;

                var row = csv.GetRecord<CsvImportDTO>();
                if (row.State is CardState state && !Enum.IsDefined(state))
                    return new([], totalRows, "State");

                if (row.LearningStage is LearningStage stage && !Enum.IsDefined(stage))
                    return new([], totalRows, "Learning stage");

                if (row.Interval is TimeSpan interval && (interval < TimeSpan.Zero || interval > MaxImportedInterval))
                    return new([], totalRows, CsvImportMap.IntervalDaysColumn);

                if (row.Tags.Any(name => !Tag.HasValidName(name)))
                    return new([], totalRows, "Tags");

                rows.Add(row);
            }
        }
        catch (TypeConverterException e) when (e.MemberMapData.Member?.Name is
            nameof(CsvImportDTO.State) or nameof(CsvImportDTO.LearningStage) or nameof(CsvImportDTO.Interval))
        {
            return new([], totalRows, e.MemberMapData.Names[0]);
        }

        return new(rows, totalRows, null);
    }
    private async Task<bool> TryAddTags(AppDbContext db, IEnumerable<Tag> tags)
    {
        // Stage new tags in the shared context; TryAddCards commits the whole import.
        return await net.TryUnsafe(
            action: () => db.Tags.AddRangeAsync(tags),
            actionTried: "prepare new tags found on the imported cards.",
            retry: false);
    }
    internal async Task<ProcessedCsvResult?> TryProcessDTOs(AppDbContext db, IReadOnlyCollection<CsvImportDTO> csvDtos, IDeckMeta targetDeck)
    {
        var lookup = await net.TryUnsafe(
            action: async () =>
            {
                var tagsByName = await db.Tags
                    .Where(tag => tag.UserId == targetDeck.UserId)
                    .ToDictionaryAsync(tag => GetTagKey(tag.Name), StringComparer.Ordinal);

                var opt = await db.DeckOptions.SingleAsync(
                    o => o.Id == targetDeck.OptionsId);

                return (tagsByName, opt.Scheduling);
            },
            actionTried: "load tags and deck settings for CSV import.",
            retry: true);

        if (!lookup.Success) return null;

        var (existingTags, scheduling) = lookup.Value;

        var conversion = net.TryUnsafeSync(
            action: () => ConvertCsvRows(csvDtos, targetDeck, existingTags, scheduling),
            actionTried: "convert CSV rows into cards and tags.",
            retry: false);

        return conversion.Success ? conversion.Value : null;
    }
    private ProcessedCsvResult ConvertCsvRows(IReadOnlyCollection<CsvImportDTO> csvDtos, IDeckMeta targetDeck,
        Dictionary<string, Tag> tagsByName, DeckOptionsEntity.SchedulingOpt scheduling)
    {
        var userId = targetDeck.UserId;
        var newTagsFound = new HashSet<Tag>();
        var cards = new List<CardEntity>(csvDtos.Count);

        foreach (var dto in csvDtos)
        {
            var cardTags = ProcessTags(
                dto.Tags, tagsByName,
                userId, newTagsFound);

            var note = CreateImportedNote(
                dto.FrontContent, dto.BackContent);

            var card = CardEntity.CreateNew(
                note, targetDeck, cardTags);

            DtoToCard(dto, card, scheduling);

            cards.Add(card);
        }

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

        if (dto.IsBuried is true)
        {
            card.IsBuried = true;
            card.BuriedDate = now; //* this needs setting since automatic unburial would ignore cards without that date.
        }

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
                card.State = CardState.Learning;
                card.LearningStage = stage;
                card.Due = dto.Due ?? now;
                card.Interval = opt.LearningStages[stage];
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
    private readonly record struct CsvReadResult(
        IReadOnlyCollection<CsvImportDTO> Rows,
        int TotalRows,
        string? InvalidColumn);
    internal readonly record struct ProcessedCsvResult(
        IReadOnlyList<CardEntity> NewCards,
        IReadOnlySet<Tag> NewTagsFound);
    #endregion

    #region .FlamePKG import
    public async Task<bool> TryImportUserAsync(UserEntity user)
    {
        return await net.TryUnsafe(async () =>
        {
            if (!ValidateFlame(user))
                return false;

            await using var db = GetDb;
            await CleanupFlame(user, db);

            db.Users.Add(user);

            var saved = await net.TryUnsafe(
                () => db.SaveChangesAsync(),
                actionTried: "persist the imported user.",
                retry: true);

            return saved.Success;
        },
        actionTried: "prepare the imported user profile",
        retry: false);
    }
    public async Task<UserEntity?> TryReadFlameAsync(string path)
    {
        if (!AssertValidPath(path, ".flamepkg"))
            return null;

        var deserial = await net.TryUnsafe(
            async () =>
            {
                await using var stream = new FileStream(
                    path, FileMode.Open, FileAccess.Read);

                if (!await ValidateHeader(stream))
                    return null;

                lastSession.UpdateLastImport(path);

                return await JsonSerializer
                    .DeserializeAsync<UserEntity>(stream, jsonOptions)
                    ?? throw new JsonException("Missing profile in the json file.");
            },
            actionTried: "process the FlamePKG file and convert it into a user.",
            retry: true
        );



        return deserial.Success ? deserial.Value : null;
    }
    private static async Task<bool> CleanupFlame(UserEntity user, AppDbContext db)
    {
        user.Id = 0;

        DeckOptionsEntity? defaultDeckOpt = null;

        foreach (var tag in user.Tags)
        {
            tag.Id = 0;
            tag.UserId = 0;
        }

        foreach (var log in user.CardLogs)
        {
            log.Id = 0;
            log.UserId = 0;

            if (log.CardId is not null && log.Card is not null)
                log.CardId = 0;

            else
            {
                // cardId FK being null means that the card was already deleted and it cascaded.
                // We need to preserve this instead of blindly setting 0 everywhere.
                log.CardId = null;
                log.Card = null;
            }
        }

        foreach (var deck in user.Decks)
        {
            deck.Id = 0;
            deck.UserId = 0;
            
            if (deck.ParentDeck is not null && deck.ParentDeckId is not null)
                deck.ParentDeckId = 0;

            else
            {
                deck.ParentDeck = null;
                deck.ParentDeckId = null;
            }

            if (deck.OptionsId != DeckOptions.DefaultId)
                deck.OptionsId = 0;

            else
            {
                deck.Options = defaultDeckOpt ??= await db.DeckOptions
                    .AsTracking().SingleAsync(d => d.Id == DeckOptions.DefaultId);
            }

            foreach (var card in deck.Cards)
            {
                card.Id = 0;
                card.UserId = 0;
                card.DeckId = 0;   
                card.NoteId = 0;
                card.Note.Id = 0;
            }
        }

        foreach (var opt in user.DeckOptionPresets)
        {
            // ik this should never contain the default preset, but lets handle it just to be safe.
            if (opt.Id == DeckOptions.DefaultId)
                opt.UserId = null;

            else
            {
                opt.Id = 0;
                opt.UserId = 0;
            }
        }
    
        return true;
    }
    private bool ValidateFlame(UserEntity user)
    {
        string? error = FlamePackageValidator
            .GetValidationError(user, logger);
        
        if (error is not null)
        {
            dialogs.ShowError(error);
            return false;
        }

        return TryValidateNotes(user);
    }
    private bool TryValidateNotes(UserEntity user)
    {
        var notes = user.Decks
            .SelectMany(d => d.Cards)
            .Select(c => c.Note)
            .OfType<StandardNote>()
            .Distinct();

        var validation = net.TryUnsafeSync(() =>
            {
                foreach (var n in notes)
                {
                    XamlValidator.Validate(n.FrontContent);
                    XamlValidator.Validate(n.BackContent);
                }
                return true;
            },
            actionTried: "validate the imported notes' rich-text content",
            retry: false);

        return validation.Success;
    }
    private async Task<bool> ValidateHeader(FileStream stream)
    {
        const string headerStr = IExportService.FlameHeaderStr;
        var headerBytes = new byte[headerStr.Length + 1];

        int read = await stream.ReadAtLeastAsync(
            headerBytes, headerBytes.Length,
            throwOnEndOfStream: false);

        string actualStr = Encoding.UTF8
            .GetString(headerBytes[..^1]);

        if (read != headerBytes.Length || !string.Equals(actualStr, headerStr, StringComparison.Ordinal))
        {
            dialogs.ShowError("The file has an invalid or incomplete FlamePKG header.");
            return false;
        }

        byte version = headerBytes[^1];
        if (version != IExportService.FlameVersion)
        {
            dialogs.ShowError($"The file uses FlamePKG version {version}, but installed FlashMemo client supports version {IExportService.FlameVersion}.");
            return false;
        }

        return true;
    }
    #endregion

    #region Shared private helpers
    private void NoCardsFoundDialog() => dialogs.ShowInfo(
        "File at given path doesn't have any cards to import.");
    
    private bool AssertValidPath(string path, string format)
    {
        if (!Path.IsPathFullyQualified(path.AsSpan()))
        {
            dialogs.ShowError(DialogService.FullPathRequiredMessage);
            return false;
        }

        if (!File.Exists(path))
        {
            dialogs.ShowInvalidPath();
            return false;
        }

        string ext = Path.GetExtension(path);

        if (!string.Equals(ext, format, StringComparison.OrdinalIgnoreCase))
        {
            dialogs.ShowError($"Given path has incorrect file extension - {ext}, while the chosen format was {format}");
            return false;
        }

        return true;
    }
    
    private static bool HasNoteContent(string? front, string? back)
        => !string.IsNullOrWhiteSpace(front) && !string.IsNullOrWhiteSpace(back);
   
    private StandardNote CreateImportedNote(string front, string back)
    {
        var plainNote = StandardNote.CreateHashless(front, back);
        noteHasher.RegenerateFromPlainText(plainNote);

        var note = serializer.Deserialize(front, back);
        note.HashedContent = plainNote.HashedContent;
        return note;
    }
    
    private async Task<string?> ReadImportText(string path)
    {
        byte[] bytes = await File.ReadAllBytesAsync(path);
        
        // if the path was valid and we managed to read it, update it rn.
        // contents and validation dont matter.
        lastSession.UpdateLastImport(path);

        if (!Utf8.IsValid(bytes))
        {
            dialogs.ShowError("Invalid encoding. Please save the file as UTF-8 and try again.");
            return null;
        }

        var bom = Encoding.UTF8.Preamble;
        int start = bytes.AsSpan().StartsWith(bom) 
            ? bom.Length : 0;

        return Encoding.UTF8.GetString(
            bytes.AsSpan(start));
    }
    
    private async Task<bool> TryAddCards(AppDbContext db, IEnumerable<CardEntity> cards, bool retrySave)
    {
        var staged = await net.TryUnsafe(
            action: () => db.Cards.AddRangeAsync(cards),
            actionTried: "prepare the imported cards for saving.",
            retry: false);
        if (!staged) return false;

        // Commit tags, notes, cards and their relationships in one transaction.
        var save = await net.TryUnsafe(
            action: () => db.SaveChangesAsync(),
            actionTried: "save the imported cards to database.",
            retry: retrySave);
        return save.Success;
    }
    #endregion
}