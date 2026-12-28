using System.ComponentModel.DataAnnotations;
using CommunityToolkit.Mvvm.ComponentModel;

namespace FlashMemo.ViewModel.Bases;

public abstract partial class FlamePackageVMBase : PopupVMBase
{
    [ObservableProperty] [NotifyDataErrorInfo]
    [Required(ErrorMessage = "Choose a file.")]
    [FileExtensions(Extensions = "flamepkg", ErrorMessage = "The filename must end in '.flamepkg'")]
    public partial string MyPath { get; set; }

    internal bool IsTransferring { get; private set; }

    protected FlamePackageVMBase(Action cancel, string initialPath) : base(cancel)
    {
        MyPath = initialPath;
        ErrorsChanged += (_, _) => ConfirmCommand.NotifyCanExecuteChanged();
        ValidateProperty(MyPath, nameof(MyPath));
    }

    protected sealed override async Task Confirm()
    {
        if (IsTransferring) return;

        // A dialog can open before ConfirmCommand reports that it is running.
        IsTransferring = true;
        try { await TransferAsync(); }
        finally { IsTransferring = false; }
    }

    protected abstract Task TransferAsync();
}