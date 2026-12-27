using System.IO;
using FlashMemo.Services;
using FlashMemo.ViewModel.Bases;
using FlashMemo.ViewModel.Wrappers;
using Microsoft.VisualBasic.FileIO;

namespace FlashMemo.ViewModel.Popups;

public partial class FlameExportVM(IExportService expService, Action cancel, UserVM user,
                                    ILastSessionService lastSession)
                                    : FlamePackageVMBase(cancel, lastSession, Path.Combine(
                                        SpecialDirectories.MyDocuments, $"'{user.Name}' export.flamepkg"))
{
    protected override async Task Confirm()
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