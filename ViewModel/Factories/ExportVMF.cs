using System.IO;
using FlashMemo.Helpers;
using FlashMemo.Services;
using FlashMemo.ViewModel.Popups;
using FlashMemo.ViewModel.Wrappers;
using Microsoft.VisualBasic.FileIO;

namespace FlashMemo.ViewModel.Factories;

public class ExportVMF(IExportService exporter, ICountingService counter,
                        IDialogService dialogs, SafetyNet net, ILastSessionService lastSession)
{
    public async Task<ExportVM?> TryCreateAsync(long userId, IEnumerable<DeckNode> deckTree, Action cancel)
    {
        var res = await net.TryUnsafe(
            action: async () =>
            {
                var selectedRoots = deckTree.GetSelectedRoots();
                var flatIds = selectedRoots
                    .Flatten()
                    .Select(d => d.Id)
                    .Distinct()
                    .ToArray();

                if (await counter.AllCardsInDecks(flatIds) == 0)
                {
                    dialogs.ShowNoCardsFoundToExport();
                    return null;
                }

                var vm = new ExportVM(userId, exporter, cancel, flatIds,
                    selectedRoots, GetInitialPath());

                vm.ErrorsChanged += (_, _) => vm.ConfirmCommand.NotifyCanExecuteChanged();
                
                foreach (var column in vm.CsvColumns)
                {
                    column.PropertyChanged += (_, args) =>
                    {
                        if (args.PropertyName == nameof(CsvColumnOptionVM.IsSelected))
                            vm.ValidateCsvColumns();
                    };
                }
                vm.Validate();

                return vm;
            },
            actionTried: "open the export menu",
            retry: true);

        if (!res.Success || res.Value is not { } vm)
            return null;

        return vm;
    }

    private string GetInitialPath()
    {
        string dir = (Directory.Exists(lastSession.LastExportDir))
            ? lastSession.LastExportDir
            : SpecialDirectories.MyDocuments;

        return Path.Combine(dir,
            $"{DateTime.Today:dd.MM.yyyy} FM_export.txt");
    }
}