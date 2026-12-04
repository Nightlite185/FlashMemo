using FlashMemo.Model.Persistence;
using FlashMemo.Services;
using FlashMemo.ViewModel.Popups;

namespace FlashMemo.ViewModel.Factories;

public class ImportVMF(IImportService importer)
{
    public ImportVM Create(IDeckMeta targetDeck, Action cancel, Func<Task> onImported)
        => new(cancel, importer, targetDeck, onImported);
}