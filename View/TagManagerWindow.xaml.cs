using System.Windows;
using FlashMemo.ViewModel.Windows;

namespace FlashMemo.View;

public partial class TagManagerWindow : Window, IViewFor<TagManagerVM>
{
    public TagManagerVM VM { get; set; } = null!;

    public TagManagerWindow()
    {
        InitializeComponent();
    }
}