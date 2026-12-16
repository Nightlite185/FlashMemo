using FlashMemo.Services;
using FlashMemo.ViewModel.Popups;
using FlashMemo.ViewModel.Wrappers;

namespace FlashMemo.ViewModel.Factories;

public class FlameExportVMF(IExportService expService)
{
    public FlameExportVM Create(Action cancel, UserVM user)
    {
        return new(expService, cancel, user);
    }
}