using System.Collections;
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
                                  long userId, HashSet<long>? invalidTagIds = null)
                                  : ObservableObject, IViewModel, IClosingAware
{
    public bool? CleanupConfirmed { get; private set; }

    // TODO: expose the invalid tags somehow so the UI can show red around those, and update when removing / renaming to valid name.
    public ObservableCollection<TagVM> Tags { get; set; } = null!;
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(CreateTagCommand))]
    public partial string NewTagNameField { get; set; } = "";
    [ObservableProperty]
    public partial bool HasDuplicateNewTagName { get; private set; }

    partial void OnNewTagNameFieldChanged(string value) => HasDuplicateNewTagName = false;

    internal async Task InitAsync()
    {
        var tags = await tagRepo.GetFromUser(userId);
        Tags = [..tags.ToVMs()];
    }
    
    #region Commands
    [RelayCommand]
    private async Task RemoveTags(object? selection)
    {
        // The Tag Manager ListBox owns selection. Ctrl+A and range selection update its
        // SelectedItems without updating TagVM.IsSelected, which Browse filters use.
        // Bulk deletion uses SelectedItems, and a row's Delete action passes just that tag.
        TagVM[] toRemove = selection switch
        {
            TagVM tag => [tag],
            IList selectedItems => selectedItems.OfType<TagVM>().ToArray(),
            _ => []
        };

        if (toRemove.Length == 0 || !await CanDelete())
            return;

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

        bool success = await tag.RenameAsync(async name =>
        {
            var renamed = await net.TryUnsafe<bool>(
                action: () => tagRepo.TryRename(tag.Id, name),
                actionTried: "rename the selected tag",
                retry: false);

            if (!renamed.Success)
                return false;

            if (!renamed.Value && tag.TempName == name)
                tag.HasDuplicateRename = true;

            return renamed.Value;
        });

        if (success) RemoveInvalid(tag);
    }

    private bool CanCreateTag => !string.IsNullOrWhiteSpace(NewTagNameField);

    [RelayCommand(CanExecute = nameof(CanCreateTag))]
    private async Task CreateTag()
    {
        string newName = NewTagNameField;

        if (string.IsNullOrWhiteSpace(newName))
            return;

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

        var (tag, alreadyExisted) = createTag.Value;
        if (alreadyExisted)
        {
            if (NewTagNameField == newName)
                HasDuplicateNewTagName = true;

            return;
        }

        Tags.Add(new TagVM(tag));
        if (NewTagNameField == newName)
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

    public async Task<bool> CanCloseAsync()
    {
        if (invalidTagIds is not null)
        {
            var lookup = await net.TryUnsafe(
                () => tagRepo.GetInvalidTags(userId),
                actionTried: "recheck the saved tag names",
                retry: true);

            CleanupConfirmed = (lookup.Success)
                ? lookup.Value.Count == 0
                : null;
        }

        return true;
    }
}