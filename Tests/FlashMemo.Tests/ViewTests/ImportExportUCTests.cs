using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.Input;
using FlashMemo.Helpers;
using FlashMemo.Model.Persistence;
using FlashMemo.Services;
using FlashMemo.View;
using FlashMemo.ViewModel.Bases;
using FlashMemo.ViewModel.Factories;
using FlashMemo.ViewModel.Popups;
using FlashMemo.ViewModel.Wrappers;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualBasic.FileIO;
using Microsoft.Win32;
using Moq;

namespace FlashMemo.Tests.ViewTests;

[Collection("WPF")]
public class ImportExportUCTests(WpfTestHost host)
{
    [Theory]
    [InlineData(@".\transfer")]
    [InlineData(@"C:transfer")]
    [InlineData(@"\transfer")]
    public Task FileDialogFactory_IgnoresUnqualifiedPaths(string path) => host.Run(() =>
    {
        var cards = FileDialogFactory.CreateForCards(false, FileFormat.txt, path + ".txt");
        var package = FileDialogFactory.CreateForPackage(true, path + ".flamepkg");

        cards.InitialDirectory.Should().BeEmpty();
        cards.FileName.Should().Be("FlashMemo export.txt");
        package.InitialDirectory.Should().BeEmpty();
        package.FileName.Should().BeEmpty();
        string? directory = Path.GetDirectoryName(path);
        TransferPath.GetDefaultDirectory(directory).Should().Be(SpecialDirectories.MyDocuments);
    });

