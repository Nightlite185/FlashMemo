using FlashMemo.Repositories;
using FlashMemo.ViewModel.Factories;
using FlashMemo.ViewModel.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace FlashMemo.Services;

public class LoginService(MainVMF mainVMF, IMainWindowBootstrapper boot, IServiceProvider sp,
                            ICardService cardService, ILastSessionService lastSession,
                            IDialogService dialogs, SafetyNet net, ILogger<LoginService> logger, 
                            ITagRepo tagRepo): ILoginService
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

        if (!await ValidateTags(userId))
            return false;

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
        var lookup = await net.TryUnsafe(
            () => tagRepo.GetInvalidTags(userId),
            actionTried: "check the selected user's tags",
            retry: true);

        if (lookup.Success && lookup.Value.Count == 0)
            return true;

        // Resolve on demand because the user selector depends on ILoginService.
        var windows = sp.GetRequiredService<WindowService>();

        if (lookup.Success && dialogs.ShowInfo(
            message: "This user has invalid tags. Tag names can only use ASCII characters except commas."
                + " Select 'OK' to fix the tags, or 'Cancel' to choose another user.",
            buttons: DialogButtons.OKCancel) is DialogResult.OK)
        {
            bool? cleanupConfirmed = await windows
                .ShowTagManager(userId, cleanupMode: true);
                
            if (cleanupConfirmed is true)
                return true;

            if (cleanupConfirmed is false && dialogs.ShowInfo(
                message: "This user still has invalid tags. Select 'OK' to choose another user or 'Cancel' to exit FlashMemo.",
                buttons: DialogButtons.OKCancel) is not DialogResult.OK)
            {
                boot.Shutdown();
                return false;
            }
        }

        // An open selector stays open when this login returns false.
        await windows.ShowUserSelect(currentUserId: null);
        return false;
    }
}