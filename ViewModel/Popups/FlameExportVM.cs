using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using FlashMemo.Services;
using FlashMemo.ViewModel.Bases;
using FlashMemo.ViewModel.Wrappers;
using Microsoft.VisualBasic.FileIO;

namespace FlashMemo.ViewModel.Popups;

public partial class FlameExportVM(IExportService expService, Action cancel, UserVM user)
                                    : PopupVMBase(cancel)
{
    [ObservableProperty]
    public partial string MyPath { get; set; } = Path.Combine(
        SpecialDirectories.MyDocuments, $"'{user.Name}' export");

    protected override async Task Confirm()
    {
        string path = MyPath;

        bool success = await expService
            .TryExportFlame(user.Id, path);
        
        if (success) Close(
            $"Successfully exported {user.Name}'s whole collection to a .flamePKG file!");
    }
}