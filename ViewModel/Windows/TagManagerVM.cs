using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FlashMemo.Helpers;
using FlashMemo.Model.Persistence;
using FlashMemo.Repositories;
using FlashMemo.Services;
using FlashMemo.ViewModel.Wrappers;

namespace FlashMemo.ViewModel.Windows;

public partial class TagManagerVM(ITagRepo tagRepo, SafetyNet net, long userId, Func<bool, Task>? closing = null, 
                                    IReadOnlyCollection<Tag>? invalidTags = null): ObservableObject
{
    public ObservableCollection<TagVM> Tags {get; set;} = null!;

    [ObservableProperty]
    public partial string NewTagNameField { get; set; }

    internal async Task<bool> InitAsync()
    {
        var tagsLoad = await net.TryUnsafe(
            action: () => tagRepo.GetFromUser(userId),
            actionTried: "load all tags from current user.",
            retry: true);

        if (!tagsLoad.Success) return false;

        Tags = [..tagsLoad.Value.ToVMs()];
        return true;
    }

    [RelayCommand]
    private async Task RemoveTag(TagVM tag)
    {
        var removed = await net.TryUnsafe(
            action: () => tagRepo.Remove(tag.Id),
            actionTried: "remove the selected tag.",
            retry: false);

        if (removed) Tags.Remove(tag);
    }

    [RelayCommand]
    private async Task RenameTag(TagVM tag)
    {
        await tag.RenameAsync(
            name => net.TryUnsafe(
                action: () => tagRepo.Rename(tag.Id, name),
                actionTried: "rename the selected tag",
                retry: false));
    }

    [RelayCommand]
    private async Task CreateTag()
    {
        var createTag = await net.TryUnsafe(
            action: () => tagRepo.GetOrCreate(
                Tag.CreateNew(NewTagNameField, userId)),
            actionTried: "create a new tag",
            retry: false);

        if (!createTag.Success)
            return;

        Tags.Add(new TagVM(createTag.Value));
    }
}