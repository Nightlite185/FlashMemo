using System.Windows.Markup;
using System.Xml;
using System.Xml.Schema;
using FlashMemo.Model.Domain;
using FlashMemo.Model.Persistence;
using Microsoft.Extensions.Logging;

namespace FlashMemo.Helpers;

internal static class FlamePackageValidator
{
    private static readonly ReferenceEqualityComparer comparer
        = ReferenceEqualityComparer.Instance;

    public static string? GetValidationError(UserEntity user, ILogger? logger = null)
    {
        if (user.Id <= 0 || string.IsNullOrWhiteSpace(user.Name) || user.Options is null ||
            user.Decks is null || user.Tags is null || user.CardLogs is null || user.DeckOptionPresets is null)
            return "The profile is missing required data.";

        if (user.Options.DayStartOffset > UserOptions.MaxDayStartOffset)
            return $"The profile's day start must be between 0 and {UserOptions.MaxDayStartOffset} hours after midnight.";

        if (!HasValidIds(user.Decks) || !HasValidIds(user.Tags) ||
            !HasValidIds(user.CardLogs) || !HasValidIds(user.DeckOptionPresets))
            return "The profile contains missing or duplicate entity IDs.";

        // Check membership by object identity, since a different object with the
        // same database ID would also be traversed by EF when adding the profile.
        var decks = new HashSet<Deck>(user.Decks, comparer);
        var tags = new HashSet<Tag>(user.Tags, comparer);
        var logs = new HashSet<CardLog>(user.CardLogs, comparer);
        var presets = new HashSet<DeckOptionsEntity>(user.DeckOptionPresets, comparer);
        var cards = new HashSet<CardEntity>(comparer);
        DeckOptionsEntity? defaultPreset = null;

        foreach (var deck in decks)
        {
            if (string.IsNullOrWhiteSpace(deck.Name) || deck.Cards is null ||
                deck.ChildrenDecks is null || deck.Options is null)
                return "A deck is missing required data.";

            if (deck.UserId != user.Id || !ReferenceEquals(deck.User, user))
                return "A deck belongs to a different profile.";

            if (deck.ParentDeckId != deck.ParentDeck?.Id || 
                (deck.ParentDeck is not null &&
                (!decks.Contains(deck.ParentDeck) || deck.ParentDeck.ChildrenDecks?.Contains(deck, comparer) != true)) ||
                deck.ChildrenDecks.Any(child => !decks.Contains(child) || !ReferenceEquals(child.ParentDeck, deck)))
                return "A deck has an invalid parent or child relationship.";

            if (deck.OptionsId != deck.Options.Id ||
                deck.Options.Decks?.Contains(deck, comparer) != true)
                return "A deck has an invalid preset assignment.";

            if (deck.OptionsId == DeckOptions.DefaultId)
            {
                if (defaultPreset is not null && !ReferenceEquals(defaultPreset, deck.Options))
                    return "The profile contains multiple Default presets.";

                defaultPreset = deck.Options;
            }

            else if (!presets.Contains(deck.Options))
                return "A deck references a preset outside the profile.";

            foreach (var card in deck.Cards)
            {
                if (card is null || !cards.Add(card))
                    return "A card is missing or belongs to multiple decks.";

                if (card.UserId != user.Id || !ReferenceEquals(card.User, user) ||
                    card.DeckId != deck.Id || !ReferenceEquals(card.Deck, deck))
                    return "A card has an invalid profile or deck relationship.";
            }
        }

        if (!HasValidIds(cards))
            return "The profile contains missing or duplicate card IDs.";

        if (HasParentCycle(decks))
            return "The profile contains a circular deck hierarchy.";

        if (defaultPreset is not null)
            presets.Add(defaultPreset);

        foreach (var preset in presets)
        {
            if (string.IsNullOrWhiteSpace(preset.Name) || preset.Scheduling?.LearningStages is null ||
                preset.DailyLimits is null || preset.Sorting is null || preset.Decks is null)
                return "A deck preset is missing required data.";

            bool validOwner = preset.Id == DeckOptions.DefaultId
                ? preset.UserId is null && preset.User is null
                : preset.UserId == user.Id && ReferenceEquals(preset.User, user);

            if (!validOwner || preset.Decks.Any(deck => !decks.Contains(deck) || !ReferenceEquals(deck.Options, preset)))
                return "A deck preset has an invalid profile or deck relationship.";
        }

        foreach (var tag in tags)
        {
            if (string.IsNullOrWhiteSpace(tag.Name) || tag.Cards is null)
                return "A tag is missing required data.";

            if (tag.UserId != user.Id || !ReferenceEquals(tag.User, user) ||
                tag.Cards.Any(card => !cards.Contains(card) || card.Tags?.Contains(tag) != true))
                return "A tag has an invalid profile or card relationship.";
        }

        foreach (var log in logs)
        {
            if (log.UserId != user.Id || !ReferenceEquals(log.User, user) ||
                log.CardId != log.Card?.Id ||
                (log.Card is not null && (!cards.Contains(log.Card) || log.Card.CardLogs?.Contains(log) != true)))
                return "A review log has an invalid profile or card relationship.";
        }

        var noteIds = new HashSet<long>();
        foreach (var card in cards)
        {
            if (card.Note is not StandardNote note || note.FrontContent is null || note.BackContent is null ||
                card.Tags is null || card.CardLogs is null)
                return "A card is missing required data.";

            if (card.NoteId != note.Id ||
                card.Tags.Any(tag => !tags.Contains(tag) || !tag.Cards.Contains(card)) ||
                card.CardLogs.Any(log => !logs.Contains(log) || !ReferenceEquals(log.Card, card)))
                return "A card has an invalid note, tag or review log relationship.";

            if (note.Id <= 0 || !noteIds.Add(note.Id))
                return "Each card must have its own note with a valid ID.";

            if (Card.ValidateScheduling(card) is string error)
            {
                logger?.LogInvalidCardScheduling(card, error);
                return $"Card {card.Id} in deck \"{card.Deck.Name}\": {error}";
            }
        }

        return GetNoteValidationError(cards, logger);
    }

