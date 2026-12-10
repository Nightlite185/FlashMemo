using System.Globalization;
using CsvHelper.Configuration;
using FlashMemo.Model.Domain;

namespace FlashMemo.Helpers;

public sealed class CsvImportMap : ClassMap<CsvImportDTO>
{
    internal const string FrontContentColumn = "Front content";
    internal const string BackContentColumn = "Back content";
    internal const string IntervalDaysColumn = "Interval days";

    public CsvImportMap()
    {
        Map(dto => dto.FrontContent).Name(FrontContentColumn);
        Map(dto => dto.BackContent).Name(BackContentColumn);
        Map(dto => dto.Tags).Name("Tags").Optional()
            .Convert(args => args.Row.TryGetField<string>("Tags", out var tags) && tags is not null
                ? tags.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                : []);

        Map(dto => dto.Due).Name("Due date").Optional()
            .TypeConverterOption.CultureInfo(CultureInfo.InvariantCulture)
            .TypeConverterOption.Format(CsvExportDTO.DateFormat)
            .TypeConverterOption.NullValues("N/A");

        // CsvHelper's TimeSpan converter reads a whole number as a day count.
        Map(dto => dto.Interval).Name(IntervalDaysColumn).Optional()
            .TypeConverterOption.NullValues("N/A", CsvExportDTO.LearningIntervalPlaceholder);

        Map(dto => dto.State).Name("State").Optional()
            .TypeConverterOption.NullValues("N/A");

        Map(dto => dto.IsSuspended).Name("Suspended?").Optional()
            .TypeConverterOption.NullValues("N/A");

        Map(dto => dto.IsBuried).Name("Buried?").Optional()
            .TypeConverterOption.NullValues("N/A");

        Map(dto => dto.LearningStage).Name("Learning stage").Optional()
            .TypeConverterOption.NullValues("N/A");

        Map(dto => dto.Created).Name("Created date").Optional()
            .TypeConverterOption.CultureInfo(CultureInfo.InvariantCulture)
            .TypeConverterOption.Format(CsvExportDTO.DateFormat)
            .TypeConverterOption.NullValues("N/A");

        Map(dto => dto.LastModified).Name("Last modified").Optional()
            .TypeConverterOption.CultureInfo(CultureInfo.InvariantCulture)
            .TypeConverterOption.Format(CsvExportDTO.DateFormat)
            .TypeConverterOption.NullValues("N/A");
            
        Map(dto => dto.LastReviewed).Name("Last reviewed").Optional()
            .TypeConverterOption.CultureInfo(CultureInfo.InvariantCulture)
            .TypeConverterOption.Format(CsvExportDTO.DateFormat)
            .TypeConverterOption.NullValues("N/A");
    }
}