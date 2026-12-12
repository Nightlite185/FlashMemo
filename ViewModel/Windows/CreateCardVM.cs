using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FlashMemo.Helpers;
using FlashMemo.Model;
using FlashMemo.Model.Persistence;
using FlashMemo.Repositories;
using FlashMemo.Services;
using FlashMemo.ViewModel.Bases;
using FlashMemo.ViewModel.Factories;
using FlashMemo.ViewModel.Wrappers;
using Microsoft.Extensions.Logging;

namespace FlashMemo.ViewModel.Windows;

public partial class CreateCardVM(ICardRepo cardRepo, IDeckMeta targetDeck, DeckSelectVMF deckSelectVMF,
                                  IUserOptionsService userOptServ, ICardQueryService cardQuery, INoteHasher noteHasher,
                                  ILastSessionService lastSession, IVMEventBus bus, IDeckRepo deckRepo,
                                  ILogger<CreateCardVM> logger, IDialogService dialogs, SafetyNet net)
                                  : BaseVM(bus, logger, dialogs, net), ICloseRequest, IPopupHost, ICardTagsVMHost
{
    private const int HistoryCap = 10;
    private long UserId => CurrentDeck.UserId;

    #region public properties
    [ObservableProperty]
    public partial NewCardVM WipCard { get; private set; } = new();

    public List<TagVM> Tags => WipCard.Tags;
    
    [ObservableProperty]
    public partial IDeckMeta CurrentDeck { get; set; } = targetDeck;

    [ObservableProperty]
    public partial PopupVMBase? CurrentPopup { get; set; }

    public ObservableCollection<CardEntity> History { get; init; } = [];
    public ICardTagsVM CardTagsVM { get; private set; } = null!;
    public event Action? OnCloseRequest;
    #endregion

    #region methods
    internal void Initialize(ICardTagsVM ctVM)
    {
        CardTagsVM = ctVM;
        eventBus.DomainChanged += OnDomainChanged;
    }

    // Popup confirmation callback: let failures propagate to the popup's SafetyNet.
    // Do not handle failures here; the popup closes only when this callback succeeds.
    private async Task ChangeDeck(IDeckMeta newDeck)
    {
        if (CurrentDeck.Id == newDeck.Id)
            return;

        CurrentDeck = newDeck;
        lastSession.LastDeckId = newDeck.Id;
    }
    private void ClosePopup() => CurrentPopup = null;
    
    protected override async Task<bool> ReloadDomainAsync()
    {
        if (await deckRepo.Exists(CurrentDeck.Id))
            return true;
        
        Deck? deck;

        if (lastSession.LastDeckId is long valid)
            deck = await deckRepo.GetById(valid);

        else deck = await deckRepo
            .GetFirst(CurrentDeck.UserId);

        // if its still null at this point, just close the window
        // since there are no decks on this user.
        if (deck is null) OnCloseRequest?.Invoke();
        return true;
    }

    public async Task<bool> AddCard()
    {
        var noteEntity = WipCard.Note.ToEntity();

        if (!noteHasher.TryRegenerate(noteEntity)
        || !await ConfirmDuplicate(noteEntity))
            return false;

        var card = CardEntity.CreateNew(
            noteEntity, CurrentDeck,
            WipCard.Tags.ToEntities());

        var result = await net.TryUnsafe(
            () => cardRepo.AddCard(card),
            actionTried: "create the card",
            retry: false);

        if (!result.Success)
            return false;

        card = result.Value;

        History.Add(card);

        if (History.Count > HistoryCap)
            History.RemoveAt(0);

        WipCard = new();
        eventBus.NotifyDomain();
        
        return true;
    }
    #endregion

    #region ICommands
    [RelayCommand]
    private void Close() => OnCloseRequest?.Invoke();

    [RelayCommand]
    private async Task ShowDeckSelect()
    {
        var vm = await deckSelectVMF.TryCreateAsync(
            ChangeDeck, ClosePopup, CurrentDeck.UserId);
        if (vm is null) return;

        CurrentPopup = vm;
    }

    [RelayCommand]
    private async Task ShowEditOnHistory(ICard card)
    {
        await net.TryUnsafe(
            () => NavigateTo(new EditCardNavRequest(card.Id, CurrentDeck.UserId)),
            actionTried: "open the card editor",
            retry: false);
    }

    private async Task<bool> ConfirmDuplicate(Note note)
    {
        bool check = true;

        try
        {
            check = (await userOptServ.GetFromUser(UserId)).CheckDuplicates;
        }

        catch (Exception e)
        {
            logger.LogError(e, 
                "Failed to load user {UserId} preferences about duplicate checking. Asking for confirmation anyway",
                UserId);
        }

        if (!check) return true;

        var hasDuplicates = await cardQuery
            .TryHasDuplicates(note, UserId);

        if (hasDuplicates is null) return false;

        return hasDuplicates is false
            || dialogs.ShowWarning(
                message: "Duplicate of the card you're about to add has been detected. Add anyway?",
                title: "Duplicate",
                buttons: DialogButtons.YesNo) is DialogResult.Yes;
    }
    #endregion
}