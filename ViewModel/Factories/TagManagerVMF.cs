using FlashMemo.Model.Persistence;
using FlashMemo.Repositories;
using FlashMemo.Services;
using FlashMemo.ViewModel.Windows;
using Microsoft.Extensions.Logging;

namespace FlashMemo.ViewModel.Factories;

public class TagManagerVMF(ITagRepo tagRepo, SafetyNet net, ILogger<TagManagerVM> logger,
                            IUserOptionsService optServ, IDialogService dialogs)
{
    /// <param name="closing">Calls on closing. Pass in bool telling whether all invalid tags were resolved.</param>
    public async Task<TagManagerVM?> TryCreateAsync(long userId, Func<bool, Task>? closing = null,
                                                    IReadOnlyCollection<Tag>? invalidTags = null)
    {
        var result = await net.TryUnsafe(
            action: async () =>
            {
                var invalidTagIds = invalidTags?.Count > 0
                    ? invalidTags.Select(tag => tag.Id).ToHashSet()
                    : null;

                var vm = new TagManagerVM(
                    tagRepo, net, dialogs,
                    optServ, logger, userId,
                    closing, invalidTagIds);

                await vm.InitAsync();
                return vm;
            },
            actionTried: "initialize the tag manager view",
            retry: true);

        return result.Success ? result.Value : null;
    }
}