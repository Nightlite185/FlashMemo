using System.IO;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;

namespace FlashMemo.Helpers;

internal static class XamlValidator
{
    private const string PresentationNamespace = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private const string XamlNamespace = "http://schemas.microsoft.com/winfx/2006/xaml";
    private const string XmlNamespace = "http://www.w3.org/XML/1998/namespace";
    private static readonly XmlSchemaSet schemas = LoadSchema();

    public static void Validate(string? xaml)
    {
        if (xaml is null)
            throw new XmlException("Missing note content.");

        if (string.IsNullOrWhiteSpace(xaml))
            return;

        using var text = new StringReader(xaml);
        using var reader = XmlReader.Create(text, new XmlReaderSettings
        {
            // rejects XML document type definitions (DTDs). 
            // These can declare entities that expand into text, 
            // reference external files or consume excessive memory
            DtdProcessing = DtdProcessing.Prohibit,

            // prevents the XML reader from accessing external resources, 
            // such as local files or network locations.
            XmlResolver = null
        });
        
        var doc = XDocument.Load(reader, 
            LoadOptions.PreserveWhitespace);

        if (doc.Root?.Name != XName.Get("FlowDocument", PresentationNamespace))
            throw new XmlException("Expected a FlowDocument.");

        // Namespace declarations and some XML attributes are allowed by XSD
        // automatically, so limit them before the XAML reader sees the document.
        foreach (var attribute in doc.Descendants().Attributes())
        {
            if (attribute.IsNamespaceDeclaration)
            {
                if (attribute.Value is not (PresentationNamespace or XamlNamespace or XmlNamespace))
                    throw new XmlException("Unsupported XAML namespace.");
            }

            else if (attribute.Name.Namespace != XNamespace.None &&
                     attribute.Name != XNamespace.Xml + "space" &&
                     attribute.Name != XNamespace.Xml + "lang")
            {
                throw new XmlException("Unsupported XAML attribute.");
            }
        }

        // Search the entire XML document for custom processing instructions.
        // Reject them since Note has no reason to contain them.
        if (doc.DescendantNodes().OfType<XProcessingInstruction>().Any())
            throw new XmlException("Unsupported XML processing instruction.");

        doc.Validate(schemas, null);
        XamlSerializer.FromXaml(xaml);
    }

    private static XmlSchemaSet LoadSchema()
    {
        using var stream = typeof(XamlValidator).Assembly
            .GetManifestResourceStream("FlashMemo.Helpers.RichText.xsd")
            ?? throw new InvalidOperationException("The rich-text schema is missing.");

        using var reader = XmlReader.Create(stream);
        var set = new XmlSchemaSet { XmlResolver = null };
        set.Add(PresentationNamespace, reader);
        set.Compile();
        return set;
    }
}