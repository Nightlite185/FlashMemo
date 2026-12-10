using CommunityToolkit.Mvvm.ComponentModel;
using FlashMemo.Model.Persistence;
using FlashMemo.ViewModel.Bases;

namespace FlashMemo.ViewModel.Wrappers;

public partial class TagVM: RenameVMBase
{
    private readonly Tag tag;
    
    public TagVM(Tag tag)
    {
        this.tag = tag;
        Name = tag.Name;
    }

    protected override void TempNameChanged(string? oldVal, string? newVal)
        => HasDuplicateRename = false;

    protected override void NameChanged(string? oldVal, string? newVal)
        => OnPropertyChanged(nameof(HasValidName));

    [ObservableProperty]
    public partial bool HasDuplicateRename { get; internal set; }

    public bool HasValidName => Tag.HasValidName(Name);

    [ObservableProperty]
    public partial bool IsSelected { get; set; } = false;

    public long Id => tag.Id;
    public long UserId => tag.UserId;

    public Tag ToEntity()
    {
        tag.Name = this.Name;
        return tag;
    }
}