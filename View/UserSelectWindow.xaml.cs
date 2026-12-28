using FlashMemo.Helpers;
using FlashMemo.ViewModel.Bases;
using FlashMemo.ViewModel.Popups;
using FlashMemo.ViewModel.Windows;
using FlashMemo.ViewModel.Wrappers;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Syncfusion.UI.Xaml.SfToastNotification;

namespace FlashMemo.View
{
    public partial class UserSelectWindow: Window, IViewFor<UserSelectVM>
    {
        public UserSelectVM VM { get; set; } = null!;
        internal PopupToastController ToastController { get; }

        public UserSelectWindow() : this(SfToastNotification.Show, SfToastNotification.Close) { }

        internal UserSelectWindow(Action<DependencyObject, ToastOptions> showToast, Func<string, bool> closeToast)
        {
            InitializeComponent();
            Closing += OnWindowClosing;
            ToastController = new(this, showToast, closeToast);
        }

        internal void ImportOnLoaded(string path)
        {
            Loaded += Import;

            async void Import(object sender, RoutedEventArgs e)
            {
                Loaded -= Import;
                await TryImportPackageAsync(path);
            }
        }

        internal async Task<bool> TryImportPackageAsync(string path)
        {
            if (!IsEnabled || VM.LoginCommand.IsRunning ||
                VM.CreateUserCommand.IsRunning || VM.RemoveUserCommand.IsRunning ||
                VM.RenameUserCommand.IsRunning || VM.Users.Any(user => user.IsRenaming))
                return false;

            if (VM.CurrentPopup is { } popup && popup is not FlameImportVM { IsTransferring: false })
                return false;

            IsEnabled = false;
            try { await VM.QuietImportAsync(path); }
            finally { IsEnabled = true; }

            return true;
        }

        private void OnWindowClosing(object? sender, CancelEventArgs e)
        {
            if (App.IsFatalShutdownStarted)
                return;

            if (!IsEnabled || VM?.CurrentPopup is FlamePackageVMBase { IsTransferring: true })
                e.Cancel = true;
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

                e.Handled = true;
                if (VM.RenameUserCommand.CanExecute(user))
                    await VM.RenameUserCommand.ExecuteAsync(user);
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

        private async void NewUserNameBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                if (VM.CreateUserCommand.CanExecute(null))
                    await VM.CreateUserCommand.ExecuteAsync(null);
            }

            else if (e.Key == Key.Escape)
                Keyboard.ClearFocus();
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