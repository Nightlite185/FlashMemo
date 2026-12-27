using System.IO;
using FlashMemo.Model.Persistence;
using FlashMemo.Services;
using FlashMemo.ViewModel.Popups;
using Microsoft.VisualBasic.FileIO;

namespace FlashMemo.ViewModel.Factories;

public class ImportVMF(IImportService importer, IVMEventBus bus, ILastSessionService lastSession)
{
    public ImportVM Create(IDeckMeta targetDeck, Action cancel)
    {
        string dir = (Directory.Exists(lastSession.LastImportDir))
            ? lastSession.LastImportDir
            : SpecialDirectories.MyDocuments;

        return new ImportVM(
            cancel, importer, targetDeck,
            bus, dir);
    }
}