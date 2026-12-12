using FlashMemo.Model.Persistence;

namespace FlashMemo.Services;

public class StdNoteFactory(INoteSerializer serial, SafetyNet net) : IStdNoteFactory
{
    public StandardNote? TryCreate(string frontContent, string backContent, long userId)
    {
        var res = net.TryUnsafeSync(
            () => serial.Serialize(frontContent, backContent),
            actionTried: "Serialize xaml content from a note to plain text.",
            retry: false);

        if (!res.Success) return null;

        var (frontText, backText) = res.Value;

        return new StandardNote
        {
            FrontContent = frontContent,
            BackContent = backContent,

            //! hashing deserialized plain text, NOT XAML
            HashedContent = StandardNote.HashContent(
                frontText, backText)
        };
    }
}