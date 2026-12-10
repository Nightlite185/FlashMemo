using FlashMemo.Repositories;
using FlashMemo.Services;
using FlashMemo.ViewModel.Windows;
using Microsoft.Extensions.Logging;

namespace FlashMemo.ViewModel.Factories;

public class TagManagerVMF(ITagRepo tagRepo, SafetyNet net, ILogger<TagManagerVM> logger,
                            IUserOptionsService optServ, IDialogService dialogs)
{
    public async Task<TagManagerVM?> TryCreateAsync(long userId, bool cleanupMode = false)
    {
        var result = await net.TryUnsafe(
            action: async () =>
            {
                var vm = new TagManagerVM(
                    tagRepo, net, dialogs,
                    optServ, logger, userId,
                    cleanupMode);

                await vm.InitAsync();
                return vm;
            },
            actionTried: "initialize the tag manager view",
            retry: true);

        return result.Success ? result.Value : null;
    }
}