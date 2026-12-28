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
        string dir = TransferPath.GetDefaultDirectory(
            lastSession.LastExportDir);
            
        const char fullwidthSlash = '\uFF0F';

        string filenamePart = user.Name
            .Replace('\\', fullwidthSlash)
            .Replace('/', fullwidthSlash);

        foreach (char invalidChar in Path.GetInvalidFileNameChars())
            filenamePart = filenamePart.Replace(invalidChar, '_');

        string fileName = $"'{filenamePart}' export.flamepkg";
        string initialPath = Path.Combine(dir, fileName);
        
        return new(expService, cancel,
            user, initialPath);
    }
} 