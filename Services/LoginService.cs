using FlashMemo.Repositories;
using FlashMemo.ViewModel.Factories;
using FlashMemo.ViewModel.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace FlashMemo.Services;

public class LoginService(MainVMF mainVMF, IMainWindowBootstrapper boot, IServiceProvider sp,
                            ICardService cardService, ILastSessionService lastSession,
                            IDialogService dialogs, SafetyNet net, ILogger<LoginService> logger, 
                            ITagRepo tagRepo, TagManagerVMF tagsVMF): ILoginService
{
    public async Task<bool> ChangeUser(long userId)
    {
        if (!boot.EnsureReadyForSwitch())
            return false;

        try { await lastSession.SaveStateAsync(); }
        catch (Exception e)
        {
            logger.LogError(e, 
                "Failed to save the previous user's session before switching users");
        }

        await lastSession.LoadUserCacheAsync(userId);

        await net.TryUnsafe(
            cardService.UnburyIfNextDay,
            actionTried: "unbury cards from previous days. You can continue, but some cards may remain buried until this succeeds.",
            retry: false);

        MainVM? newMainVM = null;
        
        try
        {
            newMainVM = await mainVMF.CreateAsync(userId);
            boot.ActivateMainVM(newMainVM);
        }

        catch (Exception e)
        {
            newMainVM?.OnClosed();
            logger.LogCritical(e, "Failed to open the main view for user {UserId}", userId);
            dialogs.ShowError(
                message: "Something went wrong and we couldn't open the main window. The program will close after this pop-up.",
                title: "Fatal error");

            boot.Shutdown();
            return false;
        }

        // Remembering a user affects the next launch, not the successful login.
        try { await lastSession.SetLastUserAsync(userId); }
        catch (Exception e)
        {
            logger.LogError(e, 
                "Failed to remember the logged-in user {UserId}", userId);
        }

        return true;
    }

    private async Task<bool> ValidateTags(long userId)
    {
        async Task onClosing(bool resolvedTags)
        {
            if (resolvedTags)
            {
                // TODO: continue app initialization. Maybe make tag manager a dialog so it returns on close
                // instead of needing a callback, but I think every dialog needs a parent so it might not work if mainwindow doesnt exist yet.

                await ChangeUser(userId);
                return;
            }

            var ans = dialogs.ShowInfo(
                message: "Tags were left unresolved. Click 'OK' to select an other user, or 'Cancel' - to close the app.",
                buttons: DialogButtons.OKCancel);

            // The user selector itself depends on ILoginService so we use sp directly.
            if (ans is DialogResult.OK)
            {
                await sp.GetRequiredService<WindowService>()
                    .ShowUserSelect(userId);
            }

            else boot.Shutdown();
        }

        var invalids = await tagRepo
            .GetInvalidTags(userId);

        if (invalids.Count == 0)
            return true;

        var vm = await tagsVMF.CreateAsync(
            userId, onClosing, invalids);
        
        await vm.InitAsync();
        return false;
    }
}