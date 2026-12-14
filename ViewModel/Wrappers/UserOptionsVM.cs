using System.ComponentModel.DataAnnotations;
using CommunityToolkit.Mvvm.ComponentModel;

namespace FlashMemo.ViewModel.Wrappers;

public partial class UserOptionsVM: ObservableValidator
{
    [ObservableProperty]
    [NotifyDataErrorInfo]
    [Range(0, 12)]
    public partial uint DayStartOffset { get; set; }

    [ObservableProperty] public partial bool ShowReviewTimer { get; set; }
    [ObservableProperty] public partial bool TimerStopsOnReveal { get; set; }
    [ObservableProperty] public partial bool IncludeLessonsInReviewLimit { get; set; }
    [ObservableProperty] public partial bool IntervalScalingOnOverdueness { get; set; }
    [ObservableProperty] public partial bool ShowHeatmap { get; set; }
    [ObservableProperty] public partial bool ConfirmCardDeletion { get; set; }
    [ObservableProperty] public partial bool ConfirmDeckDeletion { get; set; }
    [ObservableProperty] public partial bool ConfirmPresetDeletion { get; set; }
    [ObservableProperty] public partial bool ConfirmUserDeletion { get; set; }
    [ObservableProperty] public partial bool ConfirmTagDeletion { get; set; }
    [ObservableProperty] public partial bool CheckDuplicates { get; set; }
}
