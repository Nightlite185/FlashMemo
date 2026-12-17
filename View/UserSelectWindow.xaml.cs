using FlashMemo.ViewModel.Windows;
using FlashMemo.ViewModel.Wrappers;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace FlashMemo.View
{
    public partial class UserSelectWindow: Window, IViewFor<UserSelectVM>
    {
        public UserSelectVM VM { get; set; } = null!;
        public UserSelectWindow()
        {
            InitializeComponent();
            CreateButton.IsEnabled = false;
        }

        private async void User_DoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (sender is not ListBoxItem item ||
                item.DataContext is not UserVM user ||
                user.IsRenaming) return;

            await VM.LoginCommand.ExecuteAsync(user);
        }

        private async void RenameBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (sender is TextBox tb &&
                tb.DataContext is UserVM user)
            {
                if (e.Key == Key.Escape)
                {
                    user.CancelRenameCommand.Execute(null);
                    e.Handled = true;
                    return;
                }

                if (e.Key != Key.Enter)
                    return;

                if (string.IsNullOrWhiteSpace(user.TempName) || user.TempName == user.Name)
                {
                    user.CancelRenameCommand.Execute(null);
                }

                else if (!IsNameConflicting(user.TempName))
                {
                    await VM.RenameUserCommand.ExecuteAsync(user);
                }

                e.Handled = true;
            }
        }

        private void RenameBox_LostFocus(object sender, RoutedEventArgs e)
        {
            if (sender is TextBox tb &&
                tb.DataContext is UserVM user)
            {
                Keyboard.ClearFocus();
                user.CancelRenameCommand.Execute(null);
            }
        }

        private void ClearFocus(object sender, MouseButtonEventArgs e)
        {
            if (VM?.CurrentPopup is null)
                Keyboard.ClearFocus();
        }

        private void RenameBox_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (sender is not TextBox tb || !tb.IsVisible)
                return;

            tb.Dispatcher.BeginInvoke(() =>
            {
                tb.Focus();
                Keyboard.Focus(tb);
                tb.SelectAll();
            });
        }

        private async void CreateButton_Click(object sender, RoutedEventArgs e)
        {
            string name = VM.NewUsernameField;

            if (IsNameConflicting(name))
                return;

            Keyboard.ClearFocus();
            await VM.CreateUserCommand.ExecuteAsync(name);
        }

        private void NewUserNameBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
                CreateButton_Click(sender, new());

            else if (e.Key == Key.Escape)
                Keyboard.ClearFocus();
        }

        private bool IsNameConflicting(string name)
        {
            if (!VM.IsNameAvailable(name))
            {
                MessageBox.Show("A user with this name already exists, try picking another one.",
                "Name conflict",
                MessageBoxButton.OK,
                MessageBoxImage.Information);

                return true;
            }

            return false;
        }

        private void NewUserNameBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            CreateButton.IsEnabled = !string
                .IsNullOrWhiteSpace(NewUserNameBox.Text);
        }

        private async void UserList_KeyDown(object sender, KeyEventArgs e)
        {
            if (UsersList.SelectedItem is not UserVM user
            || user.IsRenaming) return;

            int idx = UsersList.SelectedIndex;

            switch (e.Key)
            {
                case Key.Up:
                    UsersList.SelectedIndex = (idx == 0)
                        ? idx
                        : idx--;
                    break;

                case Key.Down:
                    UsersList.SelectedIndex = (idx == UsersList.Items.Count-1)
                        ? idx
                        : idx++;
                    break;

                case Key.Enter when e.OriginalSource is ListBox or ListBoxItem:
                    await VM.LoginCommand.ExecuteAsync(user);
                    break;

                case Key.F2:
                    user.BeginRenameCommand.Execute(null);
                    break;

                case Key.Delete when e.KeyboardDevice.Modifiers == ModifierKeys.None &&
                                     e.OriginalSource is ListBox or ListBoxItem:
                    e.Handled = true;
                    if (!e.IsRepeat && VM.RemoveUserCommand.CanExecute(user))
                        await VM.RemoveUserCommand.ExecuteAsync(user);
                    break;
            };
        }
    }
}