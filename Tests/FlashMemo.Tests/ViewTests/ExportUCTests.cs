using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using FlashMemo.Helpers;
using FlashMemo.Services;
using FlashMemo.View;
using FlashMemo.ViewModel.Bases;
using FlashMemo.ViewModel.Popups;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace FlashMemo.Tests.ViewTests;

[Collection("WPF")]
public class ExportUCTests(WpfTestHost host)
{
    [Fact]
    public Task MissingStateWarning_TracksSelectionSelectAllResetAndFormat() => host.Run(() =>
    {
        var resources = Application.Current.Resources;
        resources["DarkAlwaysEnabledComboBox"] = new Style(typeof(ComboBox));
        resources["EnumToReadableTextConverter"] = new EnumToReadableTextConverter();
        foreach (string key in new[] { "NavTextBrush", "NavPressedBrush", "NavHoverBrush" })
            resources[key] = Brushes.White;

        var vm = new ExportVM(7, Mock.Of<ICardQueryService>(), Mock.Of<IExportService>(),
            Mock.Of<IDialogService>(), () => { }, [], [], NullLogger<ExportVM>.Instance, Helpers.GetSafetyNet())
        {
            Format = FileFormat.csv
        };
        var view = new ExportUC { DataContext = vm };
        view.Measure(new Size(540, 1_200));
        view.Arrange(new Rect(0, 0, 540, 1_200));
        var warning = (TextBlock)view.FindName("MissingStateWarning");

        void AssertWarning(bool visible)
        {
            view.Dispatcher.Invoke(() => { }, DispatcherPriority.DataBind);
            view.UpdateLayout();
            bool visibleInLayout = true;
            for (DependencyObject? element = warning; element is not null; element = VisualTreeHelper.GetParent(element))
            {
                if (element is UIElement ui && ui.Visibility != Visibility.Visible)
                    visibleInLayout = false;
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
}