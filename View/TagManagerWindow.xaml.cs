using System.Windows;
using System.Windows.Controls;
using FlashMemo.ViewModel.Windows;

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
}