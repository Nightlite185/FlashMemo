using System.Xml.Linq;
using FlashMemo.Helpers;
using FlashMemo.Model.Persistence;

namespace FlashMemo.Services;

public interface INoteSerializer
{
    public ICollection<(CardEntity card, Note note)> Serialize(IEnumerable<CardEntity> cards);
    /// <summary>Converts plain-text note fields into stored XAML.</summary>
    public StandardNote Deserialize(string frontContent, string backContent);
}

public class XamlNoteSerializer: INoteSerializer
{
    public StandardNote Deserialize(string frontContent, string backContent)
    {
        return StandardNote.Create(
            DeserializeContent(frontContent),
            DeserializeContent(backContent));
    }

    public ICollection<(CardEntity card, Note note)> Serialize(IEnumerable<CardEntity> cards)
    {
        var pairs = new List<(CardEntity, Note)>();

        foreach(var card in cards)
        {
            if (card.Note is not StandardNote sn)
                throw new NotSupportedException(
                "Only standard notes supported at the moment.");

            var note = new StandardNote
            {
                FrontContent = XamlSerializer.GetPlainText(sn.FrontContent),
                BackContent = XamlSerializer.GetPlainText(sn.BackContent)
            };

            pairs.Add((card, note));
        };

        return pairs;
    }

    private static string DeserializeContent(string text)
    {
        XNamespace ns = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        var paragraph = new XElement(ns + "Paragraph");

        foreach (string line in text.ReplaceLineEndings("\n").Split('\n'))
        {
            if (paragraph.HasElements)
                paragraph.Add(new XElement(ns + "LineBreak"));

            // Attribute values starting with '{' need XAML's literal-text escape.
            paragraph.Add(new XElement(ns + "Run",
                new XAttribute("Text", line.StartsWith('{') ? "{}" + line : line)));
        }

        var document = new XElement(ns + "FlowDocument",
            new XAttribute(XNamespace.Xml + "space", "preserve"), paragraph);
            
        return document.ToString(SaveOptions.DisableFormatting);
    }
}