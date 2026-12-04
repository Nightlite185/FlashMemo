using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FlashMemo.ViewModel.Bases;
using Microsoft.Win32;

namespace FlashMemo.View;

public partial class ImportExportUC : UserControl
{
    public static readonly DependencyProperty IsImportProperty = DependencyProperty.Register(
        nameof(IsImport), typeof(bool), typeof(ImportExportUC), new PropertyMetadata(false));

    public static IReadOnlyList<FileFormat> ImportFormats { get; } = [FileFormat.txt, FileFormat.csv];

    public bool IsImport
    {
        get => (bool)GetValue(IsImportProperty);
        set => SetValue(IsImportProperty, value);
    }

    public ImportExportUC()
    {
        InitializeComponent();
    }

    private void BrowseButton_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not ImportExportVMBase vm)
            return;

        const string textFiles = "Text files (*.txt)|*.txt";
        const string csvFiles = "CSV files (*.csv)|*.csv";
        var (exportFilter, extension) = vm.Format switch
        {
            FileFormat.txt => ($"{textFiles}|All files (*.*)|*.*", ".txt"),
            FileFormat.csv => ($"{csvFiles}|All files (*.*)|*.*", ".csv"),
            _ => ("All files (*.*)|*.*", string.Empty)
        };

        FileDialog dialog = IsImport
            ? new OpenFileDialog
            {
                CheckFileExists = true,
                Filter = $"{textFiles}|{csvFiles}",
                FilterIndex = vm.Format == FileFormat.csv ? 2 : 1,
                Title = "Import cards"
            }
            : new SaveFileDialog
            {
                AddExtension = extension.Length > 0,
                CheckPathExists = true,
                DefaultExt = extension,
                Filter = exportFilter,
                OverwritePrompt = false,
                Title = "Export cards"
            };

        if (Directory.Exists(vm.MyPath))
        {
            dialog.InitialDirectory = vm.MyPath;
            if (!IsImport)
                dialog.FileName = $"FlashMemo export{extension}";
        }
        else if (!string.IsNullOrWhiteSpace(vm.MyPath) && vm.MyPath.IndexOfAny(Path.GetInvalidPathChars()) < 0)
        {
            string? directory = Path.GetDirectoryName(vm.MyPath);
            if (!string.IsNullOrWhiteSpace(directory) && Directory.Exists(directory))
                dialog.InitialDirectory = directory;

            dialog.FileName = Path.GetFileName(vm.MyPath);
        }

        if (dialog.ShowDialog() != true)
            return;

        if (IsImport)
        {
            vm.Format = string.Equals(Path.GetExtension(dialog.FileName), ".csv", StringComparison.OrdinalIgnoreCase)
                ? FileFormat.csv
                : FileFormat.txt;
        }

        vm.MyPath = dialog.FileName;
        FilePathTextBox.CaretIndex = FilePathTextBox.Text.Length;
        FilePathTextBox.Focus();
    }

    private async void Root_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is not ImportExportVMBase vm)
            return;

        if (e.Key == Key.Escape)
        {
            if (!vm.ConfirmCommand.IsRunning)
                vm.CloseCommand.Execute(null);
            e.Handled = true;
            return;
        }

        if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.Control)
            return;

        if (vm.ConfirmCommand.CanExecute(null))
            await vm.ConfirmCommand.ExecuteAsync(null);

        e.Handled = true;
    }
}