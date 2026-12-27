using System.IO;
using FlashMemo.Helpers;
using FlashMemo.Services;
using FlashMemo.ViewModel.Popups;
using FlashMemo.ViewModel.Wrappers;

namespace FlashMemo.ViewModel.Factories;

public class FlameExportVMF(IExportService expService, ILastSessionService lastSession)
{
    public FlameExportVM Create(Action cancel, UserVM user)
    {
        string dir = TransferPath.GetDefaultDirectory(lastSession.LastExportDir);

        string fileName = $"'{user.Name}' export.flamepkg";
        
        string initialPath = Path.Combine(dir, fileName);

        return new(expService, cancel, user, initialPath);
    }
}