using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FlashMemo.ViewModel.Bases;
using Microsoft.Win32;

namespace FlashMemo.View;

public partial class FlamePackageUC : UserControl
{
    public static readonly DependencyProperty IsImportProperty = DependencyProperty.Register(
        nameof(IsImport), typeof(bool), typeof(FlamePackageUC), new PropertyMetadata(false));

    public bool IsImport
    {
        get => (bool)GetValue(IsImportProperty);
        set => SetValue(IsImportProperty, value);
    }

    public FlamePackageUC() => InitializeComponent();

    private void FocusPath(object sender, RoutedEventArgs e) => FilePathTextBox.Focus();

    private void BrowseForPackage(object sender, RoutedEventArgs e)
    {
        FileDialog dialog = IsImport
            ? new OpenFileDialog { Title = "Import profile", CheckFileExists = true }
            : new SaveFileDialog { Title = "Export profile", OverwritePrompt = false };

        dialog.Filter = "FlashMemo packages (*.flamePKG)|*.flamePKG";
        dialog.DefaultExt = ".flamePKG";
        dialog.AddExtension = true;
        dialog.CheckPathExists = true;

        string path = FilePathTextBox.Text;
        if (Directory.Exists(path))
            dialog.InitialDirectory = path;
        else if (!string.IsNullOrWhiteSpace(path) && path.IndexOfAny(Path.GetInvalidPathChars()) < 0)
        {
            string? directory = Path.GetDirectoryName(path);
            if (Directory.Exists(directory))
                dialog.InitialDirectory = directory;

            string fileName = Path.GetFileName(path);
            if (fileName.IndexOfAny(Path.GetInvalidFileNameChars()) < 0)
                dialog.FileName = fileName;
        }

        if (dialog.ShowDialog(Window.GetWindow(this)) != true)
            return;

        FilePathTextBox.SetCurrentValue(TextBox.TextProperty, dialog.FileName);
        FilePathTextBox.Focus();
        FilePathTextBox.CaretIndex = FilePathTextBox.Text.Length;
    }

    private void HandlePopupKeys(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || DataContext is not PopupVMBase popup)
            return;

        if (!popup.ConfirmCommand.IsRunning)
            popup.CloseCommand.Execute(null);
        e.Handled = true;
    }
}