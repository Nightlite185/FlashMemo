using System.IO;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Xml;

namespace FlashMemo.Helpers;

public static class XamlSerializer
{
    public static string ToXaml(FlowDocument doc)
    {
        return XamlWriter.Save(doc);
    }

    public static FlowDocument FromXaml(string xaml)
    {
        if (string.IsNullOrWhiteSpace(xaml))
            return new FlowDocument();

        using var stringReader = new StringReader(xaml);
        using var xmlReader = XmlReader.Create(stringReader);

        return (FlowDocument)XamlReader.Load(xmlReader, useRestrictiveXamlReader: true);
    }

    public static string GetPlainText(string? xaml, bool trimSpaces = true)
    {
        var document = FromXaml(xaml ?? string.Empty);
        return TrimPlainText(GetTextWithHyphenListMarkers(document), trimSpaces);
    }

    public static string GetPlainText(FlowDocument doc, bool trimSpaces = true)
    {
        string text = new TextRange(
            doc.ContentStart,
            doc.ContentEnd).Text;
        return TrimPlainText(text, trimSpaces);
    }

    private static string GetTextWithHyphenListMarkers(FlowDocument tempDoc)
    {
        var lists = FindLists(tempDoc).ToArray();
        var range = new TextRange(tempDoc.ContentStart, tempDoc.ContentEnd);
        if (lists.Length == 0) return range.Text;

        // WPF emits a single character and a tab for both styles. Comparing the
        // two readings identifies generated markers while preserving typed bullets and tabs.
        foreach (var list in lists)
            list.MarkerStyle = TextMarkerStyle.Disc;
        string discText = range.Text;

        foreach (var list in lists)
            list.MarkerStyle = TextMarkerStyle.Circle;
        string circleText = range.Text;

        char[] result = discText.ToCharArray();
        for (int i = 0; i < result.Length; i++)
        {
            if (discText[i] == circleText[i]) continue;
            result[i] = '-';
            result[i + 1] = ' ';
        }

        return new string(result);
    }

    private static IEnumerable<List> FindLists(DependencyObject element)
    {
        if (element is List list)
            yield return list;

        foreach (var child in LogicalTreeHelper.GetChildren(element).OfType<TextElement>())
            foreach (var nestedList in FindLists(child))
                yield return nestedList;
    }

    private static string TrimPlainText(string text, bool trimSpaces)
    {
        if (trimSpaces)
            return text.Trim();

        // WPF adds a final paragraph break to the extracted text.
        return text.EndsWith(Environment.NewLine, StringComparison.Ordinal)
            ? text[..^Environment.NewLine.Length]
            : text;
    }
}