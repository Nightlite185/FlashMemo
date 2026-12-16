using FlashMemo.Services;
using FlashMemo.ViewModel.Popups;
using FlashMemo.ViewModel.Wrappers;
using Microsoft.Extensions.Logging;

namespace FlashMemo.ViewModel.Factories;

public class FlameImportVMF(IImportService importServ, IUserVMBuilder userBuilder, 
                            ILogger<FlameImportVM> logger)
{
    public FlameImportVM Create(Action cancel, Action<UserVM>? onSuccess = null)
    {
        return new(importServ, cancel,
            userBuilder, logger, onSuccess);
    }
}