    private static string? GetNoteValidationError(IEnumerable<CardEntity> cards, ILogger? logger)
    {
        foreach (var card in cards)
        {
            var note = (StandardNote)card.Note;
            string deckName = card.Deck.Name;
            string? error = ValidateSide(note.FrontContent, "front", note.Id, deckName)
                ?? ValidateSide(note.BackContent, "back", note.Id, deckName);

            if (error is not null)
                return error;
        }

        return null;

        string? ValidateSide(string? content, string side, long noteId, string deckName)
        {
            try
            {
                XamlValidator.Validate(content);
                return null;
            }
            catch (Exception e) when (e is XmlException or XmlSchemaException or XamlParseException)
            {
                logger?.LogWarning(e, "Invalid rich-text content on the {Side} of note {NoteId} in deck {DeckName}",
                    side, noteId, deckName);
                return $"The {side} of note {noteId} in deck \"{deckName}\" contains rich-text content that FlashMemo can't restore.";
            }
        }
    }

    private static bool HasValidIds(IEnumerable<IEntity> entities)
    {
        var allIds = new HashSet<long>();

        foreach (var e in entities)
        {
            if (e is null) return false;

            if (e.Id <= 0 || !allIds.Add(e.Id))
                return false;
        }

        return true;
    }

    private static bool HasParentCycle(IEnumerable<Deck> decks)
    {
        foreach (var deck in decks)
        {
            var visited = new HashSet<Deck>(
                comparer);

            for (Deck? parent = deck; parent is not null; parent = parent.ParentDeck)
            {
                if (!visited.Add(parent))
                    return true;
            }
        }

        return false;
    }
}