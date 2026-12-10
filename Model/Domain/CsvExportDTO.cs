using System.Globalization;
using FlashMemo.Model.Persistence;

namespace FlashMemo.Model.Domain;

public record CsvExportDTO
{
    internal const string DateFormat = "dd'/'MM'/'yyyy";
    internal const string LearningIntervalPlaceholder = "N/A (learning)";

    public CsvExportDTO(CardEntity card, Note note, string fullDeckPath)
    {
        if (note is not StandardNote sn)
            throw new NotSupportedException("Only standard notes supported for now.");

        FrontContent = sn.FrontContent;
        BackContent = sn.BackContent;
        Deck = fullDeckPath;

        Tags = string.Join(',', card.Tags.Select(tag => tag.Name.Trim()));
        
        IntervalDays = (card.State == CardState.Learning)
            ? LearningIntervalPlaceholder 
            : card.Interval.Days.ToString();

        State = card.State.ToString();
        IsSuspended = card.IsSuspended.ToString();
        IsBuried = card.IsBuried.ToString();
        LearningStage = card.LearningStage?.ToString() ?? "N/A";
        CreatedDate = FormatDate(card.Created);
        DueDate = FormatDate(card.Due);
        LastModifiedDate = FormatDate(card.LastModified);
        LastReviewedDate = FormatDate(card.LastReviewed);
    }

    private static string FormatDate(DateTime? date)
        => date?.ToString(DateFormat, CultureInfo.InvariantCulture) ?? "N/A";

    public string FrontContent { get; }
    public string BackContent { get; }
    public string Deck { get; }
    public string DueDate { get; }
    public string Tags { get; }
    public string IntervalDays { get; }
    public string State { get; }
    public string IsSuspended { get; }
    public string IsBuried { get; }
    public string LearningStage { get; }
    public string CreatedDate { get; }
    public string LastModifiedDate { get; }
    public string LastReviewedDate { get; }
}