using FlashMemo.Repositories;
using FlashMemo.Services;
using FlashMemo.ViewModel.Other;

namespace FlashMemo.ViewModel.Factories;

public class FiltersVMF (IDeckTreeBuilder dtb, ITagRepo tr, IVMEventBus eventBus, ILastSessionService lastSession,
                        SafetyNet net)
{
    private readonly IDeckTreeBuilder deckTreeBuilder = dtb;
    private readonly ITagRepo tagRepo = tr;
    public async Task<FiltersVM> CreateAsync(long userId)
    {
        var vm = new FiltersVM(
            deckTreeBuilder, tagRepo,
            eventBus, lastSession, userId, net);

        try { await vm.InitializeAsync(); }
        
        catch
        {
            vm.OnClosed();
            throw;
        }
        
        return vm;
    }
}   