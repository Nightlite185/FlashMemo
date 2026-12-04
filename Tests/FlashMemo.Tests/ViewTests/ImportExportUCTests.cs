using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using FlashMemo.Helpers;
using FlashMemo.Model.Persistence;
using FlashMemo.Services;
using FlashMemo.View;
using FlashMemo.ViewModel.Bases;
using FlashMemo.ViewModel.Factories;
using FlashMemo.ViewModel.Popups;
using FluentAssertions;
using Moq;

namespace FlashMemo.Tests.ViewTests;

[Collection("WPF")]
public class ImportExportUCTests(WpfTestHost host)
{
    [Fact]
    public Task MissingStateWarning_TracksSelectionSelectAllResetAndFormat() => host.Run(() =>
    {
        AddTransferResources();

        var vm = new ExportVM(7, Mock.Of<IExportService>(), () => { }, [], [])
        {
            Format = FileFormat.csv
        };
        var view = new ImportExportUC { DataContext = vm };
        view.Measure(new Size(540, 1_200));
        view.Arrange(new Rect(0, 0, 540, 1_200));
        var csvOptions = (ContentControl)view.FindName("CsvOptions");

        void AssertWarning(bool visible)
        {
            view.Dispatcher.Invoke(() => { }, DispatcherPriority.DataBind);
            view.UpdateLayout();
            bool visibleInLayout = false;
            if (csvOptions.Visibility == Visibility.Visible)
            {
                var presenter = (ContentPresenter)VisualTreeHelper.GetChild(csvOptions, 0);
                var columns = (ItemsControl)csvOptions.ContentTemplate.FindName("CsvColumnOptions", presenter);
                columns.Items.Count.Should().Be(vm.CsvColumns.Count);
                var warning = (TextBlock)csvOptions.ContentTemplate.FindName("MissingStateWarning", presenter);
                visibleInLayout = warning.Visibility == Visibility.Visible;
            }
            visibleInLayout.Should().Be(visible);
        }

        AssertWarning(true);
        vm.StateColumn.IsSelected = true;
        AssertWarning(false);
        vm.StateColumn.IsSelected = false;
        AssertWarning(true);
        vm.SelectAllCsvColumnsCommand.Execute(null);
        AssertWarning(false);
        vm.ResetCsvColumnsCommand.Execute(null);
        AssertWarning(true);
        vm.Format = FileFormat.txt;
        AssertWarning(false);
        vm.Format = FileFormat.csv;
        AssertWarning(true);
        vm.ConfirmCommand.CanExecute(null).Should().BeTrue();
    });

    [Fact]
    public Task Import_BindsFileAndFormatAndKeepsCsvExportOptionsHidden() => host.Run(() =>
    {
        AddTransferResources();
        var factory = new ImportVMF(Mock.Of<IImportService>());
        var vm = factory.Create(new Deck { Name = "French" }, () => { }, () => Task.CompletedTask);
        vm.ConfirmCommand.CanExecute(null).Should().BeFalse();
        var view = new ImportExportUC { IsImport = true, DataContext = vm };
        view.Measure(new Size(540, 1_200));
        view.Arrange(new Rect(0, 0, 540, 1_200));
        view.Dispatcher.Invoke(() => { }, DispatcherPriority.DataBind);
        var format = (ComboBox)view.FindName("FormatComboBox");
        var path = (TextBox)view.FindName("FilePathTextBox");
        var confirm = (Button)view.FindName("ConfirmButton");
        var separators = (Border)view.FindName("TextSeparators");
        var csvOptions = (ContentControl)view.FindName("CsvOptions");
        var header = (ContentControl)view.FindName("TransferHeader");
        var headerPresenter = (ContentPresenter)VisualTreeHelper.GetChild(header, 0);
        var headerPanel = (StackPanel)VisualTreeHelper.GetChild(headerPresenter, 0);

        format.Items.Cast<FileFormat>().Should().Equal(FileFormat.txt, FileFormat.csv);
        headerPanel.Children.OfType<TextBlock>().Select(text => text.Text)
            .Should().Equal("Import cards", "Destination deck: French");
        confirm.Content.Should().Be("Import");
        confirm.Command.Should().BeSameAs(vm.ConfirmCommand);
        confirm.IsEnabled.Should().BeFalse();
        separators.Visibility.Should().Be(Visibility.Visible);
        csvOptions.ContentTemplate.Should().BeNull();

        path.SetCurrentValue(TextBox.TextProperty, "cards.txt");
        vm.MyPath.Should().Be("cards.txt");
        confirm.IsEnabled.Should().BeTrue();

        format.SetCurrentValue(ComboBox.SelectedItemProperty, FileFormat.csv);
        vm.Format.Should().Be(FileFormat.csv);
        confirm.IsEnabled.Should().BeFalse();
        separators.Visibility.Should().Be(Visibility.Collapsed);
        csvOptions.Visibility.Should().Be(Visibility.Collapsed);
        csvOptions.ContentTemplate.Should().BeNull();

        path.SetCurrentValue(TextBox.TextProperty, "cards.CSV");
        vm.MyPath.Should().Be("cards.CSV");
        confirm.IsEnabled.Should().BeTrue();
    });

    private static void AddTransferResources()
    {
        var resources = Application.Current.Resources;
        resources["DarkAlwaysEnabledComboBox"] = new Style(typeof(ComboBox));
        resources["EnumToReadableTextConverter"] = new EnumToReadableTextConverter();
        foreach (string key in new[] { "NavTextBrush", "NavPressedBrush", "NavHoverBrush" })
            resources[key] = Brushes.White;
    }
}