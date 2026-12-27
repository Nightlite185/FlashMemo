using System.ComponentModel.DataAnnotations;
using CommunityToolkit.Mvvm.ComponentModel;
using FlashMemo.Services;

namespace FlashMemo.ViewModel.Bases;

public abstract partial class FlamePackageVMBase : PopupVMBase
{
    protected ILastSessionService LastSession { get; }

    [ObservableProperty] [NotifyDataErrorInfo]
    [Required(ErrorMessage = "Choose a file.")]
    [FileExtensions(Extensions = "flamepkg", ErrorMessage = "The filename must end in '.flamepkg'")]
    public partial string MyPath { get; set; }

    protected FlamePackageVMBase(Action cancel, ILastSessionService lastSession, string path = "") : base(cancel)
    {
        LastSession = lastSession;
        MyPath = path;
        ErrorsChanged += (_, _) => ConfirmCommand.NotifyCanExecuteChanged();
        ValidateProperty(MyPath, nameof(MyPath));
    }
}