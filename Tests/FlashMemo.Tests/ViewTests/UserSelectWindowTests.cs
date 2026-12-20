using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using FlashMemo.Model.Persistence;
using FlashMemo.Repositories;
using FlashMemo.Services;
using FlashMemo.View;
using FlashMemo.ViewModel.Windows;
using FlashMemo.ViewModel.Wrappers;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace FlashMemo.Tests.ViewTests;

[Collection("WPF")]
public class UserSelectWindowTests(WpfTestHost host)
{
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
        content.Measure(new Size(700, 450));
        content.Arrange(new Rect(0, 0, 700, 450));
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
    {
        var pending = new Queue<DependencyObject>();
        pending.Enqueue(row);
        while (pending.TryDequeue(out var element))
        {
            if (element is TextBox renameBox)
                return renameBox;

            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
                pending.Enqueue(VisualTreeHelper.GetChild(element, i));
        }

        throw new InvalidOperationException("The profile row has no rename box.");
    }
}