using FlashMemo.Services;
using FlashMemo.ViewModel.Popups;

namespace FlashMemo.ViewModel.Factories;

public class RescheduleVMF(SafetyNet net)
{
    public RescheduleVM Create(Func<IRescheduleData, Task> confirm, Action cancel)
    {
        return new(confirm, cancel, net);
    }
}