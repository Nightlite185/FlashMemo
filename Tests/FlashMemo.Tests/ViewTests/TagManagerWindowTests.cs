using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.Input;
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
            var add = FindButton(content, "Add");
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

            input.SetCurrentValue(TextBox.TextProperty, "Science");
            add.IsEnabled.Should().BeTrue();
            RunAsyncCommand(add.Command);
            input.Text.Should().BeEmpty();
            add.IsEnabled.Should().BeFalse();
            input.SetCurrentValue(TextBox.TextProperty, "science");
            RunAsyncCommand(add.Command);
            vm.Tags.Should().ContainSingle();
            Layout(content, size);
            emptyMessage.Visibility.Should().Be(Visibility.Collapsed);

            var tagList = (ItemsControl)window.FindName("TagList");
            FindButton(tagList, "Rename").Command.Execute(null);
            var renameBox = Descendants(tagList).OfType<TextBox>().Single();
            renameBox.SetCurrentValue(TextBox.TextProperty, "Physics");
            var save = FindButton(tagList, "Save");
            RunAsyncCommand(save.Command, save.CommandParameter);
            repo.GetFromUser(user.Id).GetAwaiter().GetResult().Should().ContainSingle().Which.Name.Should().Be("Physics");

            var checkBox = Descendants(tagList).OfType<CheckBox>().Single();
            checkBox.SetCurrentValue(ToggleButton.IsCheckedProperty, true);
            RunAsyncCommand(remove.Command);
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

    private static Button FindButton(DependencyObject root, string caption)
        => Descendants(root).OfType<Button>().Single(button => Equals(button.Content, caption));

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