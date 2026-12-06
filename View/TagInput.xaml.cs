using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FlashMemo.ViewModel;
using FlashMemo.ViewModel.Other;
using Syncfusion.UI.Xaml.SfToastNotification;
using TagEntity = FlashMemo.Model.Persistence.Tag;

namespace FlashMemo.View;

public partial class TagInput : UserControl
{
    private readonly Action<DependencyObject, ToastOptions> showToast;

    public bool IsCommitting { get; private set; }

    public TagInput() : this(SfToastNotification.Show) { }

    internal TagInput(Action<DependencyObject, ToastOptions> showToast)
    {
        this.showToast = showToast;
        InitializeComponent();
        DataObject.AddPastingHandler(this, OnPasting);
        Loaded += ShowInvalidTagsWarning;
    }

    private void ShowInvalidTagsWarning(object sender, RoutedEventArgs e)
    {
        if (DataContext is not CardTagsVM { HasHiddenInvalidTags: true })
            return;

        Loaded -= ShowInvalidTagsWarning;
        showToast(this, new ToastOptions
        {
            Message = "Some saved tags contain invalid characters and were hidden from suggestions.",
            Mode = ToastMode.Window,
            Placement = ToastPlacement.BottomRight,
            Severity = ToastSeverity.Warning,
            ToastSound = ToastSound.Silent,
            Duration = TimeSpan.FromSeconds(5)
        });
    }

    private void OnPreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        if (!TagEntity.HasValidName(e.Text))
            e.Handled = true;
    }

    private void OnPasting(object sender, DataObjectPastingEventArgs e)
    {
        if (e.DataObject.GetData(e.FormatToApply) is not string text || !TagEntity.HasValidName(text))
            e.CancelCommand();
    }

    private async void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;

        // Intercept before SfTextBoxExt's native Enter handling so one key commits once.
        e.Handled = true;
        await CommitAsync();
    }

    internal async Task CommitAsync()
    {
        if (IsCommitting || DataContext is not ICardTagsVM vm || string.IsNullOrEmpty(Input.Text))
            return;

        string text = Input.Text;
        IsCommitting = true;
        Input.IsEnabled = false;

        try
        {
            // The VM publishes the selected token only after persistence succeeds.
            Input.Text = await vm.TryAddTagAsync(text) is not null ? string.Empty : text;
        }
        
        finally
        {
            Input.IsEnabled = true;
            IsCommitting = false;
            Input.Focus();
        }
    }

    public void Refresh()
    {
        if (DataContext is ICardTagsVM vm)
            vm.ReloadSelection();

        Input.Text = string.Empty;
    }
}