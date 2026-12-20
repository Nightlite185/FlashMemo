using CommunityToolkit.Mvvm.ComponentModel;
using FlashMemo.Model.Persistence;
using FlashMemo.ViewModel.Bases;

namespace FlashMemo.ViewModel.Wrappers;

public partial class UserVM: RenameVMBase
{
    public UserVM(UserEntity user, UserVMStats stats)
    {
        Name = user.Name;
        Id = user.Id;

        ReadyForReview = stats.ReadyForReview;
        DeckCount = stats.DeckCount;
        CardCount = stats.CardCount;
        Created = stats.Created;
    }

    public long Id { get; private init; }
    
    [ObservableProperty]
    public partial int DeckCount { get; private set; }
    
    [ObservableProperty]
    public partial int CardCount { get; private set; }
    
    [ObservableProperty]
    public partial int ReadyForReview { get; private set; }

    [ObservableProperty]
    public partial DateTime Created { get; private set; }
}

public readonly struct UserVMStats
{
    public readonly int DeckCount { get; init; }
    public readonly int CardCount { get; init; }
    public readonly int ReadyForReview { get; init; }
    public readonly DateTime Created { get; init; }
}