using FlashMemo.Services;
using FlashMemo.ViewModel.Popups;
using FlashMemo.ViewModel.Wrappers;
using Microsoft.Extensions.Logging;

namespace FlashMemo.ViewModel.Factories;

public class FlameImportVMF(IImportService importServ, IUserVMBuilder userBuilder, 
                            ILogger<FlameImportVM> logger, IDialogService dialogs, ILastSessionService lastSession)
{
    public FlameImportVM Create(Action cancel, Func<string, bool> validateName,
                                Action<UserVM>? onSuccess = null, string path = "")
    {
        return new(importServ, cancel, dialogs,
                    userBuilder, logger, validateName,
                    lastSession, onSuccess, path);
    }
}