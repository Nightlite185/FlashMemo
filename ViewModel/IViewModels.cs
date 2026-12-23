using System.Collections.ObjectModel;
using System.ComponentModel;
using FlashMemo.Model;
using FlashMemo.Model.Persistence;
using FlashMemo.ViewModel.Bases;
using FlashMemo.ViewModel.Other;
using FlashMemo.ViewModel.Wrappers;

namespace FlashMemo.ViewModel;

public interface ICloseRequest
{
    public event Action? OnCloseRequest;
}

public interface INavRequestSender
{
    public event Func<NavigationRequest, Task>? NavRequested;
    void RegisterNavBubbling(INavRequestSender vm);
}

public interface IFiltrable
{
    public Task TryApplyFiltersAsync(Filters filters);
}

public interface IPopupHost : INotifyPropertyChanged
{
    public PopupVMBase? CurrentPopup { get; set; }
}

public interface IDisplayHost
{
    object CurrentDisplay { get; set; }
}

public interface IClosedHandler
{
    void OnClosed();
}

public interface IViewModel;

public interface IFocusState
{
    Task OnFocusGained();
    void OnFocusLost();
}

public interface ICtxMenuHost
{
    Task OnActionExecuted(CtxMenuAction action, IReadOnlyCollection<CardEntity> affectedCards);
}

public interface ICardsSource<TCard> where TCard: class
{
    IEnumerable<TCard> Cards { get; }
}

public interface IClosingAware
{
    Task<bool> CanCloseAsync();
}

public interface ICardTagsVM
{
    ObservableCollection<TagVM> SelectedTags { get; }
    ObservableCollection<TagVM> AllTags { get; }
    Task<TagVM?> TryAddTagAsync(string tagName);
    void ReloadSelection();
}

public interface ICardTagsVMHost
{
    List<TagVM> Tags { get; }
}