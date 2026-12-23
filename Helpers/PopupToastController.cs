using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;
using FlashMemo.ViewModel;
using FlashMemo.ViewModel.Bases;
using Syncfusion.UI.Xaml.SfToastNotification;

namespace FlashMemo.Helpers;

internal sealed class PopupToastController
{
    private readonly FrameworkElement host;
    private readonly Action<DependencyObject, ToastOptions> showToast;
    private readonly Func<string, bool> closeToast;
    private IPopupHost? popupHost;
    private bool isLoaded;
    private PopupVMBase? toastSource;
    private string? activeToastId;
    public DispatcherOperation? PendingToast { get; private set; }

    public PopupToastController(FrameworkElement host,
        Action<DependencyObject, ToastOptions> showToast, Func<string, bool> closeToast)
    {
        this.host = host;
        this.showToast = showToast;
        this.closeToast = closeToast;

        host.Loaded += (_, _) =>
        {
            isLoaded = true;
            SetPopupHost(host.DataContext as IPopupHost);
        };

        host.Unloaded += (_, _) => Detach();
        host.DataContextChanged += (_, e) =>
        {
            ClearToast();
            if (isLoaded)
                SetPopupHost(e.NewValue as IPopupHost);
        };
        if (host is Window window)
            window.Closed += (_, _) => Detach();
    }

    private void Detach()
    {
        isLoaded = false;
        SetPopupHost(null);
        ClearToast();
    }

    private void SetPopupHost(IPopupHost? newHost)
    {
        if (ReferenceEquals(popupHost, newHost))
            return;

        popupHost?.PropertyChanged -= PopupHost_PropertyChanged;
        popupHost = newHost;
        popupHost?.PropertyChanged += PopupHost_PropertyChanged;
        SetToastSource(popupHost?.CurrentPopup);
    }

    private void PopupHost_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(IPopupHost.CurrentPopup))
            SetToastSource(popupHost?.CurrentPopup);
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