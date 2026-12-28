using FlashMemo.Model;
using FlashMemo.Model.Domain;
using FlashMemo.Model.Persistence;
using FlashMemo.ViewModel.Other;
using FlashMemo.ViewModel.Bases;
using FlashMemo.ViewModel.Windows;
using FlashMemo.ViewModel.Wrappers;

namespace FlashMemo.Services;

public interface ILoginService
{
    Task<bool> ChangeUser(long userId);
}

public interface IDeckTreeBuilder
{
    Task<IList<DeckNode>> BuildAsync(long userId);
    Task<IList<DeckNode>> BuildCountedAsync(long userId);
}

public interface ICountingService
{
    ///<returns>an IDictionary, of which keys are deck ids, and values are corresponding CardsCount structs;
    ///containing count of cards grouped by their state.</returns>
    Task<IDictionary<long, CardsCount>> StudyableCards(long userId);
    
    Task<LessonReviewTake> CalculateTakings(
        long userId, CardsByStateQ cardsQ, DeckOptionsEntity deckOpt);

    Task<int> AllCards(long userId);

    /// <summary>Counts all cards in the selected decks and their descendants, without counting overlaps twice.</summary>
    Task<int> AllCardsInDecks(IEnumerable<long> deckIds);
    Task<int> AllDecks(long userId);
    Task<int> AllReviewableCards(long userId);
}
public interface ICardQueryService
{
    Task<IList<CardEntity>> GetCardsWhere(
        Filters filters, CardsOrder order, SortingDirection dir);

    /// <summary>Checks for another card with the same note type and content hash for this user.</summary>
    /// <returns>
    /// <see langword="true"/> if a duplicate exists, <see langword="false"/> if no duplicate exists
    /// or the note has no content hash, and <see langword="null"/> if the lookup fails and the user cancels retrying.
    /// </returns>
    Task<bool?> TryHasDuplicates(Note note, long userId);
    Task<(ICollection<CardEntity>, CardsCount)> GetForStudy(long deckId, long userId);
    Task<IList<CardEntity>> GetAllFromUser(long userId);
    Task<IList<CardEntity>> GetAllFromDeck(long deckId);
    
}

public interface ICardService
{
    /// <returns>The saved card or the reason why the review was skipped.</returns>
    Task<ReviewCardResult> ReviewCardAsync(long cardId, ScheduleInfo scheduleInfo, Answers answer, TimeSpan answerTime);
    
    ///<summary>Updates scalars and syncs tags collection. DOES NOT WORK FOR NAV PROPERTIES LIKE Deck</summary>
    Task SaveEditedCard(CardEntity updated, CardAction action, AppDbContext? db = null);
    Task SaveEditedCards(IEnumerable<CardEntity> updatedCards, CardAction action);

    ///<summary>Unburies all cards that were buried at least 1 day ago.</summary>
    Task UnburyIfNextDay();
}

public readonly record struct ReviewCardResult(
    CardEntity? SavedCard, string? SkipReason = null);

public interface IDisplayControl
{
    Task SwitchToDecks(long userId);
    Task SwitchToStats(long userId);
    Task SwitchToReview(long userId, IDeckMeta deck);
}

public interface IUserVMBuilder
{
    Task<IEnumerable<UserVM>> BuildAllCounted();
    Task<UserVM> BuildCounted(long userId);
    Task<UserVM> BuildCounted(UserEntity user);
    UserVM BuildUncounted(UserEntity user);
}

public interface ILastSessionService
{
    public string? LastExportDir { get; }
    public string? LastImportDir { get; }
    long? LastUserId { get; }
    long? LastDeckId { get; set; }
    Filters? LastFilters { get; set; }

    void UpdateLastImport(string path);
    void UpdateLastExport(string path);
    Task LoadAppSessionAsync();
    Task TryLoadUserCacheAsync(long userId);
    Task SetLastUserAsync(long userId);
    Task ClearLastUserAsync();
    Task SaveStateAsync();
}

public interface IDeckOptVMBuilder
{
    Task<ICollection<DeckOptionsVM>> BuildAllCounted(long userId);
}

public interface IVMEventBus
{
    event Action? DomainChanged;
    event Action? UserOptionsChanged;
    event Action? DeckOptionsChanged;

