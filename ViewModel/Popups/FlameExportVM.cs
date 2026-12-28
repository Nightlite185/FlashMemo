using FlashMemo.Services;
using FlashMemo.ViewModel.Bases;
using FlashMemo.ViewModel.Wrappers;

namespace FlashMemo.ViewModel.Popups;

public partial class FlameExportVM(IExportService expService, Action cancel, UserVM user, string initialPath)
                                    : FlamePackageVMBase(cancel, initialPath)
{
    protected override async Task TransferAsync()
    {
        ValidateAllProperties();
        if (HasErrors) return;

        string path = MyPath;

        bool success = await expService
            .TryExportFlame(user.Id, path);
        
        if (success) Close(
            $"Successfully exported {user.Name}'s whole collection to a .flamePKG file!");
    }
}