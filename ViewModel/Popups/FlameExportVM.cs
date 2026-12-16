using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using FlashMemo.Services;
using FlashMemo.ViewModel.Bases;
using FlashMemo.ViewModel.Wrappers;

namespace FlashMemo.ViewModel.Popups;

public partial class FlameExportVM(ExportService expService, IDialogService dialogs, Action cancel, UserVM user): PopupVMBase(cancel)
{
    [ObservableProperty]
    public partial string MyPath { get; set; }

    protected override async Task Confirm()
    {
        string path = MyPath;

        if (!Directory.Exists(Path.GetDirectoryName(path)))
        {
            dialogs.ShowInvalidPath();
            return;
        }

        if (File.Exists(path))
        {
            var ans = dialogs.ShowWarning("File at the given path already exists, do you want to overwrite it?",
                buttons: DialogButtons.YesNo);

            if (ans is not DialogResult.Yes)
                return;
        }

        bool success = await expService
            .TryExportFlame(user.Id, path);
        
        if (success) Close(
            $"Successfully exported {user.Name}'s whole collection to a .flamePKG file!");
    }
}