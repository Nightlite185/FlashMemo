using System.IO;
using Microsoft.VisualBasic.FileIO;

namespace FlashMemo.Helpers;

internal static class TransferPath
{
    internal static string GetDefaultDirectory(string? rememberedDirectory)
        => rememberedDirectory is not null && Path.IsPathFullyQualified(rememberedDirectory)
            && Directory.Exists(rememberedDirectory)
                ? rememberedDirectory
                : SpecialDirectories.MyDocuments;
}