using FlashMemo.Services;
using FlashMemo.ViewModel.Other;

namespace FlashMemo.ViewModel.Factories;

public class HeatmapVMF(IActivityVMBuilder builder, IUserOptionsService userOptService,
                        IVMEventBus bus, SafetyNet net)
{
    public async Task<HeatmapVM> CreateAsync(long userId)
    {
        var vm = new HeatmapVM(
            builder, userOptService,
            bus, userId, net);

        await vm.InitAsync();
        return vm;
    }
}