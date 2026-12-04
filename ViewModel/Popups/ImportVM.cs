using System.ComponentModel;
using FlashMemo.Model.Persistence;
using FlashMemo.Services;
using FlashMemo.ViewModel.Bases;

namespace FlashMemo.ViewModel.Popups;

public partial class ImportVM(Action cancel, SafetyNet net, IImportService impService, IDeckMeta targetDeck): ImportExportVMBase(cancel)
{
    #region methods
    protected override async Task Confirm()
    {
        if (!Validate())
            return;

        int? count = Format switch
        {
            FileFormat.txt => await impService.TryImportTxtAsync(MyPath, FieldSeparator, NoteSep, targetDeck),
            FileFormat.csv => await impService.TryImportCsvAsync(MyPath, targetDeck),
            FileFormat.flamePkg => await impService.TryImportFlameAsync(MyPath, targetDeck),

            _ => throw new InvalidEnumArgumentException()
        };

        if (count is null or <= 0)
            return;

        string noun = (count == 1)
            ? "card" : "cards";
            
        Close($"Successfully imported {count} {noun}.");
    }
    #endregion
}