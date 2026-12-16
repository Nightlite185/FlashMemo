using CommunityToolkit.Mvvm.ComponentModel;
using FlashMemo.Services;
using FlashMemo.ViewModel.Bases;
using FlashMemo.ViewModel.Wrappers;
using Microsoft.Extensions.Logging;

namespace FlashMemo.ViewModel.Popups;

public partial class FlameImportVM(IImportService importServ, Action cancel, IUserVMBuilder userBuilder, 
                                    ILogger<FlameImportVM> logger, Action<UserVM>? onSuccess = null)
                                    : PopupVMBase(cancel)
{
    [ObservableProperty] public partial string MyPath { get; set; }

    protected override async Task Confirm()
    {
        string path = MyPath;

        var userEntity = await importServ
            .TryImportFlameAsync(path);

        if (userEntity is null) return;

        UserVM vm;

        try { vm = await userBuilder.BuildCounted(userEntity); }
        catch (Exception e)
        {
            logger.LogError(e, 
                "failed to build counted UserVM for {UserEntity}, falling back to uncounted one.",
                userEntity);

            vm = userBuilder.BuildUncounted(userEntity);
        }

        onSuccess?.Invoke(vm);
        Close($"Successfully imported user {userEntity.Name}!");
    }
}