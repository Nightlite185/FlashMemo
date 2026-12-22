using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using FlashMemo.ViewModel.Bases;
using Syncfusion.UI.Xaml.SfToastNotification;

namespace FlashMemo.Helpers;

internal sealed class PopupToastController
{
    private readonly FrameworkElement host;
    private readonly ContentControl popupContent;
    private readonly Action<DependencyObject, ToastOptions> showToast;
    private readonly Func<string, bool> closeToast;
    private PopupVMBase? toastSource;
    private string? activeToastId;
    public DispatcherOperation? PendingToast { get; private set; }

    public PopupToastController(FrameworkElement host, ContentControl popupContent,
        Action<DependencyObject, ToastOptions> showToast, Func<string, bool> closeToast)
    {
        this.host = host;
        this.popupContent = popupContent;
        this.showToast = showToast;
        this.closeToast = closeToast;

        host.Loaded += (_, _) =>
        {
            Binding.AddTargetUpdatedHandler(popupContent, PopupContent_TargetUpdated);
            SetToastSource(popupContent.Content as PopupVMBase);
        };

        host.Unloaded += (_, _) => Detach();
        host.DataContextChanged += (_, _) => ClearToast();
        if (host is Window window)
            window.Closed += (_, _) => Detach();
    }

    private void Detach()
    {
        Binding.RemoveTargetUpdatedHandler(popupContent, PopupContent_TargetUpdated);
        SetToastSource(null);
        ClearToast();
    }

    private void PopupContent_TargetUpdated(object? sender, DataTransferEventArgs e)
    {
        if (ReferenceEquals(e.TargetObject, popupContent) && e.Property == ContentControl.ContentProperty)
            SetToastSource(popupContent.Content as PopupVMBase);
    }

    private void SetToastSource(PopupVMBase? popup)
    {
        if (ReferenceEquals(toastSource, popup))
            return;

        toastSource?.ToastRequested -= OnToastRequested;
        toastSource = popup;
        toastSource?.ToastRequested += OnToastRequested;
    }

    private void OnToastRequested(string message)
    {
        ClearToast();
        // Let the popup dismissal reach the view before starting the toast.
        PendingToast = host.Dispatcher.InvokeAsync(() =>
        {
            PendingToast = null;
            activeToastId = Guid.NewGuid().ToString("N");
            showToast(host, new ToastOptions
            {
                Id = activeToastId,
                Message = message,
                Mode = ToastMode.Window,
                Placement = ToastPlacement.BottomRight,
                VerticalOffset = -65,
                Severity = ToastSeverity.Success,
                ToastSound = ToastSound.Silent,
                ShowCloseButton = false,
                ShowActionButtons = false,
                Duration = TimeSpan.FromSeconds(3),
                ShowAnimationType = ToastAnimation.FadeIn,
                CloseAnimationType = ToastAnimation.FadeOut
            });
        }, DispatcherPriority.Loaded);
    }

    private void ClearToast()
    {
        PendingToast?.Abort();
        PendingToast = null;
        if (activeToastId is not null)
            closeToast(activeToastId);
        activeToastId = null;
    }
}