using System.Windows;
using FlashMemo.View;
using FlashMemo.ViewModel.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace FlashMemo.Services;

public class MainWindowBootstrapper(IServiceProvider sp, ILastSessionService lss,
    ILogger<MainWindowBootstrapper> logger, IDialogService dialogs): IMainWindowBootstrapper
{
    private readonly IServiceProvider sp = sp;
    private readonly ILastSessionService lastSession = lss;
    private bool exitSaveStarted = false;

    private void SetupMainWindow(MainVM mainVM)
    {
        //* MainWindow needs to be created from DI, since its singleton.
        //* DI has reference to that window -> prevents GC from eating it.

        var win = sp.GetRequiredService<MainWindow>();
        
        win.ChangeDataCtx(mainVM);

        sp.GetRequiredService<WindowService>()
            .WireEvents(mainVM, win);

        win.Closing += async (_, e) =>
        {
            if (exitSaveStarted || App.IsFatalShutdownStarted)
                return;

            if (win.DataContext is MainVM { IsOpeningDialog: true })
            {
                e.Cancel = true;
                return;
            }

            exitSaveStarted = true;
            
            // Let the Closing event finish before saving and requesting application shutdown.
            await Task.Yield();
            if (App.IsFatalShutdownStarted)
                return;

            await SaveSessionOnExitAsync();
            App.Current.Shutdown();
        };

        win.Show();
    }

    public bool EnsureReadyForSwitch()
    {
        //* had to add this assembly mention cuz it would incorrectly show dialog when debugging in VS
        //* which creates its own "Microsoft.VisualStudio.DesignTools.WpfTap.WpfVisualTreeService.Adorners.AdornerWindow"
        //* which obviously has nothing to do with what my if statement is checking.

        var myWindows = App.Current.Windows
            .OfType<Window>()
            .Where(w => w.GetType().Assembly == typeof(MainWindow).Assembly)
            .ToArray();

        if (myWindows.Any(w => w is not MainWindow and not UserSelectWindow))
        {
            dialogs.ShowWarning(
                title: "Close other windows",
                message: "Please close all other windows before switching users. They may contain unsaved changes.");
            
            return false;
        }

        return true;
    }

    public void ActivateMainVM(MainVM vm)
    {
        var mainWin = App.Current.Windows
            .OfType<MainWindow>().SingleOrDefault();

        if (mainWin is not null)
            mainWin.ChangeDataCtx(vm);

        else SetupMainWindow(vm);
    }

    internal async Task SaveSessionOnExitAsync()
    {
        if (App.IsFatalShutdownStarted)
            return;

        try { await lastSession.SaveStateAsync(); }
        catch (Exception e)
        {
            logger.LogError(e, 
                "Failed to save the last session before exiting");
        }
    }

    public void Shutdown()
    {
        // Fatal shutdown must not start the normal asynchronous exit-save flow.
        App.IsFatalShutdownStarted = true;
        App.Current.Shutdown(exitCode: 1);
    }
}