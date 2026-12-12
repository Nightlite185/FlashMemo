using System.IO;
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

        return (FlowDocument)XamlReader.Load(xmlReader);
    }

    public static string GetPlainText(string? xaml, bool trimSpaces = true)
    {
        return GetPlainText(FromXaml(xaml ?? string.Empty), trimSpaces);
    }

    public static string GetPlainText(FlowDocument doc, bool trimSpaces = true)
    {
        string text = new TextRange(
            doc.ContentStart,
            doc.ContentEnd).Text;

        if (trimSpaces)
            return text.Trim();

        // WPF adds a final paragraph break to the extracted text.
        return text.EndsWith(Environment.NewLine, StringComparison.Ordinal)
            ? text[..^Environment.NewLine.Length]
            : text;
    }
}