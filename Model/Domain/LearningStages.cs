using System.Text.Json.Serialization;

namespace FlashMemo.Model.Domain;

public record LearningStages
{
    public TimeSpan I { get; private set; }
    public TimeSpan II { get; private set; }
    public TimeSpan III { get; private set; }

    [JsonConstructor]
    public LearningStages(TimeSpan I, TimeSpan II, TimeSpan III)
    {
        this.I = I;
        this.II = II;
        this.III = III;
    }

    public LearningStages(int minutes1, int minutes2, int minutes3): this(
        TimeSpan.FromMinutes(minutes1),
        TimeSpan.FromMinutes(minutes2),
        TimeSpan.FromMinutes(minutes3)
    ){}

    private TimeSpan EnumToTimeSpan(LearningStage? ls)
    {
        return ls switch
        {
            LearningStage.I => I,
            LearningStage.II => II,
            LearningStage.III => III,

            _ => throw new NullReferenceException()
        };
    }

    public TimeSpan this[LearningStage? index]{ 
        get => EnumToTimeSpan(index);}
}

public enum LearningStage { I, II, III }