using System.Windows;
using FlashMemo.ViewModel;

namespace FlashMemo.Helpers;

public static class FocusBoundaryBehavior
{
    public static readonly DependencyProperty IsActiveProperty = DependencyProperty.RegisterAttached(
        "IsActive", typeof(bool), typeof(FocusBoundaryBehavior), new PropertyMetadata(false, OnIsActiveChanged));

    public static readonly DependencyProperty ViewModelProperty = DependencyProperty.RegisterAttached(
        "ViewModel", typeof(IFocusState), typeof(FocusBoundaryBehavior), new PropertyMetadata(null, OnViewModelChanged));

    public static bool GetIsActive(DependencyObject view) => (bool)view.GetValue(IsActiveProperty);
    public static void SetIsActive(DependencyObject view, bool value) => view.SetValue(IsActiveProperty, value);

    public static IFocusState? GetViewModel(DependencyObject view) => (IFocusState?)view.GetValue(ViewModelProperty);
    public static void SetViewModel(DependencyObject view, IFocusState? value) => view.SetValue(ViewModelProperty, value);

    private static async void OnIsActiveChanged(DependencyObject view, DependencyPropertyChangedEventArgs e)
        => await UpdateFocusAsync(GetViewModel(view), (bool)e.NewValue);

    private static async void OnViewModelChanged(DependencyObject view, DependencyPropertyChangedEventArgs e)
    {
        bool isActive = GetIsActive(view);
        if (isActive && e.OldValue is IFocusState previous)
            previous.OnFocusLost();

        await UpdateFocusAsync((IFocusState?)e.NewValue, isActive);
    }

    private static async Task UpdateFocusAsync(IFocusState? vm, bool isActive)
    {
        if (vm is null)
            return;

        if (isActive)
            await vm.OnFocusGained();
        else
            vm.OnFocusLost();
    }
}