    void NotifyDomain();
    void NotifyUserOpt();
    void NotifyDeckOpt();
}

public interface IUserOptionsService
{
    Task Update(long userId, UserOptions updated);
    Task<UserOptions> GetFromUser(long userId);
    Task<byte> GetDayStartOffset(long userId);
}

public interface IDeckOptionsService
{
    Task<DeckOptions> GetFromDeck(long deckId);
    Task<IEnumerable<DeckOptions>> GetAllFromUser(long userId);
    Task<IDictionary<long, DeckOptionsEntity>> MappedByDeckId(long userId);
    Task Remove(long presetId);
    Task Rename(string name, long id);
    Task<DeckOptions> CreateNew(DeckOptions newRecord);
    Task<DeckOptionsEntity> CreateNew(DeckOptionsEntity newEntity);
    Task SaveEditedPreset(DeckOptions updatedRecord);
    Task AssignToDeck(long deckId, long newPresetId);
}

public interface INoteComparer
{
    bool AreEqual(Note first, Note second);
}

public interface IActivityVMBuilder
{
     Task<ICollection<ActivityWeekVM>> BuildWeeks(long userId, int year);
}

public interface IStatsQueryService
{
    Task<int> GetAnswerRatio(Answers answer, TimePeriod lastPeriod, long userId);
    Task<DayOfWeek?> DayWithMostReviewsInLastMonth(long userId);
    Task<TimeSpan> AvgAnswerTimeInLastMonth(long userId);
    Task<int> MostReviewedHourOfDayInLastMonth(long userId);
    Task<int> TotalReviewsEver(long userId);
    Task<int> LongestReviewStreak(long userId);
    Task<int> CurrentReviewStreak(long userId);
}

public interface IMainWindowBootstrapper
{
    bool EnsureReadyForSwitch();
    void ActivateMainVM(MainVM vm);
    Task SaveSessionOnExitAsync();
    void Shutdown();
}

public interface IDialogService
{
    DialogResult Show(string title, string message, DialogButtons buttons, DialogIcons icon);
    DialogResult ShowWarning(string message, string title = "Warning", DialogButtons buttons = DialogButtons.OK);
    DialogResult ShowError(string message, string title = "Error", DialogButtons buttons = DialogButtons.OK);
    DialogResult ShowInfo(string message, string title = "Info", DialogButtons buttons = DialogButtons.OK);
    void ShowNoCardsFoundToExport();
    void ShowInvalidPath();
}

/// <summary>Exports cards to a file. Handles preparation and save failures internally.</summary>
public interface IExportService
{
    /// <summary>Exports the selected cards as text using the supplied separators.</summary>
    /// <returns>The number of cards saved, zero if there were no cards, or <see langword="null"/> if the export failed or was canceled.</returns>
    Task<int?> TryExportTxtAsync(string path, long userId, ICollection<long> deckIds,
        string fieldSeparator, char noteSeparator);

    /// <summary>Exports the selected cards as CSV using the supplied columns and deck tree.</summary>
    /// <returns>The number of cards saved, zero if there were no cards, or <see langword="null"/> if the export failed or was canceled.</returns>
    Task<int?> TryExportCsvAsync(string path, long userId, ICollection<long> deckIds,
        ICollection<DeckNode> deckTree, IEnumerable<CsvExportColumn> columns);

    Task<bool> TryExportFlame(long userId, string path);

    public const byte FlameVersion = 1;
    public const string FlameHeaderStr = "FLAMEPKG";
}

public readonly record struct ImportResult(
    int ImportedCount, int TotalRows);

public interface IImportService
{
    Task<ImportResult?> TryImportTxtAsync(string path, string fieldSep, NoteSeparator noteSep, IDeckMeta deck);
    Task<ImportResult?> TryImportCsvAsync(string path, IDeckMeta deck);
    Task<bool> TryImportUserAsync(UserEntity user);
    Task<UserEntity?> TryReadFlameAsync(string path);
}

public interface INoteHasher
{
    /// <summary>This method handles its own failures</summary>
    bool TryRegenerate(Note note);

    /// <summary>Updates the hash of a standard note whose front and back contain plain text.</summary>
    void RegenerateFromPlainText(Note note);
    
    /// <summary>This method does not handle its own failures</summary>
    Task HashExistingNotes(long userId);
}