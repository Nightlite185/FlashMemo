using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FlashMemo.Helpers;
using FlashMemo.ViewModel.Bases;

namespace FlashMemo.View;

public partial class ImportExportUC : UserControl
{
    public static readonly DependencyProperty IsImportProperty = DependencyProperty.Register(
        nameof(IsImport), typeof(bool), typeof(ImportExportUC), new PropertyMetadata(false));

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

        var dialog = FileDialogFactory.CreateForCards(
            IsImport, vm.Format, vm.MyPath);

        if (dialog.ShowDialog() != true)
            return;

        if (IsImport)
        {
            vm.Format = string.Equals(
                Path.GetExtension(dialog.FileName), ".csv",
                StringComparison.OrdinalIgnoreCase)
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