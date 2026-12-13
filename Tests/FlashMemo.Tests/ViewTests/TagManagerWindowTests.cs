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
using FlashMemo.Tests.Fakes.Model;
using FlashMemo.View;
using FlashMemo.ViewModel.Bases;
using FlashMemo.ViewModel.Factories;
using FlashMemo.ViewModel.Windows;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace FlashMemo.Tests.ViewTests;

[Collection("WPF")]
public class TagManagerWindowTests(WpfTestHost host)
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [InlineData(null)]
    public Task CleanupClose_WaitsForTheSavedTagCheckAndClosesForEveryResult(bool? expectedResult) => host.Run(() =>
    {
        const long userId = 7;
        var savedTag = new Tag(1) { UserId = userId, Name = "old,tag" };
        var lookup = new TaskCompletionSource<IReadOnlyCollection<Tag>>();
        var tags = new Mock<ITagRepo>(MockBehavior.Strict);
        tags.Setup(repo => repo.GetInvalidTags(userId)).Returns(lookup.Task);
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        if (expectedResult is null)
            dialogs.Setup(service => service.ShowError(It.Is<string>(message => message.Contains("recheck the saved tag names")),
                "Error", DialogButtons.RetryCancel)).Returns(DialogResult.Cancel);

        var net = Helpers.GetSafetyNet(dialogs.Object);
        var service = new WindowService(null!, null!, null!, null!, null!, null!, null!,
            net, NullLogger<WindowService>.Instance);
        var vm = new TagManagerVM(tags.Object, net, dialogs.Object, null!, NullLogger<TagManagerVM>.Instance,
            userId, cleanupMode: true);
        var window = new TagManagerWindow();
        service.WireEvents(vm, window);
        bool closed = false;
        bool? cleanupConfirmedOnClose = null;
        window.Closed += (_, _) =>
        {
            closed = true;
            cleanupConfirmedOnClose = vm.CleanupConfirmed;
        };

        try
        {
            window.Close();
            closed.Should().BeFalse();
            vm.CleanupConfirmed.Should().BeNull();

            if (expectedResult is null)
                lookup.SetException(new IOException("Saved tags could not be read"));
            else
                lookup.SetResult(expectedResult.Value ? [] : [savedTag]);
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);

            closed.Should().BeTrue();
            cleanupConfirmedOnClose.Should().Be(expectedResult);
            tags.Verify(repo => repo.GetInvalidTags(userId), Times.Once);
            dialogs.VerifyAll();
            dialogs.Invocations.Should().HaveCount(expectedResult is null ? 1 : 0);
        }
        finally
        {
            if (!closed)
            {
                lookup.TrySetResult([]);
                window.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
            }
        }
    });

    [Fact]
    public Task MainMenu_UsesTheSignedInUsersCommands() => host.Run(() =>
    {
        var dialogs = Mock.Of<IDialogService>();
        var bus = new VMEventBus();
        var net = Helpers.GetSafetyNet(dialogs);
        var first = new MainVM(null!, null!, bus, 7, NullLogger<MainVM>.Instance, dialogs, net);
        var current = new MainVM(null!, null!, bus, 8, NullLogger<MainVM>.Instance, dialogs, net);
        var requests = new List<NavigationRequest>();
        current.NavRequested += request =>
        {
            requests.Add(request);
            return Task.CompletedTask;
        };

        var window = new MainWindow();
        try
        {
            window.ChangeDataCtx(first);
            var button = (Button)window.FindName("MoreActionsButton");
            var menu = button.ContextMenu;
            menu.PlacementTarget = button;
            Layout(menu, new Size(200, 100));
            var options = (MenuItem)menu.Items[0];
            var tags = (MenuItem)menu.Items[1];
            options.Command.Should().BeSameAs(first.ShowUserOptionsCommand);
            tags.Command.Should().BeSameAs(first.ShowTagManagerCommand);

            window.ChangeDataCtx(current);
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.DataBind);
            RunAsyncCommand(options.Command);
            RunAsyncCommand(tags.Command);

            requests.Should().Equal(new UserOptionsNavRequest(8), new TagManagerNavRequest(8));
        }
        finally
        {
            window.Close();
            first.OnClosed();
            current.OnClosed();
        }
    });

    [Fact]
    public Task WindowBindings_CanCreateRenameAndRemoveATag() => host.Run(() =>
    {
        using var dbFactory = new FakeDbFactory();
        var user = new TestsDbSeeder(dbFactory).SeedUser();
        var options = new UserOptionsService(dbFactory);
        options.Update(user.Id, user.Options with { ConfirmTagDeletion = false }).GetAwaiter().GetResult();
        var repo = new TagRepo(dbFactory);
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        var factory = new TagManagerVMF(repo, Helpers.GetSafetyNet(dialogs.Object),
            NullLogger<TagManagerVM>.Instance, options, dialogs.Object);
        var vm = factory.TryCreateAsync(user.Id).GetAwaiter().GetResult();
        var window = new TagManagerWindow { DataContext = vm };
        try
        {
            var content = (FrameworkElement)window.Content;
            var size = new Size(560, 440);
            Layout(content, size);
            var emptyMessage = (TextBlock)window.FindName("EmptyTagMessage");
            emptyMessage.Visibility.Should().Be(Visibility.Visible);
            var input = (TextBox)window.FindName("NewTagNameBox");
            var add = FindButton(content, "Add tag");
            var remove = FindButton(content, "Remove selected");

            input.Background.Should().BeSameAs(Application.Current.Resources["NavBgBrush"]);
            ((SolidColorBrush)input.Foreground).Color.Should().Be(Colors.White);
            ((SolidColorBrush)input.CaretBrush).Color.Should().Be(Colors.White);
            add.IsEnabled.Should().BeFalse();
            input.SetCurrentValue(TextBox.TextProperty, "  ");
            add.IsEnabled.Should().BeFalse();
            RunAsyncCommand(add.Command);
            RunAsyncCommand(remove.Command);
            vm!.Tags.Should().BeEmpty();

            input.SetCurrentValue(TextBox.TextProperty, " Biology  class ");
            add.IsEnabled.Should().BeTrue();
            RunAsyncCommand(add.Command);
            input.Text.Should().BeEmpty();
            add.IsEnabled.Should().BeFalse();
            input.SetCurrentValue(TextBox.TextProperty, " biology  class ");
            RunAsyncCommand(add.Command);
            vm.Tags.Should().ContainSingle();
            input.Text.Should().Be(" biology  class ");
            var addError = (TextBlock)window.FindName("NewTagNameError");
            AssertDuplicateError(input, addError);
            add.IsEnabled.Should().BeTrue();

            input.SetCurrentValue(TextBox.TextProperty, "History");
            addError.Visibility.Should().Be(Visibility.Collapsed);
            RunAsyncCommand(add.Command);
            vm.Tags.Should().HaveCount(2);
            Layout(content, size);
            emptyMessage.Visibility.Should().Be(Visibility.Collapsed);

            var tagList = (ListBox)window.FindName("TagList");
            tagList.SelectionMode.Should().Be(SelectionMode.Extended);
            remove.CommandParameter.Should().BeSameAs(tagList.SelectedItems);
            var row = (ListBoxItem)tagList.ItemContainerGenerator.ContainerFromItem(vm.Tags[0]);
            FindButton(row, "Rename tag").Parent.Should().BeOfType<StackPanel>()
                .Which.Visibility.Should().Be(Visibility.Collapsed);

            using var source = new HwndSource(new HwndSourceParameters("FlashMemo Tag Manager keyboard test")
            {
                Width = 1, Height = 1, WindowStyle = unchecked((int)0x80000000)
            });

            Press(row, source, Key.F2).Handled.Should().BeTrue();
            var renameBox = Descendants(row).OfType<TextBox>().Single();
            var renameError = ((StackPanel)renameBox.Parent).Children.OfType<TextBlock>().Single();
            var save = FindButton(row, "Save");

            renameBox.SetCurrentValue(TextBox.TextProperty, " history ");
            RunAsyncCommand(save.Command, save.CommandParameter);
            renameBox.Text.Should().Be("history");
            vm.Tags[0].IsRenaming.Should().BeTrue();
            AssertDuplicateError(renameBox, renameError);
            repo.GetFromUser(user.Id).GetAwaiter().GetResult()
                .Select(tag => tag.Name).Should().BeEquivalentTo("Biology  class", "History");

            renameBox.SetCurrentValue(TextBox.TextProperty, "HISTORY");
            renameError.Visibility.Should().Be(Visibility.Collapsed);
            RunAsyncCommand(save.Command, save.CommandParameter);
            AssertDuplicateError(renameBox, renameError);

            Press(renameBox, source, Key.Delete).Handled.Should().BeFalse();
            Press(renameBox, source, Key.Escape).Handled.Should().BeTrue();
            vm.Tags[0].IsRenaming.Should().BeFalse();
            vm.Tags[0].Name.Should().Be("Biology  class");

            var menu = row.ContextMenu;
            menu.PlacementTarget = row;
            Layout(menu, new Size(160, 100));
            ((MenuItem)menu.Items[0]).Command.Execute(null);
            renameBox.SetCurrentValue(TextBox.TextProperty, " BIOLOGY  CLASS ");
            renameError.Visibility.Should().Be(Visibility.Collapsed);
            Press(renameBox, source, Key.Enter).Handled.Should().BeTrue();
            repo.GetFromUser(user.Id).GetAwaiter().GetResult()
                .Select(tag => tag.Name).Should().BeEquivalentTo("BIOLOGY  CLASS", "History");

            tagList.SelectAll();
            tagList.SelectedItems.Count.Should().Be(2);

            var otherRow = (ListBoxItem)tagList.ItemContainerGenerator.ContainerFromItem(vm.Tags[1]);
            var otherMenu = otherRow.ContextMenu;
            otherMenu.PlacementTarget = otherRow;
            Layout(otherMenu, new Size(160, 100));
            var delete = (MenuItem)otherMenu.Items[1];
            var hoverDelete = FindButton(otherRow, "Delete tag");
            hoverDelete.Command.Should().BeSameAs(delete.Command);
            hoverDelete.CommandParameter.Should().BeSameAs(delete.CommandParameter);
            RunAsyncCommand(delete.Command, delete.CommandParameter);
            vm.Tags.Should().ContainSingle().Which.Name.Should().Be("BIOLOGY  CLASS");

            Press(row, source, Key.Delete).Handled.Should().BeTrue();
            repo.GetFromUser(user.Id).GetAwaiter().GetResult().Should().BeEmpty();
            Layout(content, size);
            emptyMessage.Visibility.Should().Be(Visibility.Visible);
            dialogs.VerifyNoOtherCalls();
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public Task InvalidTagRows_ShowAWarningUntilRenamedOrDeleted() => host.Run(() =>
    {
        using var dbFactory = new FakeDbFactory();
        var user = new TestsDbSeeder(dbFactory).SeedUser();
        var options = new UserOptionsService(dbFactory);
        options.Update(user.Id, user.Options with { ConfirmTagDeletion = false }).GetAwaiter().GetResult();
        var renameTag = new Tag { UserId = user.Id, Name = "old,tag" };
        var deleteTag = new Tag { UserId = user.Id, Name = "another,tag" };
        using (var db = dbFactory.CreateDbContext())
        {
            db.Tags.AddRange(renameTag, deleteTag);
            db.SaveChanges();
        }

        var repo = new TagRepo(dbFactory);
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        var factory = new TagManagerVMF(repo, Helpers.GetSafetyNet(dialogs.Object),
            NullLogger<TagManagerVM>.Instance, options, dialogs.Object);
        var vm = factory.TryCreateAsync(user.Id).GetAwaiter().GetResult()!;
        var window = new TagManagerWindow { DataContext = vm };
        try
        {
            var content = (FrameworkElement)window.Content;
            var size = new Size(560, 440);
            Layout(content, size);

            var list = (ListBox)window.FindName("TagList");
            var toRename = vm.Tags.Single(tag => tag.Id == renameTag.Id);
            var row = (ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(toRename);
            var border = (Border)row.Template.FindName("RowBorder", row);
            ((SolidColorBrush)border.BorderBrush).Color.Should().Be(Color.FromRgb(255, 128, 128));
            border.ToolTip.Should().Be("Invalid tag name. Use ASCII characters without commas.");

            FindButton(row, "Rename tag").Command.Execute(null);
            var renameBox = Descendants(row).OfType<TextBox>().Single();
            renameBox.SetCurrentValue(TextBox.TextProperty, "Fixed tag");
            ((SolidColorBrush)border.BorderBrush).Color.Should().Be(Color.FromRgb(255, 128, 128));
            var save = FindButton(row, "Save");
            RunAsyncCommand(save.Command, save.CommandParameter);
            ((SolidColorBrush)border.BorderBrush).Color.Should().Be(Colors.Transparent);
            border.ToolTip.Should().Be("Fixed tag");

            var toDelete = vm.Tags.Single(tag => tag.Id == deleteTag.Id);
            var deleteRow = (ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(toDelete);
            var delete = FindButton(deleteRow, "Delete tag");
            RunAsyncCommand(delete.Command, delete.CommandParameter);
            list.Items.Cast<object>().Should().ContainSingle().Which.Should().BeSameAs(toRename);
            repo.GetInvalidTags(user.Id).GetAwaiter().GetResult().Should().BeEmpty();
            dialogs.VerifyNoOtherCalls();
        }
        finally
        {
            window.Close();
        }
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Login_WithDeclinedOrUnavailableCleanup_KeepsTheChooserAndDoesNotActivateTheUser(bool acceptCleanup)
        => host.Run(() =>
    {
        const long userId = 7;
        var savedTag = new Tag(1) { UserId = userId, Name = "old,tag" };
        var tags = new Mock<ITagRepo>(MockBehavior.Strict);
        tags.Setup(repo => repo.GetInvalidTags(userId)).ReturnsAsync([savedTag]);
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        dialogs.Setup(service => service.ShowInfo(It.Is<string>(message => message.Contains("has invalid tags")),
            "Info", DialogButtons.OKCancel)).Returns(acceptCleanup ? DialogResult.OK : DialogResult.Cancel);
        var net = Helpers.GetSafetyNet(dialogs.Object);

        var services = new Mock<IServiceProvider>(MockBehavior.Strict);
        var windows = new WindowService(services.Object, null!, null!, null!, null!, null!, null!,
            net, NullLogger<WindowService>.Instance);
        services.Setup(provider => provider.GetService(typeof(WindowService))).Returns(windows);
        if (acceptCleanup)
        {
            tags.Setup(repo => repo.GetFromUser(userId)).ThrowsAsync(new IOException("Tags could not be loaded"));
            dialogs.Setup(service => service.ShowError(It.Is<string>(message => message.Contains("initialize the tag manager view")),
                "Error", DialogButtons.RetryCancel)).Returns(DialogResult.Cancel);
            services.Setup(provider => provider.GetService(typeof(TagManagerVMF))).Returns(
                new TagManagerVMF(tags.Object, net, NullLogger<TagManagerVM>.Instance, null!, dialogs.Object));
        }

        var boot = new Mock<IMainWindowBootstrapper>(MockBehavior.Strict);
        boot.Setup(service => service.EnsureReadyForSwitch()).Returns(true);
        var session = new Mock<ILastSessionService>(MockBehavior.Strict);
        session.Setup(service => service.SaveStateAsync()).Returns(Task.CompletedTask);
        var cards = new Mock<ICardService>(MockBehavior.Strict);
        var login = new LoginService(null!, boot.Object, services.Object, cards.Object, session.Object,
            dialogs.Object, net, NullLogger<LoginService>.Instance, tags.Object, noteHasher: null!);
        var chooser = new UserSelectWindow();

        try
        {
            login.ChangeUser(userId).GetAwaiter().GetResult().Should().BeFalse();

            Application.Current.Windows.OfType<UserSelectWindow>().Should().ContainSingle().Which.Should().BeSameAs(chooser);
            session.Verify(service => service.SaveStateAsync(), Times.Once);
            session.VerifyNoOtherCalls();
            cards.VerifyNoOtherCalls();
            tags.Verify(repo => repo.GetInvalidTags(userId), Times.Once);
            tags.Verify(repo => repo.GetFromUser(userId), acceptCleanup ? Times.Once() : Times.Never());
            dialogs.VerifyAll();
            dialogs.Invocations.Should().HaveCount(acceptCleanup ? 2 : 1);
        }
        finally { chooser.Close(); }
    });

    private static KeyEventArgs Press(UIElement element, PresentationSource source, Key key)
    {
        var args = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent
        };
        element.RaiseEvent(args);
        return args;
    }

    private static void AssertDuplicateError(TextBox input, TextBlock message)
    {
        message.Visibility.Should().Be(Visibility.Visible);
        message.Text.Should().Be("A tag with this name already exists.");
        ((SolidColorBrush)input.BorderBrush).Color.Should().Be(Color.FromRgb(255, 128, 128));
    }

    private static void RunAsyncCommand(System.Windows.Input.ICommand command, object? parameter = null)
        => command.Should().BeAssignableTo<IAsyncRelayCommand>().Subject
            .ExecuteAsync(parameter).GetAwaiter().GetResult();

    private static void Layout(FrameworkElement element, Size size)
    {
        element.Measure(size);
        element.Arrange(new Rect(size));
        element.Dispatcher.Invoke(() => { }, DispatcherPriority.DataBind);
        element.UpdateLayout();
    }

    private static Button FindButton(DependencyObject root, string name)
        => Descendants(root).OfType<Button>().Single(button =>
            Equals(button.Content, name) || AutomationProperties.GetName(button) == name);

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var descendant in Descendants(child))
                yield return descendant;
        }
    }
}