using FlashMemo.Model.Persistence;
using FlashMemo.Repositories;
using FlashMemo.Services;
using FlashMemo.ViewModel.Windows;

namespace FlashMemo.ViewModel.Factories;

public class TagManagerVMF(ITagRepo tagRepo, SafetyNet net)
{
    /// <param name="closing">Calls on closing. Pass in bool telling whether all invalid tags were resolved.</param>
    public async Task<TagManagerVM> CreateAsync(long userId, Func<bool, Task> closing, 
                                            IReadOnlyCollection<Tag>? invalidTags = null)
    {
        var vm = new TagManagerVM(tagRepo, net, userId, 
                                closing, invalidTags);

        await vm.InitAsync();
        return vm;
    }
}