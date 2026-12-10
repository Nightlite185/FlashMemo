using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using FlashMemo.ViewModel.Windows;
using FlashMemo.ViewModel.Wrappers;

namespace FlashMemo.View;

public partial class TagManagerWindow : Window, IViewFor<TagManagerVM>
{
    public TagManagerVM VM { get; set; } = null!;

    public TagManagerWindow()
    {
        InitializeComponent();
    }

    private void SubmitTagName_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: TextBox nameBox })
            nameBox.Focus();
    }

    private void TagList_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None)
            return;

        if (e.OriginalSource is not ListBoxItem && !ReferenceEquals(e.OriginalSource, TagList))
            return;

        if (e.Key == Key.Delete)
        {
            e.Handled = true;
            if (DataContext is TagManagerVM vm && vm.RemoveTagsCommand.CanExecute(TagList.SelectedItems))
                vm.RemoveTagsCommand.Execute(TagList.SelectedItems);
        }
        else if (e.Key == Key.F2)
        {
            var row = e.OriginalSource as ListBoxItem;
            if ((row?.DataContext ?? TagList.SelectedItem) is TagVM tag)
            {
                e.Handled = true;
                tag.BeginRenameCommand.Execute(null);
            }
        }
    }

    private void RenameBox_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is not TextBox { IsVisible: true } input)
            return;

        input.Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (input.IsVisible && input.Focus())
                input.SelectAll();
        });
    }

    private async void RenameBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox { DataContext: TagVM tag } input || DataContext is not TagManagerVM vm)
            return;

        if (e.Key is not (Key.Enter or Key.Escape))
            return;

        e.Handled = true;
        var row = ItemsControl.ContainerFromElement(TagList, input) as ListBoxItem;

        if (e.Key == Key.Escape)
            tag.CancelRenameCommand.Execute(null);
        else if (vm.RenameTagCommand.CanExecute(tag))
            await vm.RenameTagCommand.ExecuteAsync(tag);

        if (!tag.IsRenaming)
            row?.Focus();
    }
}