    [Theory]
    [InlineData(false, "cards.txt")]
    [InlineData(true, @"C:profile.flamepkg")]
    public Task UnqualifiedTransferPath_ShowsAnErrorOnlyOnConfirmation(bool isPackage, string typedPath) => host.Run(() =>
    {
        AddTransferResources();
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        dialogs.Setup(service => service.ShowError(DialogService.FullPathRequiredMessage, "Error", DialogButtons.OK))
            .Returns(DialogResult.OK);
        bool closed = false;
        UserControl view;

        if (isPackage)
        {
            var service = Helpers.CreateExportService(Mock.Of<INoteSerializer>(MockBehavior.Strict), [], dialogs.Object);
            var profile = new UserVM(new UserEntity { Id = 7, Name = "Profile" }, default);
            var vm = new FlameExportVM(service, () => closed = true, profile, "");
            view = new FlamePackageUC { DataContext = vm };
        }
        else
        {
            var service = Helpers.CreateImportService(Mock.Of<IDbContextFactory<AppDbContext>>(MockBehavior.Strict), dialogs.Object);
            var vm = new ImportVM(() => closed = true, service, new Deck(), new VMEventBus(), "");
            view = new ImportExportUC { IsImport = true, DataContext = vm };
        }

        view.Measure(new Size(540, 1_200));
        view.Arrange(new Rect(0, 0, 540, 1_200));
        view.Dispatcher.Invoke(() => { }, DispatcherPriority.DataBind);
        var path = (TextBox)view.FindName("FilePathTextBox");
        var confirm = (Button)view.FindName("ConfirmButton");
        path.SetCurrentValue(TextBox.TextProperty, typedPath);
        view.Dispatcher.Invoke(() => { }, DispatcherPriority.DataBind);

        Validation.GetHasError(path).Should().BeFalse();
        confirm.IsEnabled.Should().BeTrue();
        dialogs.VerifyNoOtherCalls();

        ((IAsyncRelayCommand)confirm.Command).ExecuteAsync(null).GetAwaiter().GetResult();

        dialogs.Verify(service => service.ShowError(DialogService.FullPathRequiredMessage, "Error", DialogButtons.OK), Times.Once);
        dialogs.VerifyNoOtherCalls();
        path.Text.Should().Be(typedPath);
        closed.Should().BeFalse();
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task FileDialogFactory_SetsTheStartingFolderAndFilename(bool isImport) => host.Run(() =>
    {
        string directory = Path.TrimEndingDirectorySeparator(Path.GetTempPath());
        var cards = FileDialogFactory.CreateForCards(isImport, FileFormat.csv, directory);
        var package = FileDialogFactory.CreateForPackage(isImport, Path.Combine(directory, "profile.flamepkg"));

        cards.InitialDirectory.Should().Be(directory);
        cards.FileName.Should().Be(isImport ? "" : "FlashMemo export.csv");
        package.InitialDirectory.Should().Be(directory);
        package.FileName.Should().Be("profile.flamepkg");

        if (isImport)
        {
            cards.Should().BeOfType<OpenFileDialog>().Which.CheckFileExists.Should().BeTrue();
            package.Should().BeOfType<OpenFileDialog>().Which.CheckFileExists.Should().BeTrue();
            cards.FilterIndex.Should().Be(2);
        }
        else
        {
            cards.Should().BeOfType<SaveFileDialog>().Which.OverwritePrompt.Should().BeFalse();
            package.Should().BeOfType<SaveFileDialog>().Which.OverwritePrompt.Should().BeFalse();
        }
    });

    [Fact]
    public Task MissingStateWarning_TracksSelectionSelectAllResetAndFormat() => host.Run(() =>
    {
        AddTransferResources();

        var vm = new ExportVM(7, Mock.Of<IExportService>(), () => { }, [], [],
            Path.Combine(Path.GetTempPath(), "export.txt"))
        {
            Format = FileFormat.csv
        };
        var view = new ImportExportUC { DataContext = vm };
        view.Measure(new Size(540, 1_200));
        view.Arrange(new Rect(0, 0, 540, 1_200));
        var format = (ComboBox)view.FindName("FormatComboBox");
        var csvOptions = (ContentControl)view.FindName("CsvOptions");
        var header = (ContentControl)view.FindName("TransferHeader");
        var path = (TextBox)view.FindName("FilePathTextBox");

        vm.MyPath = "";
        view.Dispatcher.Invoke(() => { }, DispatcherPriority.DataBind);
        format.Items.Cast<FileFormat>().Should().Equal(FileFormat.txt, FileFormat.csv);
        Validation.GetErrors(path).Should().ContainSingle().Which.ErrorContent.ToString().Should().Be("Choose a file.");
        Validation.GetHasError(header).Should().BeFalse();
        Validation.GetHasError(csvOptions).Should().BeFalse();

        path.SetCurrentValue(TextBox.TextProperty, "cards.csv");
        Validation.GetHasError(path).Should().BeFalse();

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

        vm.StateColumn.IsRequired.Should().BeFalse();
        AssertWarning(false);
        vm.StateColumn.IsSelected = false;
        AssertWarning(true);
        vm.SelectAllCsvColumnsCommand.Execute(null);
        AssertWarning(false);
        vm.StateColumn.IsSelected = false;
        vm.ResetCsvColumnsCommand.Execute(null);
        AssertWarning(false);
        vm.StateColumn.IsSelected = false;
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
        var deck = new Deck { Name = "French" };
        var importer = new Mock<IImportService>(MockBehavior.Strict);
        string rememberedDirectory = Path.GetTempPath();
        var session = new Mock<ILastSessionService>();
        session.SetupGet(service => service.LastImportDir).Returns(rememberedDirectory);
        var factory = new ImportVMF(importer.Object, new VMEventBus(), session.Object);
        var vm = factory.Create(deck, () => { });
        vm.ConfirmCommand.CanExecute(null).Should().BeFalse();
        var view = new ImportExportUC { IsImport = true, DataContext = vm };
        view.Measure(new Size(540, 1_200));
        view.Arrange(new Rect(0, 0, 540, 1_200));
        view.Dispatcher.Invoke(() => { }, DispatcherPriority.DataBind);
        var format = (ComboBox)view.FindName("FormatComboBox");
        var path = (TextBox)view.FindName("FilePathTextBox");
        var fieldSeparator = (TextBox)view.FindName("FieldSeparatorTextBox");
        var noteSeparator = (ComboBox)view.FindName("NoteSeparatorComboBox");
        var confirm = (Button)view.FindName("ConfirmButton");
        var confirmCommand = (IAsyncRelayCommand)confirm.Command;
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
        path.Text.Should().Be(rememberedDirectory);
        Validation.GetErrors(path).Should().ContainSingle().Which.ErrorContent.ToString()
            .Should().Be("Choose a filename, not a folder, with valid characters.");
        Validation.GetHasError(header).Should().BeFalse();
        Validation.GetHasError(csvOptions).Should().BeFalse();
        confirmCommand.ExecuteAsync(null).GetAwaiter().GetResult();
        separators.Visibility.Should().Be(Visibility.Visible);
        csvOptions.ContentTemplate.Should().BeNull();

        path.SetCurrentValue(TextBox.TextProperty, "cards.txt");
        vm.MyPath.Should().Be("cards.txt");
        confirm.IsEnabled.Should().BeTrue();

        noteSeparator.SetCurrentValue(ComboBox.SelectedItemProperty, NoteSeparator.Space);
        vm.NoteSep.Should().Be(NoteSeparator.Space);
        confirm.IsEnabled.Should().BeFalse();
        confirmCommand.ExecuteAsync(null).GetAwaiter().GetResult();

        fieldSeparator.SetCurrentValue(TextBox.TextProperty, "::");
        vm.FieldSeparator.Should().Be("::");
        confirm.IsEnabled.Should().BeTrue();
        importer.Setup(service => service.TryImportTxtAsync("cards.txt", "::", NoteSeparator.Space, deck))
            .ReturnsAsync(new ImportResult(0, 0));
        confirmCommand.ExecuteAsync(null).GetAwaiter().GetResult();

        format.SetCurrentValue(ComboBox.SelectedItemProperty, FileFormat.csv);
        vm.Format.Should().Be(FileFormat.csv);
        confirm.IsEnabled.Should().BeFalse();
        confirmCommand.ExecuteAsync(null).GetAwaiter().GetResult();
        separators.Visibility.Should().Be(Visibility.Collapsed);
        csvOptions.Visibility.Should().Be(Visibility.Collapsed);
        csvOptions.ContentTemplate.Should().BeNull();

        path.SetCurrentValue(TextBox.TextProperty, "cards.CSV");
        vm.MyPath.Should().Be("cards.CSV");
        confirm.IsEnabled.Should().BeTrue();
        importer.Setup(service => service.TryImportCsvAsync("cards.CSV", deck)).ReturnsAsync(new ImportResult(0, 0));
        confirmCommand.ExecuteAsync(null).GetAwaiter().GetResult();

        importer.Verify(service => service.TryImportTxtAsync("cards.txt", "::", NoteSeparator.Space, deck), Times.Once);
        importer.Verify(service => service.TryImportCsvAsync("cards.CSV", deck), Times.Once);
        importer.VerifyNoOtherCalls();
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task PackagePath_ValidatesInitialValueAndEveryEdit(bool isImport) => host.Run(() =>
    {
        AddTransferResources();
        var imports = new Mock<IImportService>(MockBehavior.Strict);
        var exports = new Mock<IExportService>(MockBehavior.Strict);
        var profile = new UserVM(new UserEntity { Id = 7, Name = "Profile" }, default);
        FlamePackageVMBase vm = isImport
            ? new FlameImportVM(imports.Object, () => { }, Mock.Of<IDialogService>(),
                Mock.Of<IUserVMBuilder>(), NullLogger<FlameImportVM>.Instance, _ => true)
            : new FlameExportVM(exports.Object, () => { }, profile, Path.Combine(Path.GetTempPath(), "profile.flamepkg"));

        var view = new FlamePackageUC { IsImport = isImport, DataContext = vm };
        view.Measure(new Size(460, 600));
        view.Arrange(new Rect(0, 0, 460, 600));
        view.Dispatcher.Invoke(() => { }, DispatcherPriority.DataBind);
        var path = (TextBox)view.FindName("FilePathTextBox");
        var confirm = (Button)view.FindName("ConfirmButton");
        var messages = (ItemsControl)view.FindName("PathValidationMessages");

        vm.HasErrors.Should().Be(isImport);
        confirm.Command.Should().BeSameAs(vm.ConfirmCommand);
        path.Text.Should().Be(vm.MyPath);
        confirm.IsEnabled.Should().Be(!isImport);
        Validation.GetHasError(path).Should().Be(isImport);
        if (!isImport) Path.GetExtension(vm.MyPath).Should().Be(".flamepkg");

        foreach (var (value, error) in new[]
        {
            ("profile", "The filename must end in '.flamepkg'"),
            ("profile.txt", "The filename must end in '.flamepkg'"),
            ("   ", "Choose a file."),
            ("", "Choose a file.")
        })
        {
            path.SetCurrentValue(TextBox.TextProperty, value);
            view.Dispatcher.Invoke(() => { }, DispatcherPriority.DataBind);
            vm.MyPath.Should().Be(value);
            vm.HasErrors.Should().BeTrue();
            confirm.IsEnabled.Should().BeFalse();
            Validation.GetErrors(path).Should().ContainSingle().Which.ErrorContent.ToString().Should().Be(error);
            messages.Items.Cast<ValidationError>().Should().ContainSingle().Which.ErrorContent.ToString().Should().Be(error);
            messages.Visibility.Should().Be(Visibility.Visible);
            Validation.GetErrorTemplate(path).Should().BeSameAs(view.Resources["PathValidationErrorTemplate"]);
            vm.ConfirmCommand.ExecuteAsync(null).GetAwaiter().GetResult();
        }

        imports.VerifyNoOtherCalls();
        exports.VerifyNoOtherCalls();

        const string validPath = "profile.FlamePKG";
        path.SetCurrentValue(TextBox.TextProperty, validPath);
        view.Dispatcher.Invoke(() => { }, DispatcherPriority.DataBind);
        vm.HasErrors.Should().BeFalse();
        confirm.IsEnabled.Should().BeTrue();
        Validation.GetHasError(path).Should().BeFalse();
        messages.Visibility.Should().Be(Visibility.Collapsed);
        if (isImport)
            imports.Setup(service => service.TryReadFlameAsync(validPath)).ReturnsAsync((UserEntity?)null);
        else
            exports.Setup(service => service.TryExportFlame(profile.Id, validPath)).ReturnsAsync(false);

        vm.ConfirmCommand.ExecuteAsync(null).GetAwaiter().GetResult();
        imports.VerifyAll();
        exports.VerifyAll();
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