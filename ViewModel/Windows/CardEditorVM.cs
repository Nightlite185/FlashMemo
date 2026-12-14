using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FlashMemo.Model.Persistence;
using FlashMemo.Repositories;
using FlashMemo.Services;
using FlashMemo.ViewModel.Bases;
using FlashMemo.ViewModel.Factories;
using FlashMemo.ViewModel.Other;
using FlashMemo.ViewModel.Wrappers;
using Microsoft.Extensions.Logging;

namespace FlashMemo.ViewModel.Windows;

public partial class CardEditorVM(ICardService cardService, ICardRepo cardRepo, IVMEventBus eventBus, INoteHasher noteHasher,
                                DeckSelectVMF deckSelectVMF, EditableCardVM cardVM, IUserOptionsService userOptServ,
                                ILogger<CardEditorVM> logger, IDialogService dialogs, SafetyNet net, ICardQueryService cardQuery)
                                : BaseVM(eventBus, logger, dialogs, net), ICloseRequest, IPopupHost, ICtxMenuHost, ICardTagsVMHost
{
    public List<TagVM> Tags => Card.Tags;
    public EditableCardVM Card { get; private set; } = cardVM;
    public CardCtxMenuVM CtxMenuVM { get; private set; } = null!;
    public ICardTagsVM CardTagsVM { get; private set; } = null!;

    [ObservableProperty]
    public partial bool IsSaving { get; private set; }

    [ObservableProperty]
    public partial PopupVMBase? CurrentPopup { get; set; }

    #region methods
    internal void Initialize(CardCtxMenuVM ccmVM, ICardTagsVM ctVM) //* Factory calls this
    {
        CardTagsVM = ctVM;
        CtxMenuVM = ccmVM;
        
        eventBus.DomainChanged += OnDomainChanged;
    }
    
    public Task OnActionExecuted(CtxMenuAction action, IReadOnlyCollection<CardEntity> affectedCards)
    {
        var saved = affectedCards
            .Single(c => c.Id == Card.Id);
            
        if (action != CtxMenuAction.Delete)
            Card.UpdateLastSaved(saved);

        switch (action)
        {
            case CtxMenuAction.Delete:
                OnCloseRequest?.Invoke();
                break;

            case CtxMenuAction.Relocate:
                Card.ChangeDeck(saved.Deck);
                break;
        }

        return Task.CompletedTask;
    }

    protected override async Task<bool> ReloadDomainAsync()
    {
        var card = await cardRepo
            .GetById(Card.Id);

        if (card is null)
            OnCloseRequest?.Invoke();

        return true;
    } 
    
    // Popup confirmation callback: let failures propagate to the popup's SafetyNet.
    // Do not handle failures here; the popup closes only when this callback succeeds.
    private Task ChangeDeck(IDeckMeta deck)
    {
        Card.ChangeDeck(deck);
        return Task.CompletedTask;
    }
    private void CancelPopup() => CurrentPopup = null;
    private async Task<bool> ConfirmDuplicate(Note note)
    {
        bool check = true;

        try { check = (await userOptServ
                .GetFromUser(Card.UserId)).CheckDuplicates; }

        catch (Exception e)
        {
            logger.LogError(e, 
                "Failed to load user {UserId} preferences about duplicate checking. Asking for confirmation anyway",
                Card.UserId);
        }

        if (!check) return true;

        var hasDuplicates = await cardQuery
            .TryHasDuplicates(note, Card.UserId);
            
        if (hasDuplicates is null) return false;

        return hasDuplicates is false
            || dialogs.ShowWarning(
                message: "Duplicate of the card you're about to save has been detected. Save edits anyway?",
                title: "Duplicate",
                buttons: DialogButtons.YesNo) is DialogResult.Yes;
    }
    public bool CanClose(string frontContent, string backContent)
    {
        if (IsSaving) return false;

        if (Card.IsSameAsSaved(frontContent, backContent))
            return true;

        return dialogs.ShowWarning(
            message: "You have unsaved changes. Discard them?",
            title: "Unsaved changes",
            buttons: DialogButtons.YesNo) == DialogResult.Yes;
    }
    #endregion

    #region ICommands
    [RelayCommand] private async Task SaveChanges()
    {
        // ExecuteAsync can be called directly, bypassing command CanExecute.
        if (IsSaving) return;
        IsSaving = true;

        try
        {
            var edited = Card.ToEntity();

            if (!noteHasher.TryRegenerate(edited.Note)
            || !await ConfirmDuplicate(edited.Note))
                return;

            bool saved = await net.TryUnsafe(() =>
                cardService.SaveEditedCard(edited, CardAction.Modify),
                actionTried: "save the modified card.",
                retry: false);

            if (!saved) return;

            Card.UpdateLastSaved(edited);
            eventBus.NotifyDomain();
        }

        finally { IsSaving = false; }
        OnCloseRequest?.Invoke();
    }

    [RelayCommand] private async Task RevertChanges()
        => Card.RevertChanges();

    [RelayCommand] private void CancelChanges()
        => OnCloseRequest?.Invoke();

    [RelayCommand] private void ShowCtxMenu()
        => CtxMenuVM.OpenMenu([Card.SavedEntity]);

    [RelayCommand] private async Task ShowDeckSelect()
    {
        var vm = await deckSelectVMF.TryCreateAsync(
            ChangeDeck, CancelPopup, Card.Deck.UserId);
        if (vm is null) return;

        CurrentPopup = vm;
    }
    #endregion

    public event Action? OnCloseRequest;
}