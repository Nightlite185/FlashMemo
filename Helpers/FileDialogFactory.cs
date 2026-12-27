using System.IO;
using FlashMemo.ViewModel.Bases;
using Microsoft.Win32;

namespace FlashMemo.Helpers;

internal static class FileDialogFactory
{
    public static FileDialog CreateForCards(bool isImport, FileFormat format, string path)
    {
        const string textFiles = "Text files (*.txt)|*.txt";
        const string csvFiles = "CSV files (*.csv)|*.csv";
        const string allFiles = "All files (*.*)|*.*";

        var (exportFilter, extension) = format switch
        {
            FileFormat.txt => ($"{textFiles}|{allFiles}", ".txt"),
            FileFormat.csv => ($"{csvFiles}|{allFiles}", ".csv"),
            _ => (allFiles, string.Empty)
        };

        var dialog = Create(isImport, isImport ? "Import cards" : "Export cards",
            isImport ? $"{textFiles}|{csvFiles}" : exportFilter, isImport ? null : extension);

        if (isImport)
            dialog.FilterIndex = format == FileFormat.csv ? 2 : 1;

        string? defaultFileName = isImport
            ? null
            : $"FlashMemo export{extension}";

        string? fileName = SetInitialDirectoryAndGetFileName(
            dialog, path, defaultFileName);

        if (fileName is not null)
            dialog.FileName = fileName;

        return dialog;
    }

    public static FileDialog CreateForPackage(bool isImport, string path)
    {
        var dialog = Create(isImport, isImport ? "Import profile" : "Export profile",
            "FlashMemo packages (*.flamePKG)|*.flamePKG", ".flamePKG");

        string? fileName = SetInitialDirectoryAndGetFileName(dialog, path);

        if (fileName?.IndexOfAny(Path.GetInvalidFileNameChars()) < 0)
            dialog.FileName = fileName;

        return dialog;
    }

    private static FileDialog Create(bool isImport, string title, string filter, string? defaultExtension)
    {
        FileDialog dialog = isImport
            ? new OpenFileDialog { CheckFileExists = true }
            : new SaveFileDialog { OverwritePrompt = false };

        dialog.Title = title;
        dialog.Filter = filter;

        if (defaultExtension is not null)
        {
            dialog.DefaultExt = defaultExtension;
            dialog.AddExtension = defaultExtension.Length > 0;
            dialog.CheckPathExists = true;
        }

        return dialog;
    }

    private static string? SetInitialDirectoryAndGetFileName(FileDialog dialog, string path,
        string? defaultFileName = null)
    {
        if (!Path.IsPathFullyQualified(path.AsSpan()) || path.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
            return defaultFileName;

        if (Directory.Exists(path))
        {
            dialog.InitialDirectory = path;
            return defaultFileName;
        }

        string? directory = Path.GetDirectoryName(path);
        
        if (Directory.Exists(directory))
            dialog.InitialDirectory = directory;

        return Path.GetFileName(path);
    }
}