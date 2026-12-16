using AutoMapper;
using FlashMemo.Services;
using FlashMemo.ViewModel.Windows;

namespace FlashMemo.ViewModel.Factories;

public class UserOptionsMenuVMF(IUserOptionsService userOptRepo, IMapper mapper, IVMEventBus bus,
                                IDialogService dialogs, SafetyNet net)
{
    public async Task<UserOptionsMenuVM?> TryCreateAsync(long userId)
    {
        var res = await net.TryUnsafe(
            action: async () =>
            {
                var vm = new UserOptionsMenuVM(
                    userId, userOptRepo,
                    mapper, bus,
                    dialogs, net);

                await vm.InitAsync();
                return vm;
            },
            actionTried: "open the user options",
            retry: true);

        return res.Success ? res.Value : null;
    }
}