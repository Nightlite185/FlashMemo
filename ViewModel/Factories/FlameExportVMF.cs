using System.IO;
using FlashMemo.Services;
using FlashMemo.ViewModel.Popups;
using FlashMemo.ViewModel.Wrappers;
using Microsoft.VisualBasic.FileIO;

namespace FlashMemo.ViewModel.Factories;

public class FlameExportVMF(IExportService expService, ILastSessionService lastSession)
{
    public FlameExportVM Create(Action cancel, UserVM user)
    {
        string dir = (Directory.Exists(lastSession.LastExportDir))
            ? lastSession.LastExportDir
            : SpecialDirectories.MyDocuments;

        string fileName = $"'{user.Name}' export.flamepkg";
        
        string initialPath = Path.Combine(dir, fileName);

        return new(expService, cancel, user, initialPath);
    }
}