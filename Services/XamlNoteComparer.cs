using System.Windows.Controls;
using System.Windows.Documents;
using FlashMemo.Helpers;
using FlashMemo.Model.Persistence;

namespace FlashMemo.Services;

public class XamlNoteComparer: INoteComparer
{
    /* Design tradeoff: this singleton reuses one scratch editor to normalize WPF's
    markup rewrites and editor-added properties without constructing a control per
    comparison. It is created on first normalization and must stay on the UI thread.
    Keeping the existing editor/storage avoids WebView2's browser runtime, JS bridge
    and a content-format migration. XML comparison libraries still need WPF-specific
    normalization; other document engines would add dependencies for this one check.
    Each call still parses/serializes a fresh FlowDocument, and equality remains
    structural: visually equivalent markup can still compare differently. */
    private RichTextBox? normalizationEditor;

    public bool AreEqual(Note first, Note second)
    {
        if (first is not StandardNote firstNote || second is not StandardNote secondNote)
            throw new NotSupportedException(
                $"Comparison between '{first.GetType().Name}' and '{second.GetType().Name}' is not supported yet.");

        return ContentsMatch(firstNote.FrontContent, secondNote.FrontContent)
            && ContentsMatch(firstNote.BackContent, secondNote.BackContent);
    }

    private bool ContentsMatch(string? first, string? second)
    {
        string normalized1 = NormalizeContent(first);
        string normalized2 = NormalizeContent(second);

        // Imported XAML can retain a namespace declaration on the first write.
        // Another round trip lets WPF remove it while preserving the formatted content.
        return string.Equals(normalized1, normalized2, StringComparison.Ordinal)
            || string.Equals(NormalizeContent(normalized1), NormalizeContent(normalized2), StringComparison.Ordinal);
    }

    private string NormalizeContent(string? xamlOrText)
    {
        // Retain compatibility with plain-text notes without trimming meaningful whitespace.
        if (!string.IsNullOrWhiteSpace(xamlOrText) && !xamlOrText.TrimStart().StartsWith('<'))
            return xamlOrText;

        try
        {
            // Apply the template so the scratch editor adds the same caret padding as the visible editor.
            var editor = normalizationEditor ??= new RichTextBox();
            editor.Document = XamlSerializer.FromXaml(xamlOrText ?? string.Empty);
            editor.ApplyTemplate();

            if (editor.Document.Blocks.Count == 0)
                editor.Document.Blocks.Add(new Paragraph());

            return XamlSerializer.ToXaml(editor.Document);
        }

        catch
        {
            // Keep malformed stored content intact; display/recovery is handled separately.
            return xamlOrText ?? string.Empty;
        }
    }
}