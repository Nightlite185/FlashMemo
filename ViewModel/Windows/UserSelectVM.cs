using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FlashMemo.Model.Persistence;
using FlashMemo.Repositories;
using FlashMemo.Services;
using FlashMemo.ViewModel.Bases;
using FlashMemo.ViewModel.Factories;
using FlashMemo.ViewModel.Popups;
using FlashMemo.ViewModel.Wrappers;
using Microsoft.Extensions.Logging;

namespace FlashMemo.ViewModel.Windows;

public partial class UserSelectVM(IUserRepo userRepo, IUserVMBuilder userVMBuilder, ILoginService loginService, 
                                ILastSessionService lastSession, IUserOptionsService userOptionsService,
                                ILogger<UserSelectVM> logger, IDialogService dialogs, SafetyNet net, FlameExportVMF exportVMF,
                                FlameImportVMF importVMF, long? currentUserId = null): ObservableObject, IViewModel, ICloseRequest, IPopupHost
{
    private bool IsNameUnique(string name)
        => !Users.Any(u => u.Name == name);

    private bool ValidateName(string name)
    {
        if (IsNameUnique(name)) return true;

        dialogs.ShowInfo(
            message: "A user with this name already exists, try picking another one.",
            title: "Name conflict");

        return false;
    }

    #region public properties
    public ObservableCollection<UserVM> Users { get; init; } = [];

    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(CreateUserCommand))]
    public partial string NewUsernameField { get; set; } = "";
    public event Action? OnCloseRequest;
    #endregion

    #region ICommands
    [RelayCommand]
    private async Task ExportUser(UserVM user)
    {
        CurrentPopup = exportVMF.Create(
            PopupCancel, user);
    }

    [RelayCommand]
    private async Task ImportUser()
    {
        void onSuccess(UserVM vm) => Users.Add(vm);

        CurrentPopup = importVMF.Create(
            PopupCancel, IsNameUnique, onSuccess);
    }

    internal async Task QuietImportAsync(string path)
    {
        if (CurrentPopup is not FlameImportVM importVM)
        {
            importVM = importVMF.Create(
                PopupCancel, IsNameUnique,
                Users.Add, path);

            importVM.IsVisible = false;
            CurrentPopup = importVM;
        }

        else importVM.MyPath = path;

        await importVM.QuietImport();

        if (CurrentPopup == importVM)
            importVM.IsVisible = true;
    }

    [RelayCommand]
    private async Task RenameUser(UserVM user)
    {
        await user.RenameAsync(async name =>
        {
            if (!ValidateName(name)) return false;

            return await net.TryUnsafe(
                () => userRepo.Rename(user.Id, name),
                actionTried: "rename the user",
                retry: false);
        });
    }

    [RelayCommand]
    private async Task RemoveUser(UserVM toRemove)
    {
        if (currentUserId == toRemove.Id)
        {
            dialogs.ShowInfo(
                title: "Invalid action",
                message: "Sorry, but you can't delete the user that you're currently logged in with. Please log in to another user, then delete this one.");

            return;
        }

        var preferenceOwnerId = currentUserId ?? toRemove.Id;
        bool shouldConfirm = true;

        try
        {
            shouldConfirm = (await userOptionsService
                .GetFromUser(preferenceOwnerId)).ConfirmUserDeletion;
        }
        catch (Exception e)
        {
            logger.LogError(e,
                "Failed to load deletion preferences for user {UserId}; asking for confirmation anyway",
                preferenceOwnerId);
        }

        if (shouldConfirm)
        {
            var answer = dialogs.ShowWarning(
                title: "Delete user?",
                message: $"Are you sure you want to permanently delete '{toRemove.Name}'? "
                    + "This will also delete every deck, card, preset, tag, and review record "
                    + "owned by this user. This action can't be undone."
                    + DialogService.DeleteConfirmationSettingsHint,
                buttons: DialogButtons.YesNo);

            if (answer is DialogResult.No)
                return;
        }

        if (!await net.TryUnsafe(
            () => userRepo.Remove(toRemove.Id),
            actionTried: "remove the user",
            retry: false))
            return;

        Users.Remove(toRemove);

        if (lastSession.LastUserId == toRemove.Id)
        {
            try { await lastSession.ClearLastUserAsync(); }

            catch (Exception e)
            {
                logger.LogError(e, "failed to clear last logged user of id = {UserId}", lastSession.LastUserId);
            }
        }
    }

    private bool CanCreateUser => !string.IsNullOrWhiteSpace(NewUsernameField);

    [RelayCommand(CanExecute = nameof(CanCreateUser))]
    private async Task CreateUser()
    {
        string name = NewUsernameField;
        
        if (!CanCreateUser || !ValidateName(name))
            return;

        var user = UserEntity.Create(name);

        var saveRes = await net.TryUnsafe(
            () => userRepo.CreateNew(user),
            actionTried: "create new user.",
            retry: false);

        if (!saveRes.Success) return;

        user = saveRes.Value;
        Users.Add(userVMBuilder.BuildUncounted(user));

        if (NewUsernameField == name)
            NewUsernameField = "";
    }

    [RelayCommand]
    private async Task Login(UserVM toLogin)
    {
        if (currentUserId != toLogin.Id)
        {
            bool success = await net.TryUnsafe(
                () => loginService.ChangeUser(toLogin.Id),
                actionTried: "log in to the selected user",
                retry: false);

            if (!success) return;
        }

        OnCloseRequest?.Invoke();
    }

    #endregion
    [ObservableProperty]
    public partial PopupVMBase? CurrentPopup { get; set; }
    private void PopupCancel() => CurrentPopup = null;
}