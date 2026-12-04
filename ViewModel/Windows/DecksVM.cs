using System.Collections.ObjectModel;
using AutoMapper;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FlashMemo.Helpers;
using FlashMemo.Model.Persistence;
using FlashMemo.Repositories;
using FlashMemo.Services;
using FlashMemo.ViewModel.Bases;
using FlashMemo.ViewModel.Factories;
using FlashMemo.ViewModel.Other;
using FlashMemo.ViewModel.Wrappers;
using Microsoft.Extensions.Logging;

namespace FlashMemo.ViewModel.Windows;

public partial class DecksVM(IDeckRepo deckRepo, IDeckTreeBuilder decksBuilder, HeatmapVM heatmapVM,
                            ILastSessionService lastSession, IUserOptionsService userOptionsService,
                            long userId, IVMEventBus bus, ExportVMF exportVMF, ILogger<DecksVM> logger,
                            IDialogService dialogs, CreateDeckVMF createDeckVMF, SafetyNet net, IMapper mapper,
                            ImportVMF importVMF)
                            : BaseVM(bus, logger, dialogs, net), IPopupHost
{
    public sealed record DeckReparentRequest(DeckNode Deck, DeckNode? NewParent);

    #region methods
    internal async Task InitAsync()
    {
        eventBus.DomainChanged += OnDomainChanged;
        eventBus.DeckOptionsChanged += OnDeckOptChanged;
        eventBus.UserOptionsChanged += OnUserOptChanged;

        await ReloadDomainAsync();
    }
    private void PopupCancel() => CurrentPopup = null;

    private async Task RefreshAfterImport()
    {
        eventBus.NotifyDomain();
        await TryReloadDomain();
    }
    
    //! Popup confirmation callback: let failures propagate to the popup's SafetyNet.
    //! Do not handle failures here; the popup closes only when this callback succeeds.
    private async Task CreateDeck(string name, DeckNode? parent = null)
    {
        var deck = await deckRepo.AddNewDeck(
            Deck.CreateNew(name, userId, parent?.Id));

        DeckNode node = new(
            deck: deck,
            children: [],
            countByState: new());

        if (parent is not null)
            parent.AddChild(node);

        else DeckTree.Add(node);
    }
    
    protected override async Task<bool> ReloadDeckOptAsync()
        => await ReloadDomainAsync();
    protected override async Task<bool> ReloadUserOptAsync()
        => await ReloadDomainAsync();
    public override async Task OnFocusGained()
    {
        await base.OnFocusGained();
        await Heatmap.OnFocusGained();

        // forwarding focus changes to HeatmapVM too
        // bc the focus helper only cares about the DataContext
    }
    public override void OnFocusLost()
    {
        base.OnFocusLost();
        Heatmap.OnFocusLost();
    }
    public override void OnClosed()
    {
        base.OnClosed();
        Heatmap.OnClosed();
    }
    #endregion

    #region ICommands

    [RelayCommand]
    private async Task TryReloadDomain() => await net.TryUnsafe(
        action: ReloadDomainAsync,
        actionTried: "reload available decks",
        retry: true);

    protected override async Task<bool> ReloadDomainAsync()
    {
        var newDecks = (await decksBuilder
            .BuildCountedAsync(userId));

        SelectedDecks.Clear();
        DeckTree.Clear();

        DeckTree.AddRange(newDecks);
        return true;
    }

    [RelayCommand]
    private void ShowCreateDeck(DeckNode? parent = null)
    {
        //* show create deck popup, in which you give it a name.
        CurrentPopup = createDeckVMF
            .Create(CreateDeck, PopupCancel, parent);
    }

    [RelayCommand]
    private async Task ShowReview(DeckNode deck)
    {
        if (OnReviewNavRequest is { } handler)
            await net.TryUnsafe(
                () => handler(deck),
                actionTried: "open the review session",
                retry: false,
                operation: nameof(OnReviewNavRequest));
    }

    [RelayCommand]
    private async Task ShowDeckOptions(DeckNode? deck)
    {
        if (deck is not null)
            await net.TryUnsafe(
                () => NavigateTo(new DeckOptionsNavRequest(deck.Id)),
                actionTried: "open the deck options",
                retry: false);
    }

    [RelayCommand]
    private void ShowImportMenu()
    {
        if (SelectedDecks.Count == 1 && SelectedDecks[0] is DeckNode deck)
            CurrentPopup = importVMF.Create(deck, PopupCancel, RefreshAfterImport);
    }

    [RelayCommand]
    private async Task ShowExportMenu()
    {
        if (SelectedDecks.Count == 0)
        {
            dialogs.ShowInfo(
                title: "Choose decks first.",
                message: "There were no decks selected. Choose some first, then try opening the export menu.");

            return;
        }

        var vm = await exportVMF.TryCreateAsync(
            userId, SelectedDecks.Cast<DeckNode>(), PopupCancel);
        if (vm is null) return;

        CurrentPopup = vm;
    }

    [RelayCommand]
    private async Task RemoveDeck()
    {
        // Snapshot before awaiting: the tree updates selection as nodes are removed.
        DeckNode[] decks = [.. SelectedDecks.Cast<DeckNode>()];

        if (decks.Length == 0)
            return;

        var selectedRoots = decks.GetSelectedRoots();

        bool shouldConfirm = true;

        try
        {
            shouldConfirm = (await userOptionsService
                .GetFromUser(userId)).ConfirmDeckDeletion;
        }
        
        catch (Exception e)
        {
            logger.LogError(e,
                "Failed to load deck deletion preferences for user {UserId}; asking for confirmation anyway",
                userId);
        }

        if (shouldConfirm)
        {
            string message = (decks.Length == 1)
                ? $"Are you sure you want to permanently delete '{decks[0].Name}'? "
                    + "This will also delete all of its subdecks and every card contained "
                    + "in this deck or any of those subdecks."
                : $"Are you sure you want to permanently delete {decks.Length} selected decks? "
                    + "This will also delete all of their subdecks and every card contained "
                    + "in the selected decks or any of their subdecks.";

            var answer = dialogs.ShowWarning(
                title: decks.Length == 1 ? "Delete deck?" : "Delete decks?",
                message: message
                    + " This action can't be undone."
                    + DialogService.DeleteConfirmationSettingsHint,
                buttons: DialogButtons.YesNo);

            if (answer is DialogResult.No)
                return;
        }

        foreach (DeckNode deck in selectedRoots)
        {
            var result = await net.TryUnsafe(
                () => deckRepo.RemoveDeck(deck.Id),
                actionTried: "delete the deck and its subdecks",
                retry: false);

            if (!result.Success)
                return;

            var removedDeckIds = result.Value;

            if (lastSession.LastDeckId is long lastDeckId
                && removedDeckIds.Contains(lastDeckId))
            {
                lastSession.LastDeckId = null;
            }

            foreach (DeckNode removedDeck in deck.Flatten())
                SelectedDecks.Remove(removedDeck);

            if (deck.Parent is DeckNode parent)
                parent.RemoveChild(deck);

            else DeckTree.Remove(deck);
        }
    }

    [RelayCommand]
    private async Task RenameDeck(DeckNode deck)
    {
        await deck.RenameAsync(
            name => net.TryUnsafe(
                action: () => deckRepo.RenameDeck(deck.Id, name),
                actionTried: "rename the deck",
                retry: false
            )
        );
    }

    [RelayCommand(CanExecute = nameof(CanReparentDeck))]
    private async Task ReparentDeck(DeckReparentRequest request)
    {
        if (!CanReparentDeck(request))
            return;

        DeckNode deck = request.Deck;
        DeckNode? oldParent = deck.Parent;
        DeckNode? newParent = request.NewParent;

        var edited = mapper.Map<Deck>(deck.SavedEntity);

        edited.ParentDeckId = newParent?.Id;

        if (!await net.TryUnsafe(
            action: () => deckRepo.SaveEditedDeck(edited),
            actionTried: "reparent the deck",
            retry: false))
            return;

        if (oldParent is null)
            DeckTree.Remove(deck);

        deck.Reparent(newParent);

        if (newParent is null)
            DeckTree.Add(deck);

        else newParent.IsExpanded = true;

        deck.Refresh(edited);
    }

    private static bool CanReparentDeck(DeckReparentRequest? request)
    {
        if (request?.Deck is not DeckNode deck)
            return false;

        DeckNode? newParent = request.NewParent;

        if (newParent is null)
            return deck.Parent is not null;

        if (deck.Id == newParent.Id)
            return false;

        if (deck.Parent?.Id == newParent.Id)
            return false;

        return !IsDeckWithinSubtree(newParent, deck);
    }

    private static bool IsDeckWithinSubtree(DeckNode node, DeckNode potentialAncestor)
    {
        DeckNode? current = node;

        while (current is not null)
        {
            if (current.Id == potentialAncestor.Id)
                return true;

            current = current.Parent;
        }

        return false;
    }

    #endregion

    #region properties & fields
    public HeatmapVM Heatmap { get; } = heatmapVM;
    public ObservableCollection<DeckNode> DeckTree { get; } = [];
    
    // SfTreeView.SelectedItems requires ObservableCollection<object>.
    public ObservableCollection<object> SelectedDecks { get; } = [];

    [ObservableProperty]
    public partial PopupVMBase? CurrentPopup { get; set; }

    public event Func<IDeckMeta, Task>? OnReviewNavRequest;
    #endregion
}