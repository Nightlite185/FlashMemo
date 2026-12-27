using FlashMemo.Helpers;
using FlashMemo.Model.Persistence;
using FlashMemo.Services;
using FlashMemo.ViewModel.Popups;

namespace FlashMemo.ViewModel.Factories;

public class ImportVMF(IImportService importer, IVMEventBus bus, ILastSessionService lastSession)
{
    public ImportVM Create(IDeckMeta targetDeck, Action cancel)
    {
        string dir = TransferPath.GetDefaultDirectory(lastSession.LastImportDir);

        return new ImportVM(
            cancel, importer, targetDeck,
            bus, dir);
    }
}