using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace FlashMemo.ViewModel.Bases;

public abstract partial class PopupVMBase
    (Action cancel): ObservableValidator, IViewModel
{
    private readonly Action cancel = cancel;

    [ObservableProperty]
    public partial bool IsVisible { get; set; } = true;

    [RelayCommand]
    protected void Close(string? output = null)
    {
        if (output is not null)
            ToastRequested?.Invoke(output);

        cancel();
    }

    [RelayCommand(CanExecute = nameof(CanConfirm))]
    protected abstract Task Confirm();

    protected virtual bool CanConfirm => !this.HasErrors;
    public event Action<string>? ToastRequested;
}