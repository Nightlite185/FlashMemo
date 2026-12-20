using CommunityToolkit.Mvvm.ComponentModel;
using FlashMemo.Services;
using FlashMemo.ViewModel.Bases;
using FlashMemo.ViewModel.Wrappers;
using Microsoft.Extensions.Logging;

namespace FlashMemo.ViewModel.Popups;

public partial class FlameImportVM(IImportService importServ, Action cancel, IDialogService dialogs,
                                    IUserVMBuilder userBuilder, ILogger<FlameImportVM> logger, 
                                    Func<string, bool> validateName, Action<UserVM>? onSuccess = null) 
                                    : PopupVMBase(cancel)
{
    [ObservableProperty] public partial string MyPath { get; set; }

    //* Optional field, prioritize it if not empty, else take the one stored on imported user.
    //* When that one fails bc of collissions: use the this field.
    //* Fails again? Tell the user to change it again.
    [ObservableProperty] public partial string ImportedUserName { get; set; } = "";

    protected override async Task Confirm()
    {
        string path = MyPath;

        var user = await importServ.TryDeserializeFlameAsync(path);
        if (user is null) return;

        string usingName = string.IsNullOrWhiteSpace(ImportedUserName)
            ? user.Name : ImportedUserName;

        if (!validateName(usingName))
        {
            dialogs.ShowInfo("Name of the user you tried to import is already taken."
                 + "Please try a different one in the name field.");

            return;
        }

        user.Name = usingName;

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
}