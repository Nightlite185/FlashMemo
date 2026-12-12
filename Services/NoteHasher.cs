using System.Security.Cryptography;
using System.Text;
using FlashMemo.Model.Persistence;
using FlashMemo.Repositories;
using Microsoft.EntityFrameworkCore;

namespace FlashMemo.Services;

public class NoteHasher(INoteSerializer serial, SafetyNet net, IDbContextFactory<AppDbContext> dbFactory)
    : DbDependentClass(dbFactory), INoteHasher
{
    ///<inheritdoc/>
    public bool TryRegenerate(Note note)
        => HashXaml(note, safeSerialize: true);

    ///<inheritdoc/>
    public void RegenerateFromPlainText(Note note)
    {
        if (note is not StandardNote sn)
            throw new NotSupportedException("Only standard note is supported at the moment.");

        SetHash(sn, sn.FrontContent, sn.BackContent);
    }

    ///<inheritdoc/>
    public async Task HashExistingNotes(long userId)
    {
        await using var db = GetDb;

        var notHashed = await db.Cards
            .Where(c => c.UserId == userId && c.Note.HashedContent == null)
            .Select(c => c.Note)
            .AsTracking()
            .ToArrayAsync();

        foreach (var note in notHashed)
            HashXaml(note, safeSerialize: false);

        await db.SaveChangesAsync();
    }

    private bool HashXaml(Note note, bool safeSerialize)
    {
        if (note is not StandardNote sn)
            throw new NotSupportedException("Only standard note is supported at the moment.");

        string frontText, backText;

        if (safeSerialize)
        {
            var res = net.TryUnsafeSync(
                () => serial.Serialize(sn.FrontContent, sn.BackContent, trimSpaces: false),
                actionTried: "process note's xaml content in order to save it.",
                retry: false);

            if (!res.Success) return false;
            (frontText, backText) = res.Value;
        }

        else
        {
            (frontText, backText) = serial.Serialize(
                sn.FrontContent, sn.BackContent, trimSpaces: false);
        }

        SetHash(sn, frontText, backText);
        return true;
    }

    private static void SetHash(StandardNote note, string frontText, string backText)
    {
        // Imports accept mixed line endings. Use the same representation as WPF.
        frontText = frontText.ReplaceLineEndings(Environment.NewLine);
        backText = backText.ReplaceLineEndings(Environment.NewLine);

        string content = $"{frontText.Length}:{frontText}{backText}";
        
        note.HashedContent = SHA256.HashData(
            Encoding.UTF8.GetBytes(content));
    }
}