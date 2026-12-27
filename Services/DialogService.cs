using System.Windows;

namespace FlashMemo.Services;

#region enums
public enum DialogButtons
{   
    OK, OKCancel,
    AbortRetryIgnore, YesNoCancel, 
    YesNo, RetryCancel, 
    CancelTryContinue
}
public enum DialogIcons
{
    None, Error,
    Hand, Stop,
    Question, Exclamation,
    Warning, Asterisk,
    Information
}
public enum DialogResult
{
    None, OK,
    Cancel, Abort, 
    Retry, Ignore, 
    Yes, No,
    TryAgain, Continue
}
#endregion
public static class DialogService
{
    public const string DeleteConfirmationSettingsHint =
        "\n\n(If you don't want to see this pop-up again, turn it off in User Options.)";
    internal const string FullPathRequiredMessage =
        @"Enter a full file path, such as C:\Documents\cards.txt, or use Browse to choose a file.";

    #region private helpers
    private static MessageBoxButton ConvertButtonType(DialogButtons db)
    {
        return db switch
        {
            DialogButtons.OK => MessageBoxButton.OK,
            DialogButtons.OKCancel => MessageBoxButton.OKCancel,
            DialogButtons.YesNoCancel => MessageBoxButton.YesNoCancel,
            DialogButtons.YesNo => MessageBoxButton.YesNo,
            DialogButtons.AbortRetryIgnore => MessageBoxButton.AbortRetryIgnore,
            DialogButtons.RetryCancel => MessageBoxButton.RetryCancel,
            DialogButtons.CancelTryContinue => MessageBoxButton.CancelTryContinue,

            _ => throw new ArgumentOutOfRangeException(nameof(db), db, null)
        };
    }
    private static MessageBoxImage ConvertIconType(DialogIcons di)
    {
        return di switch
        {
            DialogIcons.None => MessageBoxImage.None,
            DialogIcons.Error => MessageBoxImage.Error,
            DialogIcons.Hand => MessageBoxImage.Hand,
            DialogIcons.Stop => MessageBoxImage.Stop,
            DialogIcons.Question => MessageBoxImage.Question,
            DialogIcons.Exclamation => MessageBoxImage.Exclamation,
            DialogIcons.Warning => MessageBoxImage.Warning,
            DialogIcons.Asterisk => MessageBoxImage.Asterisk,
            DialogIcons.Information => MessageBoxImage.Information,

            _ => throw new ArgumentOutOfRangeException(nameof(di), di, null)
        };
    }
    private static DialogResult ConvertResultType(MessageBoxResult result)
    {
        return result switch
        {
            MessageBoxResult.None => DialogResult.None,
            MessageBoxResult.OK => DialogResult.OK,
            MessageBoxResult.Cancel => DialogResult.Cancel,
            MessageBoxResult.Abort => DialogResult.Abort,
            MessageBoxResult.Retry => DialogResult.Retry,
            MessageBoxResult.Ignore => DialogResult.Ignore,
            MessageBoxResult.Yes => DialogResult.Yes,
            MessageBoxResult.No => DialogResult.No,
            MessageBoxResult.TryAgain => DialogResult.TryAgain,
            MessageBoxResult.Continue => DialogResult.Continue,

            _ => throw new ArgumentOutOfRangeException(nameof(result), result, null)
        };
    }
    #endregion

    public static DialogResult Show(string title, string message,
                    DialogButtons buttons, DialogIcons icon)
    {
        var btn = ConvertButtonType(buttons);
        var img = ConvertIconType(icon);

        var result = MessageBox.Show(
            message, title, btn, img);

        return ConvertResultType(result);
    }

    public static void ShowNoCardsFoundToExport()
    {
        Show(
            title: "No cards to export.",
            message: "Could not find any cards in this deck to export. " 
            + "Please select another deck or create some cards.",

            buttons: DialogButtons.OK,
            icon: DialogIcons.Information);
    }
    public static DialogResult ShowError(string message, string title = "Error", DialogButtons buttons = DialogButtons.OK)
        => Show(title: title,
                message: message,
                buttons: buttons,
                icon: DialogIcons.Error);

    public static DialogResult ShowInfo(string message, string title = "Info", DialogButtons buttons = DialogButtons.OK)
        => Show(title: title,
                message: message,
                buttons: buttons,
                icon: DialogIcons.Information);

    public static DialogResult ShowWarning(string message, string title = "Info", DialogButtons buttons = DialogButtons.OK)
        => Show(title: title,
                message: message,
                buttons: buttons,
                icon: DialogIcons.Information);
}

public sealed class WpfDialogService : IDialogService
{
    public DialogResult Show(string title, string message, DialogButtons buttons, DialogIcons icon)
        => DialogService.Show(title, message, buttons, icon);

    public DialogResult ShowError(string message, string title = "Error", DialogButtons buttons = DialogButtons.OK)
        => DialogService.ShowError(message, title, buttons);

    public DialogResult ShowInfo(string message, string title = "Info", DialogButtons buttons = DialogButtons.OK)
        => DialogService.ShowInfo(message, title, buttons);

    public DialogResult ShowWarning(string message, string title = "Warning", DialogButtons buttons = DialogButtons.OK)
        => DialogService.ShowWarning(message, title, buttons);

    public void ShowNoCardsFoundToExport() => DialogService.ShowNoCardsFoundToExport();
    public void ShowInvalidPath()
    {
        DialogService.ShowError(
            message: "Given path is invalid or does not exist. Please change it and try again."
        );
    }
}