using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FlashMemo.Helpers;
using FlashMemo.Model.Persistence;
using FlashMemo.Repositories;
using FlashMemo.Services;
using FlashMemo.ViewModel.Wrappers;
using Microsoft.Extensions.Logging;

namespace FlashMemo.ViewModel.Windows;

public partial class TagManagerVM(ITagRepo tagRepo, SafetyNet net, IDialogService dialogs,
                                    IUserOptionsService optService, ILogger<TagManagerVM> logger,
                                    long userId, Func<bool, Task>? closing = null,
                                    HashSet<long>? invalidTagIds = null) : ObservableObject, IClosedHandler
{
    // TODO: if empty show text like "There are no tags yet. Time to create one!"
    // TODO: expose the invalid tags somehow so the UI can show red around those, and update when removing / renaming to valid name.
    public ObservableCollection<TagVM> Tags { get; set; } = null!;
    [ObservableProperty] public partial string NewTagNameField { get; set; }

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
    
    #region Commands
    [RelayCommand]
    private async Task RemoveTags()
    {
        if (!await CanDelete())
            return;

        var toRemove = Tags
            .Where(t => t.IsSelected)
            .ToArray();

        bool success = await net.TryUnsafe(
            action: () => tagRepo.Remove(
                toRemove.Select(t => t.Id)),
            actionTried: "remove the selected tag(s).",
            retry: false);

        if (success)
        {
            Tags.RemoveRange(toRemove);
            RemoveInvalids(toRemove);
        }
    }

    [RelayCommand]
    private async Task RenameTag(TagVM tag)
    {
        if (tag.TempName is null)
            return;

        if (!Tag.HasValidName(tag.TempName))
        {
            dialogs.ShowError("Valid tag name can only consist of ASCII characters, excluding commas.");
            return;
        }

        bool success = await tag.RenameAsync(
            name => net.TryUnsafe(
                action: () => tagRepo.Rename(tag.Id, name),
                actionTried: "rename the selected tag",
                retry: false));

        if (success) RemoveInvalid(tag);
    }

    [RelayCommand]
    private async Task CreateTag()
    {
        string newName = NewTagNameField;

        if (!Tag.HasValidName(newName))
        {
            dialogs.ShowError("Valid tag name can only consist of ASCII characters, excluding commas.");
            return;
        }

        var createTag = await net.TryUnsafe(
            action: () => tagRepo.GetOrCreate(
                Tag.CreateNew(newName, userId)),
            actionTried: "create a new tag",
            retry: false);

        if (!createTag.Success)
            return;

        Tags.Add(new TagVM(createTag.Value));
        NewTagNameField = "";
    }
    #endregion
    
    private void RemoveInvalids(ICollection<TagVM> toRemove)
    {
        if (invalidTagIds is null || invalidTagIds.Count == 0)
            return;

        foreach(var rm in toRemove)
            invalidTagIds.Remove(rm.Id);
    }
    private void RemoveInvalid(TagVM tag)
    {
        invalidTagIds?.Remove(tag.Id);
    }
    private async Task<bool> CanDelete()
    {
        bool confirmRemoval = true;

        try {
            confirmRemoval = (await optService
                .GetFromUser(userId)).ConfirmTagDeletion;
        }

        catch(Exception e) {
            logger.LogError(e,
                "Failed to load tag deletion preferences for user {UserId}; asking for confirmation anyway",
                userId);
        }

        if (confirmRemoval)
        {
            var ans = dialogs.ShowWarning(
                message: "Are you sure you want to delete selected tag(s)? All cards referencing them will be disconnected from them. This action cannot be undone.",
                title: "Delete tags?",
                buttons: DialogButtons.YesNo);

            return ans is DialogResult.Yes;
        }

        return true;
    }
    public void OnClosed() => closing?.Invoke(
        invalidTagIds?.Count == 0);
}