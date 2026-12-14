using System.Globalization;
using System.Windows.Documents;
using FlashMemo.Helpers;
using FlashMemo.Model.Persistence;
using FlashMemo.Services;
using FluentAssertions;

namespace FlashMemo.Tests.ServiceTests;

public class XamlNoteSerializerTests
{
    [Theory]
    [InlineData("", "")]
    [InlineData("front", "back")]
    [InlineData("  leading and trailing  ", "\tindented\t")]
    [InlineData("first\r\nsecond\n\nlast\n", "\nanswer\rnext")]
    [InlineData("Żółw 🐢 & \"quotes\"", "<Bold>日本語</Bold>")]
    [InlineData("<FlowDocument xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"><Paragraph>literal</Paragraph></FlowDocument>", "{Binding Value}")]
    public Task Deserialize_CreatesLoadableXamlAndPreservesLiteralText(string front, string back)
        => Helpers.RunOnSta(() =>
    {
        INoteSerializer serializer = new XamlNoteSerializer();

        var note = serializer.Deserialize(front, back);

        AssertContent(note.FrontContent, front);
        AssertContent(note.BackContent, back);
    });

    [Theory]
    [InlineData("", "")]
    [InlineData("  leading and trailing  ", "\tindented\t")]
    [InlineData("first\r\nsecond\n\n", "\nanswer\rnext ")]
    public Task Serialize_PreservesUserWhitespaceWhenTrimmingIsDisabled(string front, string back)
        => Helpers.RunOnSta(() =>
    {
        INoteSerializer serializer = new XamlNoteSerializer();
        var note = serializer.Deserialize(front, back);

        var preserved = serializer.Serialize(note.FrontContent, note.BackContent, trimSpaces: false);
        var trimmed = serializer.Serialize(note.FrontContent, note.BackContent);

        preserved.frontText.Should().Be(front.ReplaceLineEndings(Environment.NewLine));
        preserved.backText.Should().Be(back.ReplaceLineEndings(Environment.NewLine));
        trimmed.frontText.Should().Be(preserved.frontText.Trim());
        trimmed.backText.Should().Be(preserved.backText.Trim());
    });

    [Fact]
    public Task Serialize_UsesHyphensForGeneratedListMarkersAndPreservesTypedText() => Helpers.RunOnSta(() =>
    {
        const string xaml = """
            <FlowDocument xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Section>
                    <List MarkerStyle="Decimal" StartIndex="7">
                        <ListItem>
                            <Paragraph><Run Text="1. typed&#x9;&#x2022;&#x9;&#x25CB;&#x9;text"/></Paragraph>
                            <List MarkerStyle="Square"><ListItem><Paragraph>nested</Paragraph></ListItem></List>
                        </ListItem>
                        <ListItem><Paragraph>second</Paragraph></ListItem>
                    </List>
                </Section>
                <Paragraph>- typed</Paragraph>
            </FlowDocument>
            """;
        string expected = string.Join(Environment.NewLine, "- 1. typed\t\u2022\t\u25CB\ttext", "- nested", "- second", "- typed");

        var (frontText, _) = new XamlNoteSerializer().Serialize(xaml, string.Empty, trimSpaces: false);

        frontText.Should().Be(expected);
        new XamlToTextConverter().Convert(xaml, typeof(string), null!, CultureInfo.InvariantCulture)
            .Should().Be(expected);
    });

    [Fact]
    public Task Serialize_ConvertsFormattedMultilineUnicodeNotesWithoutMutatingCards() => Helpers.RunOnSta(() =>
    {
        const string front = """
            <FlowDocument xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Paragraph><Bold>Żółw 🐢</Bold><LineBreak/><Italic>line &amp; two</Italic></Paragraph>
            </FlowDocument>
            """;
        const string back = """
            <FlowDocument xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Paragraph><Run Text="Quoted &quot;answer&quot;, 日本語"/></Paragraph>
                <Paragraph>second paragraph</Paragraph>
            </FlowDocument>
            """;
        var originalNote = new StandardNote { Id = 10, FrontContent = front, BackContent = back };
        var first = new CardEntity { Id = 1, NoteId = 10, Note = originalNote };
        var second = new CardEntity { Id = 2, Note = StandardNote.CreateHashless(back, front) };

        var result = new XamlNoteSerializer().Serialize([first, second]).ToArray();

        result.Select(pair => pair.card).Should().Equal(first, second);
        var firstNote = result[0].note.Should().BeOfType<StandardNote>().Subject;
        firstNote.Should().NotBeSameAs(originalNote);
        firstNote.FrontContent.Should().Be($"Żółw 🐢{Environment.NewLine}line & two");
        firstNote.BackContent.Should().Be($"Quoted \"answer\", 日本語{Environment.NewLine}second paragraph");
        var secondNote = result[1].note.Should().BeOfType<StandardNote>().Subject;
        secondNote.FrontContent.Should().Be(firstNote.BackContent);
        secondNote.BackContent.Should().Be(firstNote.FrontContent);
        first.Note.Should().BeSameAs(originalNote);
        first.NoteId.Should().Be(10);
        originalNote.Id.Should().Be(10);
        originalNote.FrontContent.Should().Be(front);
        originalNote.BackContent.Should().Be(back);
        ((StandardNote)second.Note).FrontContent.Should().Be(back);
        ((StandardNote)second.Note).BackContent.Should().Be(front);
    });

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t\r\n ")]
    [InlineData("<FlowDocument xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"><Paragraph/></FlowDocument>")]
    public Task Serialize_BlankFieldsBecomeEmptyText(string? content) => Helpers.RunOnSta(() =>
    {
        var card = new CardEntity { Note = StandardNote.CreateHashless(content!, content!) };

        var result = new XamlNoteSerializer().Serialize([card]);

        var note = result.Should().ContainSingle().Subject.note.Should().BeOfType<StandardNote>().Subject;
        note.FrontContent.Should().BeEmpty();
        note.BackContent.Should().BeEmpty();
    });

    [Fact]
    public Task Serialize_RejectsUnsupportedNoteTypes() => Helpers.RunOnSta(() =>
    {
        var card = new CardEntity { Note = new UnsupportedNote() };

        Action serialize = () => new XamlNoteSerializer().Serialize([card]);

        serialize.Should().Throw<NotSupportedException>();
    });

    private static void AssertContent(string xaml, string expected)
    {
        var document = XamlSerializer.FromXaml(xaml);
        new TextRange(document.ContentStart, document.ContentEnd).Text
            .Should().Be(expected.ReplaceLineEndings(Environment.NewLine) + Environment.NewLine);
    }

    private sealed class UnsupportedNote : Note { }
}