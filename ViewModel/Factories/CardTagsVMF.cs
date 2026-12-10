using FlashMemo.Repositories;
using FlashMemo.Services;
using FlashMemo.ViewModel.Other;

namespace FlashMemo.ViewModel.Factories;

public class CardTagsVMF(ITagRepo tr, IVMEventBus bus, SafetyNet net, IDialogService dialogs)
{
    public async Task<CardTagsVM> CreateAsync(long userId, ICardTagsVMHost host)
    {
        CardTagsVM vm = new(tr, bus, userId, net, dialogs);

        await vm.InitAsync(host);
        return vm;
    }
}