using System.ComponentModel;
using System.Linq.Expressions;
using System.Runtime.CompilerServices;
using System.Windows;
using FlashMemo.Model;
using FlashMemo.Model.Domain;
using FlashMemo.Model.Persistence;
using FlashMemo.ViewModel.Bases;
using FlashMemo.ViewModel.Wrappers;
using Microsoft.Extensions.Logging;
using Expression = System.Linq.Expressions.Expression;

namespace FlashMemo.Helpers;

public static class Extensions
{
    internal static void LogInvalidCardScheduling(this ILogger logger, ICard card, string error)
    {
        // Manually passing new anonymous type bc we dont want noise like note content, tags etc in the log.
        // Even tho its ICard, serilog doesnt care and just takes the actual type (CardEntity)
        // So instead we just pass relevant scheduling card data.
        logger.LogError("Invalid card scheduling for {@Card}: {Error}", new
        {
            card.Id,
            card.DeckId,
            card.IsBuried,
            card.IsSuspended,
            card.Created,
            card.LastModified,
            card.Due,
            card.IsDueToday,
            card.IsDueNow,
            card.LastReviewed,
            card.Interval,
            card.State,
            card.LearningStage
        }, error);
    }

    public static Expression<Func<T, bool>> Combine<T>(
        this Expression<Func<T, bool>> left,
        Expression<Func<T, bool>> right)
    {
        var param = Expression.Parameter(typeof(T));

        var body = Expression.AndAlso(
            Expression.Invoke(left, param),
            Expression.Invoke(right, param)
        );

        return Expression.Lambda<Func<T, bool>>(body, param);
    }

    public static void AddRange<T>(this ICollection<T> col, IEnumerable<T>? toAdd)
    {
        if (toAdd is null) return;
        
        foreach (var item in toAdd)
            col.Add(item);
    }

    public static void RemoveRange<T>(this ICollection<T> col, IEnumerable<T>? toRemove)
    {
        if (toRemove is null) return;

        foreach(var item in toRemove)
            col.Remove(item);
    }

    public static bool Any(this WindowCollection windows, Func<object, bool> predicate)
    {
        foreach (var win in windows)
            if (predicate(win)) return true;

        return false;
    }

    public static IEnumerable<CardVM> ToVMs(this IEnumerable<CardEntity> cards)
        => cards.Select(c => new CardVM(c));

    public static IEnumerable<TagVM> ToVMs(this IEnumerable<Tag> tags)
        => tags.Select(t => new TagVM(t));

    public static IEnumerable<CardStateVM> ToVMs(this IEnumerable<CardState> states)
        => states.Select(s => new CardStateVM(s));

    public static IEnumerable<Tag> ToEntities(this IEnumerable<TagVM> tags)
        => tags.Select(t => t.ToEntity());

    public static NoteVM ToVM(this Note note)
    {
        if (note is StandardNote sn)
            return new StandardNoteVM(sn);

        throw new NotSupportedException("Only standard note supported for now.");
    }
    
    public static DeckNode[] GetSelectedRoots(this IEnumerable<DeckNode> decks)
    {
        var selectedDecks = decks.ToHashSet();

        return [..selectedDecks.Where(d => !HasSelectedAncestor(d))];

        bool HasSelectedAncestor(DeckNode deck)
        {
            DeckNode? ancestor = deck.Parent;

            while (ancestor is not null)
            {
                if (selectedDecks.Contains(ancestor))
                    return true;

                ancestor = ancestor.Parent;
            }

            return false;
        }
    }

    public static IEnumerable<DeckNode> Flatten(this IEnumerable<DeckNode> nodes)
    {
        var result = new List<DeckNode>();

        foreach(var node in nodes)
            FlattenHelper(node, result);

        return result;
    }

    public static IEnumerable<DeckNode> Flatten(this DeckNode node)
    {
        if (node.Children.Count == 0)
            return [node];

        List<DeckNode> res = [node];

        foreach(var child in node.Children)
            FlattenHelper(child, res);

        return res;
    }

    private static void FlattenHelper(DeckNode node, List<DeckNode> result)
    {
        result.Add(node);

        foreach(var c in node.Children)
            FlattenHelper(c, result);
    }

    public static void ForEach<T>(this IEnumerable<T> items, Action<T> action)
    {
        foreach(T item in items)
            action(item);
    }

    public static IEnumerable<CardEntity> ForStudy(this IEnumerable<CardEntity> cards)
    {
        var today = DateTime.Today;

        return cards.Where(c =>
            !c.IsSuspended && !c.IsBuried
            && (!c.Due.HasValue || c.Due.Value.Date <= today));
    }
    public static void ThrowInvalidOffset(this byte dayOffset, [CallerMemberName] string? caller = null)
    {
        const byte max = UserOptions.MaxDayStartOffset;

        if (dayOffset is > max or < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(dayOffset),
                $"Called {caller}, but {nameof(dayOffset)} needs to be a positive number, <= to {max}, but it was {dayOffset}");
        }
    }

    public static DateOnly ToDateOnly(this DateTime dt) =>
        DateOnly.FromDateTime(dt);
    public static double NextDouble(this Random rand, double low, double high)
    {
        return low + (rand.NextDouble() * (high - low));
    }

    public static char ToChar(this NoteSeparator noteSep) => noteSep switch
    {
        NoteSeparator.Tab => '\t',
        NoteSeparator.Enter => '\n',
        NoteSeparator.SemiColon => ';',
        NoteSeparator.Space => ' ',
        _ => throw new InvalidEnumArgumentException("note separator has invalid value")
    };
}