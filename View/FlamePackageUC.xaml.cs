using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FlashMemo.Helpers;
using FlashMemo.ViewModel.Bases;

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
        var dialog = FileDialogFactory.CreateForPackage(
            IsImport, FilePathTextBox.Text);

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