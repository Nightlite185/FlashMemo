using FlashMemo.Services;
using FlashMemo.ViewModel.Popups;
using FlashMemo.ViewModel.Wrappers;

namespace FlashMemo.ViewModel.Factories;

public class CreateDeckVMF(SafetyNet net)
{
    public CreateDeckVM Create(Func<string, DeckNode?, Task> confirm, 
                                Action cancel, DeckNode? parent = null)
        => new(confirm, cancel, net, parent);
}