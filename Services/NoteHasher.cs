using System.Security.Cryptography;
using System.Text;
using FlashMemo.Model.Persistence;

namespace FlashMemo.Services;

public class NoteHasher(INoteSerializer serial, SafetyNet net) : INoteHasher
{
    public bool TryRegenerate(Note note)
    {
        if (note is not StandardNote sn)
            throw new NotSupportedException("Only standard note is supported at the moment.");

        var res = net.TryUnsafeSync(
            () => serial.Serialize(sn.FrontContent, sn.BackContent),
            actionTried: "process note's xaml content in order to save it.",
            retry: false);

        if (!res.Success) return false;

        var (frontText, backText) = res.Value;
        string content = $"{frontText.Length}:{frontText}{backText}";
        
        sn.HashedContent = SHA256.HashData(
            Encoding.UTF8.GetBytes(content));

        return true;
    }
}