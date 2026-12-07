using System.ComponentModel.DataAnnotations;
using FlashMemo.Model.Persistence;
using FlashMemo.Services;
using FlashMemo.ViewModel.Bases;

namespace FlashMemo.ViewModel.Popups;

public sealed class ImportVM : ImportExportVMBase
{
    private readonly IImportService importer;
    private readonly IDeckMeta targetDeck;
    private readonly IVMEventBus bus;
    public string TargetDeckName => targetDeck.Name;

    public ImportVM(Action cancel, IImportService importService, IDeckMeta targetDeck, IVMEventBus bus)
        : base(cancel)
    {
        this.importer = importService;
        this.targetDeck = targetDeck;
        this.bus = bus;

        ErrorsChanged += (_, _) => ConfirmCommand.NotifyCanExecuteChanged();
        Validate();
    }

    protected override ValidationResult? ValidateFormat(FileFormat value)
        => value is FileFormat.txt or FileFormat.csv
            ? ValidationResult.Success
            : new ValidationResult("Choose TXT or CSV to import.");

    protected override async Task Confirm()
    {
        if (!Validate())
            return;

        var result = Format switch
        {
            FileFormat.txt => await importer.TryImportTxtAsync(
                MyPath, FieldSeparator, NoteSep, targetDeck),

            FileFormat.csv => await importer.TryImportCsvAsync(
                MyPath, targetDeck),

            _ => throw new NotSupportedException()
        };

        if (result is not { TotalRows: > 0 } imported)
            return;

        string noun = imported.TotalRows == 1 ? "card" : "cards";
        string message = $"Imported {imported.ImportedCount} out of {imported.TotalRows} {noun}.";
        int skipped = imported.TotalRows - imported.ImportedCount;
        
        if (skipped > 0) message += 
            $" Skipped {skipped} with a blank front or back.";

        if (imported.ImportedCount > 0)
            bus.NotifyDomain();

        Close(message);
    }
}