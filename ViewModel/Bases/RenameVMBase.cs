using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace FlashMemo.ViewModel.Bases;

public abstract partial class RenameVMBase: ObservableObject, IViewModel
{
    private bool isSavingRename;

    [ObservableProperty] public partial string? TempName { get; set; }
    [ObservableProperty] public partial string Name { get; internal set; }
    
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(BeginRenameCommand))]
    public partial bool IsRenaming { get; set; }
    protected virtual bool CanRename => !IsRenaming;

    #region exposing name changed event handlers
    partial void OnTempNameChanged(string? oldValue, string? newValue)
        => TempNameChanged(oldValue, newValue);

    partial void OnNameChanged(string oldValue, string newValue)
        => NameChanged(oldValue, newValue);

    protected virtual void TempNameChanged(string? oldVal, string? newVal) { }
    protected virtual void NameChanged(string? oldVal, string? newVal) { }
    #endregion

    [RelayCommand(CanExecute = nameof(CanRename))]
    private void BeginRename()
    {
        if (!CanRename)
            return;

        IsRenaming = true;
        TempName = Name;
    }

    [RelayCommand]
    private void CancelRename()
    {
        // A submitted save can still succeed after the editor loses focus.
        if (isSavingRename)
            return;

        TempName = null;
        IsRenaming = false;
    }

    public async Task<bool> RenameAsync(Func<string, Task<bool>> save)
    {
        if (!IsRenaming || isSavingRename)
            return false;

        string? newName = TempName;

        if (string.IsNullOrWhiteSpace(newName) || 
            string.Equals(newName, Name, StringComparison.Ordinal))
        {
            CancelRename();
            return false;
        }

        isSavingRename = true;

        try
        {
            if (!await save(newName))
                return false;

            OnRenameCommitted(newName);
            Name = newName;
            TempName = null;
            IsRenaming = false;
            return true;
        }

        finally { isSavingRename = false; }
    }

    protected virtual void OnRenameCommitted(string name) { }
}