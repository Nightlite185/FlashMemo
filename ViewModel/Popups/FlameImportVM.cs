using CommunityToolkit.Mvvm.ComponentModel;
using FlashMemo.Model.Persistence;
using FlashMemo.Services;
using FlashMemo.ViewModel.Bases;
using FlashMemo.ViewModel.Wrappers;
using Microsoft.Extensions.Logging;

namespace FlashMemo.ViewModel.Popups;

public partial class FlameImportVM(IImportService importServ, Action cancel, IDialogService dialogs,
                                    IUserVMBuilder userBuilder, ILogger<FlameImportVM> logger, 
                                    Func<string, bool> isUnique,
                                    Action<UserVM>? onSuccess = null, string path = "")
                                    : FlamePackageVMBase(cancel, path)
{
    //* Optional field, prioritize it if not empty, else take the one stored on imported user.
    //* When either of them fails bc of collissions: tell the user to enter a diff name in this field.
    [ObservableProperty]
    public partial string ImportedUserName { get; set; } = "";
    internal bool IsImporting { get; private set; }

    protected override async Task Confirm()
    {
        if (IsImporting) return;

        // A dialog can open before ConfirmCommand reports that it is running.
        IsImporting = true;
        try { await ImportAsync(); }
        finally { IsImporting = false; }
    }

    public Task QuietImport(string? diffPath = null)
    {
        if (diffPath is not null)
            MyPath = diffPath;

        return Confirm();
    }

    private async Task ImportAsync()
    {
        ValidateAllProperties();
        if (HasErrors) return;

        string path = MyPath;

        var user = await importServ.TryReadFlameAsync(path);
        
        if (user is null || !ValidateApplyName(user))
            return;

        var imported = await importServ
            .TryImportUserAsync(user);

        if (!imported) return;

        UserVM vm;

        try { vm = await userBuilder.BuildCounted(user); }
        catch (Exception e)
        {
            logger.LogError(e,
                "failed to build counted UserVM for {UserEntity}, falling back to uncounted one.",
                imported);

            vm = userBuilder.BuildUncounted(user);
        }

        onSuccess?.Invoke(vm);
        Close($"Successfully imported user {user.Name}!");
    }
    private bool ValidateApplyName(UserEntity user)
    {
        string usingName;

        if (!string.IsNullOrWhiteSpace(ImportedUserName))
            usingName = ImportedUserName;

        else if (!string.IsNullOrWhiteSpace(user.Name))
            usingName = user.Name;

        else
        {
            dialogs.ShowInfo("Both the imported user's name, and the name field are empty or whitespace."
                + "Please enter a name in the field and try again.");

            return false;
        }

        if (!isUnique(usingName))
        {
            dialogs.ShowInfo("Name of the user you tried to import is already taken."
                 + "Please try a different one in the name field.");

            return false;
        }

        user.Name = usingName;
        return true;
    }
}