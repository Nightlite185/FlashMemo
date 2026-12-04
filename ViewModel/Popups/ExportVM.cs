using System.Collections.ObjectModel;
using System.ComponentModel.DataAnnotations;
using System.IO;
using CommunityToolkit.Mvvm.Input;
using FlashMemo.Model.Domain;
using FlashMemo.Services;
using FlashMemo.ViewModel.Bases;
using FlashMemo.ViewModel.Wrappers;
using Microsoft.VisualBasic.FileIO;
using FlashMemo.Helpers;

namespace FlashMemo.ViewModel.Popups;

public partial class ExportVM(long userId, IExportService exporter, Action cancel,
                            ICollection<long> flatDeckIds, ICollection<DeckNode> deckTree)
                            : ImportExportVMBase(cancel, Path.Combine(
                                SpecialDirectories.MyDocuments,
                                $"{DateTime.Today:dd.MM.yyyy} FM export.txt"))
{
    #region public properties
    [CustomValidation(typeof(ExportVM), nameof(ValidateCsvColumnsProperty))]
    public ObservableCollection<CsvColumnOptionVM> CsvColumns { get; init; } =
    [
        new("Front content", x => x.FrontContent, isDefault: true, isRequired: true),
        new("Back content", x => x.BackContent, isDefault: true, isRequired: true),
        new("Deck", x => x.Deck, isDefault: true),
        new("Due date", x => x.DueDate, isDefault: true),
        new("Tags", x => x.Tags),
        new("Interval days", x => x.IntervalDays),
        new("State", x => x.State),
        new("Suspended?", x => x.IsSuspended),
        new("Buried?", x => x.IsBuried),
        new("Learning stage", x => x.LearningStage),
        new("Created date", x => x.CreatedDate),
        new("Last modified", x => x.LastModifiedDate),
        new("Last reviewed", x => x.LastReviewedDate),
    ];

    public CsvColumnOptionVM StateColumn => CsvColumns.Single(c => c.Name == "State");
    #endregion

    #region validation stuff
    internal void ValidateCsvColumns() => ValidateProperty(CsvColumns, nameof(CsvColumns));

    public static ValidationResult? ValidateCsvColumnsProperty(
        IEnumerable<CsvColumnOptionVM> value, ValidationContext context)
    {
        if (((ExportVM)context.ObjectInstance).Format == FileFormat.csv
            && (value.Any(c => c.IsRequired && !c.IsSelected)))
            return new ValidationResult("Select both front and back content columns to export.");

        return ValidationResult.Success;
    }

    protected override void HandleFormatChanged(FileFormat value)
    {
        if (value is FileFormat.txt or FileFormat.csv && !string.IsNullOrWhiteSpace(MyPath))
            MyPath = Path.ChangeExtension(MyPath, $".{value}");

        base.HandleFormatChanged(value);
        ValidateCsvColumns();
    }

    protected override ValidationResult? ValidateFormat(FileFormat value)
        => value is FileFormat.txt or FileFormat.csv
            ? base.ValidateFormat(value) // TODO: remove when flame released.
            : new ValidationResult("Choose a supported export format.");
    #endregion
    
    #region methods
    protected override async Task Confirm()
    {
        if (!Validate())
            return;

        var columns = CsvColumns
            .Where(c => c.IsSelected || c.IsRequired)
            .Select(c => new CsvExportColumn(c.Name, c.PropSelector));

        int? count = Format switch
        {
            FileFormat.txt => await exporter.TryExportTxtAsync(
                MyPath, userId, flatDeckIds,
                FieldSeparator, NoteSep.ToChar()),

            FileFormat.csv => await exporter.TryExportCsvAsync(
                MyPath, userId, flatDeckIds,
                deckTree, columns.ToArray()),

            FileFormat.flamePkg => await exporter.TryExportFlameAsync(
                MyPath, userId, flatDeckIds),

            _ => throw new NotSupportedException($"{Format} not supported")
        };

        if (count is null or <= 0)
            return;

        string noun = (count == 1)
            ? "card" : "cards";

        Close($"Successfully exported {count} {noun}.");
    }
    #endregion

    #region Commands
    [RelayCommand]
    private void ResetCsvColumns()
    {
        foreach (var col in CsvColumns)
        {
            col.IsSelected = col.IsDefault;
        }
    }

    [RelayCommand]
    private void SelectAllCsvColumns()
    {
        foreach (var col in CsvColumns)
        {
            if (!col.IsSelected)
                col.IsSelected = true;
        }
    }
    #endregion
}