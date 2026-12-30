using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.Input;
using FlashMemo.Model.Persistence;
using FlashMemo.Repositories;
using FlashMemo.Services;
using FlashMemo.View;
using FlashMemo.ViewModel.Bases;
using FlashMemo.ViewModel.Factories;
using FlashMemo.ViewModel.Popups;
using FlashMemo.ViewModel.Windows;
using FlashMemo.ViewModel.Wrappers;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Syncfusion.UI.Xaml.SfToastNotification;
using SmoothScrollViewer = EleCho.WpfSuite.Controls.ScrollViewer;

namespace FlashMemo.Tests.ViewTests;

[Collection("WPF")]
public class UserSelectWindowTests(WpfTestHost host)
{
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, null)]
    [InlineData(false, null)]
    public Task PackageTransfer_ShowsToastOnlyAfterSuccessfulDismissal(bool isImport, bool? success) => host.Run(() =>
    {
        Application.Current.Resources["NavTextBrush"] = Brushes.White;
        var imports = new Mock<IImportService>(MockBehavior.Strict);
        var exports = new Mock<IExportService>(MockBehavior.Strict);
        var builder = new Mock<IUserVMBuilder>(MockBehavior.Strict);
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        var profile = new UserEntity { Id = 7, Name = "Profile" };
        var user = new UserVM(profile, default);
        var other = new UserVM(new UserEntity { Id = 8, Name = "Other profile" }, default);
        var session = Mock.Of<ILastSessionService>();
        var vm = new UserSelectVM(null!, builder.Object, null!, null!, null!, NullLogger<UserSelectVM>.Instance,
            dialogs.Object, Helpers.GetSafetyNet(dialogs.Object), new FlameExportVMF(exports.Object, session),
            new FlameImportVMF(imports.Object, builder.Object, NullLogger<FlameImportVM>.Instance, dialogs.Object, session));
        if (!isImport)
        {
            vm.Users.Add(other);
            vm.Users.Add(user);
        }

        var shown = new List<ToastOptions>();
        var closed = new List<string>();
        var window = new UserSelectWindow((sender, options) =>
        {
            var popupContent = (ContentControl)((UserSelectWindow)sender).FindName("PopupContent");
            popupContent.Content.Should().BeNull();
            ((Grid)popupContent.Parent).Visibility.Should().Be(Visibility.Collapsed);
            if (isImport) vm.Users.Should().ContainSingle().Which.Should().BeSameAs(user);
            else vm.Users.Should().Equal(other, user);
            shown.Add(options);
        }, id =>
        {
            closed.Add(id);
            return true;
        }) { VM = vm, DataContext = vm };

        try
        {
            var list = ArrangeUserList(window);
            window.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            if (isImport)
            {
                vm.Users.Should().BeEmpty();
                var button = FindButton((DependencyObject)window.Content, "Import profile");
                button.IsEnabled.Should().BeTrue();
                button.Command.Should().BeSameAs(vm.ImportUserCommand);
                ((IAsyncRelayCommand)button.Command).ExecuteAsync(button.CommandParameter).GetAwaiter().GetResult();
            }
            else
            {
                list.SelectedItem = other;
                var row = (ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(user);
                var button = FindButton(row, "Export user");
                button.Command.Should().BeSameAs(vm.ExportUserCommand);
                button.CommandParameter.Should().BeSameAs(user);
                ((IAsyncRelayCommand)button.Command).ExecuteAsync(button.CommandParameter).GetAwaiter().GetResult();
            }

            var popup = vm.CurrentPopup.Should().BeAssignableTo<FlamePackageVMBase>().Subject;
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.DataBind);
            var content = (ContentControl)window.FindName("PopupContent");
            content.Content.Should().BeSameAs(popup);
            var overlay = (Grid)content.Parent;
            popup.IsVisible = false;
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.DataBind);
            overlay.Visibility.Should().Be(Visibility.Collapsed);
            content.Content.Should().BeSameAs(popup);
            popup.IsVisible = true;
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.DataBind);
            overlay.Visibility.Should().Be(Visibility.Visible);
            ArrangeUserList(window);
            var transfer = Descendants(content).OfType<FlamePackageUC>().Single();
            transfer.IsImport.Should().Be(isImport);
            var pathBox = (TextBox)transfer.FindName("FilePathTextBox");
            var confirm = (Button)transfer.FindName("ConfirmButton");
            var errors = (ItemsControl)transfer.FindName("PathValidationMessages");
            confirm.Command.Should().BeSameAs(popup.ConfirmCommand);

            pathBox.SetCurrentValue(TextBox.TextProperty, "profile.txt");
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.DataBind);
            ArrangeUserList(window);
            confirm.IsEnabled.Should().BeFalse();
            Validation.GetHasError(pathBox).Should().BeTrue();
            Validation.GetErrorTemplate(pathBox).Should().BeSameAs(transfer.Resources["PathValidationErrorTemplate"]);
            Validation.GetHasError(content).Should().BeFalse();
            Validation.GetHasError(content.Parent).Should().BeFalse();
            Validation.GetHasError(window).Should().BeFalse();
            errors.Visibility.Should().Be(Visibility.Visible);
            var errorText = Descendants(errors).OfType<TextBlock>()
                .Single(text => text.Text == "The filename must end in '.flamepkg'");
            ((SolidColorBrush)errorText.Foreground).Color.Should().Be(Color.FromRgb(255, 128, 128));

            var chooserContent = (FrameworkElement)window.Content;
            var popupBounds = transfer.TransformToAncestor(chooserContent).TransformBounds(new Rect(transfer.RenderSize));
            new Rect(chooserContent.RenderSize).Contains(popupBounds).Should().BeTrue(
                "the whole popup should fit within the chooser's margins when the path error is visible");

            const string path = "profile.flamepkg";
            pathBox.SetCurrentValue(TextBox.TextProperty, path);
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.DataBind);
            popup.MyPath.Should().Be(path);
            confirm.IsEnabled.Should().BeTrue();
            Validation.GetHasError(pathBox).Should().BeFalse();
            errors.Visibility.Should().Be(Visibility.Collapsed);

            if (success is bool result)
            {
                if (isImport)
                {
                    imports.Setup(service => service.TryReadFlameAsync(path)).ReturnsAsync(profile);
                    imports.Setup(service => service.TryImportUserAsync(profile)).ReturnsAsync(result);
                    if (result) builder.Setup(service => service.BuildCounted(profile)).ReturnsAsync(user);
                }
                else exports.Setup(service => service.TryExportFlame(user.Id, path)).ReturnsAsync(result);

                ((IAsyncRelayCommand)confirm.Command).ExecuteAsync(confirm.CommandParameter).GetAwaiter().GetResult();
            }
            else popup.CloseCommand.Execute(null);

            window.Dispatcher.Invoke(() => { }, DispatcherPriority.DataBind);
            shown.Should().BeEmpty();
            imports.VerifyAll();
            exports.VerifyAll();
            builder.VerifyAll();
            dialogs.VerifyNoOtherCalls();

            var pendingToast = window.ToastController.PendingToast;
            if (success != true)
            {
                pendingToast.Should().BeNull();
                vm.CurrentPopup.Should().BeSameAs(success is false ? popup : null);
                if (isImport) vm.Users.Should().BeEmpty();
                return;
            }

            vm.CurrentPopup.Should().BeNull();
            pendingToast.Should().NotBeNull();
            pendingToast!.Priority.Should().Be(DispatcherPriority.Loaded);
            pendingToast.Priority = DispatcherPriority.DataBind;
            pendingToast.Wait(TimeSpan.FromSeconds(1)).Should().Be(DispatcherOperationStatus.Completed);
            pendingToast.Task.GetAwaiter().GetResult();

            var toast = shown.Should().ContainSingle().Subject;
            toast.Message.Should().Be(isImport
                ? "Successfully imported user Profile!"
                : "Successfully exported Profile's whole collection to a .flamePKG file!");
            toast.Severity.Should().Be(ToastSeverity.Success);
            toast.Duration.Should().Be(TimeSpan.FromSeconds(3));
        }
        finally { window.Close(); }

        closed.Should().ContainSingle().Which.Should().Be(shown.Single().Id);
    });

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public Task QuietImport_ReportsSuccessAndAllowsManualRetry(bool succeedsImmediately, bool onLoad) => host.Run(() =>
    {
        Application.Current.Resources["NavTextBrush"] = Brushes.White;
        const string path = "profile.flamePKG";
        var imports = new Mock<IImportService>(MockBehavior.Strict);
        var builder = new Mock<IUserVMBuilder>(MockBehavior.Strict);
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        var profile = new UserEntity { Id = 7, Name = "Profile" };
        var user = new UserVM(profile, default);
        var vm = new UserSelectVM(null!, builder.Object, null!, null!, null!, NullLogger<UserSelectVM>.Instance,
            dialogs.Object, Helpers.GetSafetyNet(dialogs.Object), null!,
            new FlameImportVMF(imports.Object, builder.Object, NullLogger<FlameImportVM>.Instance,
                dialogs.Object, Mock.Of<ILastSessionService>()));
        var shown = new List<ToastOptions>();
        var window = new UserSelectWindow((_, options) => shown.Add(options), _ => true)
            { VM = vm, DataContext = vm };
        bool? visibleDuringQuietImport = null;
        PopupVMBase? importPopup = null;

        try
        {
            imports.Setup(service => service.TryReadFlameAsync(path)).ReturnsAsync(() =>
            {
                if (importPopup is null)
                {
                    importPopup = vm.CurrentPopup;
                    visibleDuringQuietImport = importPopup?.IsVisible;
                }

                return profile;
            });
            imports.SetupSequence(service => service.TryImportUserAsync(profile))
                .ReturnsAsync(succeedsImmediately).ReturnsAsync(true);
            builder.Setup(service => service.BuildCounted(profile)).ReturnsAsync(user);

            ArrangeUserList(window);
            if (onLoad)
                window.ImportOnLoaded(path);
            window.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            if (!onLoad)
                window.TryImportPackageAsync(path).GetAwaiter().GetResult().Should().BeTrue();

            window.IsEnabled.Should().BeTrue();
            visibleDuringQuietImport.Should().BeFalse();
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.DataBind);
            var overlay = (Grid)window.FindName("PopupOverlay");
            if (!succeedsImmediately)
            {
                vm.Users.Should().BeEmpty();
                window.ToastController.PendingToast.Should().BeNull();
                var popup = vm.CurrentPopup.Should().BeOfType<FlameImportVM>().Subject;
                popup.Should().BeSameAs(importPopup);
                popup.IsVisible.Should().BeTrue();
                overlay.Visibility.Should().Be(Visibility.Visible);
                popup.MyPath.Should().Be(path);
                window.Dispatcher.Invoke(() => { }, DispatcherPriority.DataBind);
                popup.ConfirmCommand.ExecuteAsync(null).GetAwaiter().GetResult();
            }

            vm.Users.Should().ContainSingle().Which.Should().BeSameAs(user);
            vm.CurrentPopup.Should().BeNull();
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.DataBind);
            overlay.Visibility.Should().Be(Visibility.Collapsed);

            var pendingToast = window.ToastController.PendingToast;
            pendingToast.Should().NotBeNull();
            pendingToast!.Priority = DispatcherPriority.DataBind;
            pendingToast.Wait(TimeSpan.FromSeconds(1)).Should().Be(DispatcherOperationStatus.Completed);
            pendingToast.Task.GetAwaiter().GetResult();
            shown.Should().ContainSingle().Which.Message.Should().Be("Successfully imported user Profile!");
            imports.Verify(service => service.TryImportUserAsync(profile),
                Times.Exactly(succeedsImmediately ? 1 : 2));
            imports.VerifyAll();
            builder.VerifyAll();
            dialogs.VerifyNoOtherCalls();
        }
        finally { window.Close(); }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task ForwardedPackage_ReusesIdleImportPopupAndKeepsName(bool succeeds) => host.Run(() =>
    {
        Application.Current.Resources["NavTextBrush"] = Brushes.White;
        const string oldPath = "previous.flamePKG";
        const string newPath = "forwarded.flamePKG";
        const string name = "My imported profile";
        var imports = new Mock<IImportService>(MockBehavior.Strict);
        var builder = new Mock<IUserVMBuilder>(MockBehavior.Strict);
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        var profile = new UserEntity { Id = 7, Name = "Name from package" };
        var vm = new UserSelectVM(null!, builder.Object, null!, null!, null!, NullLogger<UserSelectVM>.Instance,
            dialogs.Object, Helpers.GetSafetyNet(dialogs.Object), null!,
            new FlameImportVMF(imports.Object, builder.Object, NullLogger<FlameImportVM>.Instance,
                dialogs.Object, Mock.Of<ILastSessionService>()));
        var window = new UserSelectWindow((_, _) => { }, _ => true) { VM = vm, DataContext = vm };

        try
        {
            window.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            vm.ImportUserCommand.ExecuteAsync(null).GetAwaiter().GetResult();
            var popup = vm.CurrentPopup.Should().BeOfType<FlameImportVM>().Subject;
            popup.MyPath = oldPath;
            popup.ImportedUserName = name;

            imports.Setup(service => service.TryReadFlameAsync(oldPath)).ReturnsAsync(() =>
            {
                window.TryImportPackageAsync(newPath).GetAwaiter().GetResult().Should().BeFalse();
                popup.MyPath.Should().Be(oldPath);
                return null;
            });
            popup.ConfirmCommand.ExecuteAsync(null).GetAwaiter().GetResult();

            imports.Setup(service => service.TryReadFlameAsync(newPath)).ReturnsAsync(profile);
            imports.Setup(service => service.TryImportUserAsync(profile)).ReturnsAsync(() =>
            {
                vm.CurrentPopup.Should().BeSameAs(popup);
                profile.Name.Should().Be(name);
                return succeeds;
            });
            if (succeeds)
                builder.Setup(service => service.BuildCounted(profile)).ReturnsAsync(() => new UserVM(profile, default));

            window.TryImportPackageAsync(newPath).GetAwaiter().GetResult().Should().BeTrue();

            popup.MyPath.Should().Be(newPath);
            popup.ImportedUserName.Should().Be(name);
            window.IsEnabled.Should().BeTrue();
            if (succeeds)
            {
                vm.CurrentPopup.Should().BeNull();
                vm.Users.Should().ContainSingle().Which.Name.Should().Be(name);
                window.ToastController.PendingToast.Should().NotBeNull();
            }
            else
            {
                vm.CurrentPopup.Should().BeSameAs(popup);
                popup.IsVisible.Should().BeTrue();
                vm.Users.Should().BeEmpty();
                window.ToastController.PendingToast.Should().BeNull();
            }

            imports.VerifyAll();
            builder.VerifyAll();
            dialogs.VerifyNoOtherCalls();
        }
        finally { window.Close(); }
    });

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public Task ManualTransfer_BlocksNormalCloseAndAllowsFatalShutdown(bool isImport, bool fatalShutdown) => host.Run(() =>
    {
        Application.Current.Resources["NavTextBrush"] = Brushes.White;
        const string path = @"C:\Transfers\Profile.flamePKG";
        var reading = new TaskCompletionSource<UserEntity?>();
        var writing = new TaskCompletionSource<bool>();
        var imports = new Mock<IImportService>(MockBehavior.Strict);
        var exports = new Mock<IExportService>(MockBehavior.Strict);
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        var session = Mock.Of<ILastSessionService>();
        var vm = new UserSelectVM(null!, null!, null!, null!, null!, NullLogger<UserSelectVM>.Instance,
            dialogs.Object, Helpers.GetSafetyNet(dialogs.Object), new FlameExportVMF(exports.Object, session),
            new FlameImportVMF(imports.Object, null!, NullLogger<FlameImportVM>.Instance, dialogs.Object, session));
        var window = new UserSelectWindow { VM = vm, DataContext = vm };
        bool closed = false;
        window.Closed += (_, _) => closed = true;

        try
        {
            if (isImport)
            {
                imports.Setup(service => service.TryReadFlameAsync(path))
                    .Callback(window.Close).Returns(reading.Task);
                vm.ImportUserCommand.ExecuteAsync(null).GetAwaiter().GetResult();
            }
            else
            {
                exports.Setup(service => service.TryExportFlame(7, path))
                    .Callback(window.Close).Returns(writing.Task);
                vm.ExportUserCommand.ExecuteAsync(new UserVM(new UserEntity { Id = 7, Name = "Profile" }, default))
                    .GetAwaiter().GetResult();
            }

            var popup = (FlamePackageVMBase)vm.CurrentPopup!;
            popup.MyPath = path;
            ArrangeUserList(window);
            var view = Descendants((DependencyObject)window.Content).OfType<FlamePackageUC>().Single();
            var cancel = Descendants(view).OfType<Button>().Single(button => button.Command == popup.CloseCommand);
            var pending = popup.ConfirmCommand.ExecuteAsync(null);
            closed.Should().BeFalse("the transfer is already active when it calls the service");
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.DataBind);
            popup.ConfirmCommand.IsRunning.Should().BeTrue();
            cancel.IsEnabled.Should().BeFalse();
            popup.ConfirmCommand.CanExecute(null).Should().BeFalse();
            window.TryImportPackageAsync(@"C:\Transfers\Other.flamePKG").GetAwaiter().GetResult().Should().BeFalse();
            vm.CurrentPopup.Should().BeSameAs(popup);
            popup.MyPath.Should().Be(path);

            App.IsFatalShutdownStarted = fatalShutdown;
            window.Close();
            closed.Should().Be(fatalShutdown);

            if (isImport) reading.SetResult(null);
            else writing.SetResult(false);
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            pending.IsCompletedSuccessfully.Should().BeTrue();
            vm.CurrentPopup.Should().BeSameAs(popup);
            cancel.IsEnabled.Should().BeTrue();
            popup.ConfirmCommand.CanExecute(null).Should().BeTrue();
            if (!fatalShutdown)
            {
                window.Close();
                closed.Should().BeTrue();
            }
            imports.VerifyAll();
            exports.VerifyAll();
            dialogs.VerifyNoOtherCalls();
        }
        finally
        {
            App.IsFatalShutdownStarted = false;
            reading.TrySetResult(null);
            writing.TrySetResult(false);
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            if (!closed) window.Close();
        }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task ForwardedPackage_DoesNotDisplaceRenameOrIdleExport(bool renaming) => host.Run(() =>
    {
        var vm = CreateVM(Mock.Of<IUserRepo>(), Mock.Of<IUserOptionsService>(), Mock.Of<IDialogService>());
        var user = vm.Users[0];
        var window = new UserSelectWindow { VM = vm, DataContext = vm };
        try
        {
            if (renaming)
            {
                user.BeginRenameCommand.Execute(null);
                user.TempName = "Unsaved name";
            }
            else
                vm.CurrentPopup = new FlameExportVM(null!, () => vm.CurrentPopup = null, user, @"C:\Export.flamePKG");

            var previous = vm.CurrentPopup;
            window.TryImportPackageAsync(@"C:\Other.flamePKG").GetAwaiter().GetResult().Should().BeFalse();

            vm.CurrentPopup.Should().BeSameAs(previous);
            user.IsRenaming.Should().Be(renaming);
            if (renaming) user.TempName.Should().Be("Unsaved name");
            window.IsEnabled.Should().BeTrue();
        }
        finally { window.Close(); }
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task QuietImport_BlocksNormalCloseAndAllowsFatalShutdown(bool fatalShutdown) => host.Run(() =>
    {
        const string path = @"C:\Transfers\First profile.flamePKG";
        const string second = @"C:\Transfers\Second profile.flamePKG";
        var reading = new TaskCompletionSource<UserEntity?>();
        var imports = new Mock<IImportService>(MockBehavior.Strict);
        imports.Setup(service => service.TryReadFlameAsync(path)).Returns(reading.Task);
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        var vm = new UserSelectVM(null!, null!, null!, null!, null!, NullLogger<UserSelectVM>.Instance,
            dialogs.Object, Helpers.GetSafetyNet(dialogs.Object), null!,
            new FlameImportVMF(imports.Object, null!, NullLogger<FlameImportVM>.Instance,
                dialogs.Object, Mock.Of<ILastSessionService>()));
        var window = new UserSelectWindow { VM = vm, DataContext = vm };
        var service = new WindowService(null!, null!, null!, null!, null!, null!, null!,
            Helpers.GetSafetyNet(), NullLogger<WindowService>.Instance);
        service.WireEvents(vm, window);
        bool closed = false;
        window.Closed += (_, _) => closed = true;

        try
        {
            var pending = window.TryImportPackageAsync(path);
            window.IsEnabled.Should().BeFalse();
            var popup = vm.CurrentPopup.Should().BeOfType<FlameImportVM>().Subject;
            popup.IsTransferring.Should().BeTrue();
            window.TryImportPackageAsync(second).GetAwaiter().GetResult().Should().BeFalse();
            popup.MyPath.Should().Be(path);
            App.IsFatalShutdownStarted = fatalShutdown;
            window.Close();
            closed.Should().Be(fatalShutdown);

            reading.SetResult(null);
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            pending.IsCompletedSuccessfully.Should().BeTrue();
            pending.GetAwaiter().GetResult().Should().BeTrue();
            popup.IsTransferring.Should().BeFalse();
            popup.IsVisible.Should().BeTrue();
            window.IsEnabled.Should().BeTrue();
            vm.Users.Should().BeEmpty();
            if (!fatalShutdown)
            {
                window.Close();
                closed.Should().BeTrue();
            }

            imports.Verify(service => service.TryReadFlameAsync(path), Times.Once);
            imports.VerifyNoOtherCalls();
            dialogs.VerifyNoOtherCalls();
        }
        finally
        {
            App.IsFatalShutdownStarted = false;
            reading.TrySetResult(null);
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            if (!closed) window.Close();
        }
    });

    [Fact]
    public Task PopupToastController_DetachesWhenHostChangesOrUnloads() => host.Run(() =>
    {
        var first = CreateVM(Mock.Of<IUserRepo>(), Mock.Of<IUserOptionsService>(), Mock.Of<IDialogService>());
        var second = CreateVM(Mock.Of<IUserRepo>(), Mock.Of<IUserOptionsService>(), Mock.Of<IDialogService>());
        var element = new Grid { DataContext = first };
        var controller = new FlashMemo.Helpers.PopupToastController(element, (_, _) => { }, _ => true);
        string path = Path.Combine(Path.GetTempPath(), "profile.flamepkg");
        var firstPopup = new FlameExportVM(null!, () => first.CurrentPopup = null, first.Users[0], path);
        first.CurrentPopup = firstPopup;
        element.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));

        try
        {
            element.DataContext = second;
            firstPopup.CloseCommand.Execute("Old host");
            controller.PendingToast.Should().BeNull();

            var secondPopup = new FlameExportVM(null!, () => second.CurrentPopup = null, second.Users[0], path);
            second.CurrentPopup = secondPopup;
            secondPopup.CloseCommand.Execute("Current host");
            controller.PendingToast.Should().NotBeNull();

            var unloadingPopup = new FlameExportVM(null!, () => second.CurrentPopup = null, second.Users[0], path);
            second.CurrentPopup = unloadingPopup;
            element.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
            controller.PendingToast.Should().BeNull();
            unloadingPopup.CloseCommand.Execute("Unloaded host");
            controller.PendingToast.Should().BeNull();
        }
        finally { element.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent)); }
    });

    [Fact]
    public Task CreateButtonAndEnter_UseTheViewModelCommandAndItsValidation() => host.Run(() =>
    {
        var repo = new Mock<IUserRepo>(MockBehavior.Strict);
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        dialogs.Setup(service => service.ShowInfo("A user with this name already exists, try picking another one.",
            "Name conflict", DialogButtons.OK)).Returns(DialogResult.OK);
        var vm = CreateVM(repo.Object, Mock.Of<IUserOptionsService>(), dialogs.Object);
        var window = new UserSelectWindow { VM = vm, DataContext = vm };

        try
        {
            ArrangeUserList(window);
            var input = (TextBox)window.FindName("NewUserNameBox");
            var button = (Button)window.FindName("CreateButton");
            button.Command.Should().BeSameAs(vm.CreateUserCommand);
            button.CommandParameter.Should().BeNull();
            button.IsEnabled.Should().BeFalse();
            PressKey(input, Key.Enter).Handled.Should().BeTrue();
            dialogs.VerifyNoOtherCalls();

            input.SetCurrentValue(TextBox.TextProperty, vm.Users[0].Name);
            button.IsEnabled.Should().BeTrue();
            PressKey(input, Key.Enter).Handled.Should().BeTrue();

            vm.NewUsernameField.Should().Be(vm.Users[0].Name);
            vm.Users.Should().HaveCount(2);
            dialogs.VerifyAll();
            repo.VerifyNoOtherCalls();
        }
        finally { window.Close(); }
    });

    [Theory]
    [InlineData(DialogResult.Yes)]
    [InlineData(DialogResult.No)]
    public Task DeleteOnSelectedProfile_UsesTheExistingConfirmation(DialogResult answer) => host.Run(() =>
    {
        var repo = new Mock<IUserRepo>(MockBehavior.Strict);
        repo.Setup(service => service.Remove(2)).Returns(Task.CompletedTask);
        var options = new Mock<IUserOptionsService>(MockBehavior.Strict);
        options.Setup(service => service.GetFromUser(1)).ReturnsAsync(UserOptions.CreateDefault());
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        dialogs.Setup(service => service.ShowWarning(It.Is<string>(message => message.Contains("'Spare Test'")),
            "Delete user?", DialogButtons.YesNo)).Returns(answer);
        var vm = CreateVM(repo.Object, options.Object, dialogs.Object);
        var window = new UserSelectWindow { VM = vm, DataContext = vm };

        try
        {
            var list = ArrangeUserList(window);
            var selected = vm.Users[1];
            list.SelectedItem = selected;
            var row = (ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(selected);

            PressKey(row, Key.Delete).Handled.Should().BeTrue();

            bool confirmed = answer == DialogResult.Yes;
            dialogs.VerifyAll();
            repo.Verify(service => service.Remove(2), confirmed ? Times.Once() : Times.Never());
            repo.VerifyNoOtherCalls();
            vm.Users.Select(user => user.Id).Should().Equal(confirmed ? new long[] { 1 } : [1, 2]);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task DeleteInRenameBox_DoesNotRemoveTheSelectedProfile() => host.Run(() =>
    {
        var repo = new Mock<IUserRepo>(MockBehavior.Strict);
        var options = new Mock<IUserOptionsService>(MockBehavior.Strict);
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        var vm = CreateVM(repo.Object, options.Object, dialogs.Object);
        var window = new UserSelectWindow { VM = vm, DataContext = vm };

        try
        {
            var other = vm.Users[0];
            other.BeginRenameCommand.Execute(null);
            var list = ArrangeUserList(window);
            list.SelectedItem = vm.Users[1];
            var row = (ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(other);
            var renameBox = FindRenameBox(row);

            PressKey(renameBox, Key.Delete);

            other.IsRenaming.Should().BeTrue();
            vm.Users.Should().HaveCount(2);
            options.VerifyNoOtherCalls();
            dialogs.VerifyNoOtherCalls();
            repo.VerifyNoOtherCalls();
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task UserList_ShowsPromptOnlyWhileEmpty() => host.Run(() =>
    {
        var vm = CreateVM(Mock.Of<IUserRepo>(), Mock.Of<IUserOptionsService>(), Mock.Of<IDialogService>());
        var user = vm.Users[0];
        vm.Users.Clear();
        var window = new UserSelectWindow { VM = vm, DataContext = vm };

        try
        {
            ArrangeUserList(window);
            var message = (TextBlock)window.FindName("EmptyUserMessage");
            message.Text.Should().Be("No users yet. Create one!");
            message.Visibility.Should().Be(Visibility.Visible);

            vm.Users.Add(user);
            message.Visibility.Should().Be(Visibility.Collapsed);

            vm.Users.Remove(user);
            message.Visibility.Should().Be(Visibility.Visible);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task UserList_KeepsTransparentBackgroundWhenDisabled() => host.Run(() =>
    {
        Application.Current.Resources["NavTextBrush"] = Brushes.White;
        var window = new UserSelectWindow((_, _) => { }, _ => true);

        try
        {
            var list = ArrangeUserList(window);
            ((UIElement)window.Content).IsEnabled = false;

            list.IsEnabled.Should().BeFalse();
            var border = (Border)VisualTreeHelper.GetChild(list, 0);
            border.Background.Should().BeOfType<SolidColorBrush>().Which.Color.Should().Be(Colors.Transparent);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task UserList_MouseWheelScrollsTheProfilesSmoothly() => host.Run(() =>
    {
        var vm = CreateVM(Mock.Of<IUserRepo>(), Mock.Of<IUserOptionsService>(), Mock.Of<IDialogService>());
        for (int id = 3; id <= 24; id++)
            vm.Users.Add(new UserVM(new UserEntity { Id = id, Name = $"Profile {id}" }, default));

        var window = new UserSelectWindow { VM = vm, DataContext = vm };
        try
        {
            var list = ArrangeUserList(window);
            var viewer = Descendants(list).OfType<SmoothScrollViewer>().Single();
            var row = (ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(0);
            var offsets = new List<double>();
            viewer.ScrollChanged += (_, e) =>
            {
                if (e.VerticalChange != 0)
                    offsets.Add(e.VerticalOffset);
            };

            row.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120)
            {
                RoutedEvent = Mouse.MouseWheelEvent
            });
            WpfTestHost.WaitForScrollAnimation();

            offsets.Count.Should().BeGreaterThan(1);
            viewer.VerticalOffset.Should().BeGreaterThan(0);
        }
        finally { window.Close(); }
    });

    private static UserSelectVM CreateVM(IUserRepo repo, IUserOptionsService options, IDialogService dialogs)
        => new(repo, null!, null!, Mock.Of<ILastSessionService>(), options,
            NullLogger<UserSelectVM>.Instance, dialogs, Helpers.GetSafetyNet(dialogs),
            exportVMF: null!, importVMF: null!, currentUserId: 1)
        {
            Users =
            [
                new UserVM(new UserEntity { Id = 1, Name = "Release Test" }, default),
                new UserVM(new UserEntity { Id = 2, Name = "Spare Test" }, default)
            ]
        };

    private static ListBox ArrangeUserList(UserSelectWindow window)
    {
        var content = (FrameworkElement)window.Content;
        double frameWidth = 2 * SystemParameters.FixedFrameVerticalBorderWidth;
        double frameHeight = SystemParameters.WindowCaptionHeight + 2 * SystemParameters.FixedFrameHorizontalBorderHeight;
        var clientSize = new Size(window.Width - frameWidth, window.Height - frameHeight);
        content.Measure(clientSize);
        content.Arrange(new Rect(clientSize));
        content.UpdateLayout();
        return (ListBox)window.FindName("UsersList");
    }

    private static KeyEventArgs PressKey(UIElement target, Key pressed)
    {
        using var source = new HwndSource(new HwndSourceParameters("FlashMemo profile shortcut test")
        {
            Width = 1, Height = 1, WindowStyle = unchecked((int)0x80000000)
        });
        var key = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, pressed)
        {
            RoutedEvent = Keyboard.KeyDownEvent
        };
        target.RaiseEvent(key);
        return key;
    }

    private static TextBox FindRenameBox(DependencyObject row)
        => Descendants(row).OfType<TextBox>().FirstOrDefault()
            ?? throw new InvalidOperationException("The profile row has no rename box.");

    private static Button FindButton(DependencyObject root, string name)
        => Descendants(root).OfType<Button>().Single(button => AutomationProperties.GetName(button) == name);

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        var pending = new Queue<DependencyObject>();
        pending.Enqueue(root);
        while (pending.TryDequeue(out var element))
        {
            yield return element;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
                pending.Enqueue(VisualTreeHelper.GetChild(element, i));
        }
    }
}