using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using CsvHelper;
using FlashMemo.Helpers;
using FlashMemo.Model;
using FlashMemo.Model.Domain;
using FlashMemo.Model.Persistence;
using FlashMemo.Repositories;
using FlashMemo.ViewModel.Bases;
using FlashMemo.ViewModel.Wrappers;

namespace FlashMemo.Services;

/// <inheritdoc cref="IExportService"/>
public class ExportService(INoteSerializer serializer, ICardQueryService cardQService, IDialogService dialogs,
                            SafetyNet net, IUserRepo userRepo, ILastSessionService lastSession) : IExportService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
        { ReferenceHandler = ReferenceHandler.Preserve};

    public async Task<bool> TryExportFlame(long userId, string path)
    {
        if (!AssertValidPath(path, ".flamepkg"))
            return false;

        var userLoad = await net.TryUnsafe(
            () => userRepo.GetWithEverything(userId),
            actionTried: "load the data needed for .FlamePKG export.",
            retry: true);

        if (!userLoad.Success) return false;

        if (!await ValidateFlameAsync(userLoad.Value))
            return false;

        bool written = await net.TryUnsafe(
            () => WriteJsonAsync(userLoad.Value, path),
            actionTried: "write the loaded user data to given path.",
            retry: false
        );

        if (!written) return false;
        
        lastSession.UpdateLastExport(path);
        return true;
    }

    private async Task<bool> ValidateFlameAsync(UserEntity user)
    {
        var validation = await net.TryUnsafe(
            () => FlamePackageValidator.GetValidationErrorAsync(user),
            actionTried: "check that the profile can be restored",
            retry: false);

        if (!validation.Success) return false;

        if (validation.Value is string profileError)
        {
            dialogs.ShowError(profileError);
            return false;
        }

        return true;
    }

    #region .TXT export methods
    /// <inheritdoc/>
    public Task<int?> TryExportTxtAsync(string path, long userId, ICollection<long> deckIds,
        string fieldSeparator, char noteSeparator)
    {
        return TryExportAsync(path, userId, deckIds, FileFormat.txt,
            cards => PrepareTxt(cards, fieldSeparator, noteSeparator));
    }
    
    private string? PrepareTxt(IEnumerable<CardEntity> cards, string fieldSeparator, char noteSeparator)
    {
        var content = new StringBuilder();
        bool separatorConflictAccepted = false;

        foreach (var (_, note) in serializer.Serialize(cards))
        {
            if (note is not StandardNote sn)
                throw new NotSupportedException("Only standard notes supported at the moment.");

            string record = sn.FrontContent + fieldSeparator
                          + sn.BackContent;

            if (!separatorConflictAccepted && HasTxtSeparatorConflict(record, sn, fieldSeparator, noteSeparator))
            {
                if (dialogs.ShowWarning(
                    message: "Some cards contain text that conflicts with the selected field or note separator. "
                        + "Importing this file may split a card incorrectly or fail. "
                        + "You can choose different separators or export to other format instead. Proceed with .txt anyway?",
                    title: ".txt separator conflict",
                    buttons: DialogButtons.YesNo) != DialogResult.Yes)
                    return null;

                separatorConflictAccepted = true;
            }

            content.Append(record).Append(noteSeparator);
        }

        return content.ToString();
    }
    
    private static bool HasTxtSeparatorConflict(string record, StandardNote note, string fieldSeparator, char noteSeparator)
    {
        if (noteSeparator == '\n')
            record = record.ReplaceLineEndings("\n");

        // A field separator can start inside the front even if it straddles the boundary.
        return record.Contains(noteSeparator)
            || record.IndexOf(fieldSeparator, StringComparison.Ordinal) != note.FrontContent.Length
            || note.BackContent.Contains(fieldSeparator, StringComparison.Ordinal);
    }
    #endregion
    
    #region .CSV export methods
    /// <inheritdoc/>
    public Task<int?> TryExportCsvAsync(string path, long userId, ICollection<long> deckIds,
        ICollection<DeckNode> deckTree, IEnumerable<CsvExportColumn> columns)
    {
        var paths = GetFullPaths(deckTree);

        if (paths.Count != deckIds.Count)
        {
            dialogs.ShowError("Something went wrong while trying to build deck hierarchical paths.");
            return Task.FromResult<int?>(null);
        }

        return TryExportAsync(path, userId, deckIds, FileFormat.csv,
            cards => PrepareCsv(cards, paths, columns));
    }
    
    private string PrepareCsv(IEnumerable<CardEntity> cards, IReadOnlyDictionary<long, string> deckPaths,
        IEnumerable<CsvExportColumn> columns)
    {
        using var writer = new StringWriter();
        using var csv = new CsvWriter(writer, CultureInfo.InvariantCulture);

        csv.Context.TypeConverterOptionsCache.GetOptions<string>().NullValues.Add("N/A");
        csv.Context.RegisterClassMap(new CardCsvMap(columns));

        var records = serializer.Serialize(cards)
            .Select(pair => new CsvExportDTO(
                pair.card, pair.note,
                deckPaths.GetValueOrDefault(pair.card.DeckId, pair.card.Deck.Name)));

        csv.WriteRecords(records);
        csv.Flush();
        return writer.ToString();
    }

    private static Dictionary<long, string> GetFullPaths(ICollection<DeckNode> deckTree)
    {
        if (deckTree.Count == 0) return [];

        var currPath = new Stack<string>();
        var deckPathMap = new Dictionary<long, string>();

        foreach (var deck in deckTree)
            backTrack(deck);

        void backTrack(DeckNode deck)
        {
            currPath.Push(deck.Name);

            deckPathMap.TryAdd(deck.Id, string.Join('/', currPath.Reverse()));

            foreach (var child in deck.Children)
                backTrack(child);

            currPath.Pop();
        }

        return deckPathMap;
    }
    #endregion

    #region Shared private helpers
    private async Task<int?> TryExportAsync(string path, long userId, ICollection<long> deckIds,
        FileFormat format, Func<IList<CardEntity>, string?> prepareContent)
    {
        if (!AssertValidPath(path, $".{format}"))
            return null;

        var prepared = await net.TryUnsafe<(string content, int count)?>(
            action: async () =>
            {
                var cards = await GetCards(deckIds, userId);

                if (cards.Count == 0)
                {
                    dialogs.ShowNoCardsFoundToExport();
                    return ("", 0);
                }

                var content = prepareContent(cards);
                return content is null ? null : (content, cards.Count);
            },
            actionTried: "prepare content to export",
            retry: false);

        if (!prepared.Success || prepared.Value is not { } export)
            return null;

        if (export.count == 0)
            return 0;

        bool saved = await net.TryUnsafe(
            () => WriteTextAsync(export.content, path),
            actionTried: $"export cards to {format} format",
            retry: true);

        if (!saved) return null;

        lastSession.UpdateLastExport(path);
        return export.count;
    }

    private bool AssertValidPath(string path, string format)
    {
        if (!Path.IsPathFullyQualified(path.AsSpan()))
        {
            dialogs.ShowError(DialogService.FullPathRequiredMessage);
            return false;
        }

        // First - try to get dir path, and see if its valid.
        // Show dialog and return quickly if invalid.
        try
        {
            var dir = Path.GetDirectoryName(path);

            if (!Directory.Exists(dir) || Directory.Exists(path))
            {
                dialogs.ShowInvalidPath();
                return false;
            }
        }

        catch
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

        // by this point the dir has to be valid, so now we check if the file exists
        // if it doesn't exist => perfect, we can write safely.
        if (!File.Exists(path)) return true;

        // else => we show a warning about overwriting
        return dialogs.ShowWarning(
            title: "Overwrite?",
            message: "File at the chosen path already exists. Do you want to overwrite it?",
            buttons: DialogButtons.YesNo) == DialogResult.Yes;
    }

    private async Task<IList<CardEntity>> GetCards(ICollection<long> deckIds, long userId)
    {
        return (deckIds.Count > 0)
            ? await cardQService.GetCardsWhere(
                new Filters
                {
                    UserId = userId,
                    DeckIds = [.. deckIds],
                    IncludeChildrenDecks = true
                },
                CardsOrder.Created,
                SortingDirection.Ascending)

            : await cardQService.GetAllFromUser(userId);
    }

    private static async Task WriteTextAsync(string content, string destination)
    {
        await WriteCore(destination,
            tempPath => File.WriteAllTextAsync(tempPath, content));
    }
    private static Task WriteJsonAsync<T>(T toWrite, string destination)
    {
        return WriteCore(destination, async tempPath =>
        {
            byte[] header = new byte[IExportService.FlameHeaderStr.Length + 1];
            Encoding.UTF8.GetBytes(IExportService.FlameHeaderStr).CopyTo(header, 0);
            header[^1] = IExportService.FlameVersion;

            await using var stream = new FileStream(
                path: tempPath,
                options: FileOptions.Asynchronous,
                mode: FileMode.CreateNew,
                access: FileAccess.ReadWrite,
                share: FileShare.None,
                bufferSize: 4096); // default size.

            await stream.WriteAsync(header);

            await JsonSerializer.SerializeAsync(
                stream, toWrite, JsonOptions);
        });
    }
    private static async Task WriteCore(string destination, Func<string, Task> write)
    {
        string tempPath = Path.Combine(
            Path.GetDirectoryName(destination)!,
            $"FlashMemo-{Guid.NewGuid():N}.tmp");

        try
        {
            await write(tempPath);
            File.Move(tempPath, destination, overwrite: true);
        }

        finally
        {
            // Cleanup must not hide the original write/move failure.
            try { File.Delete(tempPath); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
    #endregion
}