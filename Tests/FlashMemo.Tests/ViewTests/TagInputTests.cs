using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using FlashMemo.Model.Persistence;
using FlashMemo.Repositories;
using FlashMemo.Services;
using FlashMemo.View;
using FlashMemo.ViewModel;
using FlashMemo.ViewModel.Factories;
using FlashMemo.ViewModel.Other;
using FlashMemo.ViewModel.Wrappers;
using FluentAssertions;
using Moq;
using Syncfusion.Licensing;
using Syncfusion.UI.Xaml.SfToastNotification;
using Syncfusion.Windows.Controls.Input;

namespace FlashMemo.Tests.ViewTests;

[Collection("WPF")]
public class TagInputTests(WpfTestHost host)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Enter_SavesBeforePublishingAndKeepsFailedTextAvailable(bool succeeds) => host.Run(() =>
    {
        using var flow = CreateFlow();
        flow.Input.Text = "  biology  class  ";
        var completion = new TaskCompletionSource<(Tag Tag, bool alreadyExisted)>();
        flow.Repo.Setup(repo => repo.GetOrCreate(It.Is<Tag>(tag => tag.Name == "biology  class")))
            .Returns(completion.Task);

        Press(flow, Key.Enter).Handled.Should().BeTrue();

        flow.Control.IsCommitting.Should().BeTrue();
        flow.Input.IsEnabled.Should().BeFalse();
        flow.VM.SelectedTags.Should().ContainSingle();
        flow.Host.Tags.Should().ContainSingle();
        Press(flow, Key.Enter);
        flow.Repo.Verify(repo => repo.GetOrCreate(It.IsAny<Tag>()), Times.Once);

        var saved = new Tag { Id = 4, UserId = 7, Name = "biology  class" };
        if (succeeds) completion.SetResult((saved, false));
        else completion.SetException(new IOException());
        Pump();

        flow.Control.IsCommitting.Should().BeFalse();
        flow.Input.IsEnabled.Should().BeTrue();
        if (!succeeds)
        {
            flow.Input.Text.Should().Be("  biology  class  ");
            flow.Host.Tags.Should().ContainSingle();
            flow.VM.SelectedTags.Should().ContainSingle();
            Tokens(flow).Should().ContainSingle();
            flow.Dialogs.Verify(dialog => dialog.ShowError(
                It.IsAny<string>(), "Error", DialogButtons.OK), Times.Once);
            flow.Repo.Setup(repo => repo.GetOrCreate(It.IsAny<Tag>())).ReturnsAsync((saved, true));
            Press(flow, Key.Enter);
            Pump();
        }

        flow.Input.Text.Should().BeEmpty();
        flow.VM.SelectedTags.Select(tag => tag.Id).Should().Equal(1, 4);
        flow.Host.Tags.Select(tag => tag.Id).Should().Equal(1, 4);
        Tokens(flow).Should().HaveCount(2);
    });

    [Fact]
    public Task Loaded_WarnsOnceWhenInvalidStoredTagsWereHidden() => host.Run(() =>
    {
        var shown = new List<ToastOptions>();
        using (var clean = CreateFlow((_, toast) => shown.Add(toast)))
        {
            clean.Control.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            shown.Should().BeEmpty();
        }

        var legacy = new Tag { Id = 4, UserId = 7, Name = "old,tag" };
        using var flow = CreateFlow((_, toast) => shown.Add(toast), legacy);
        flow.Control.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        flow.Control.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));

        var warning = shown.Should().ContainSingle().Subject;
        warning.Message.Should().Contain("hidden from suggestions");
        warning.Severity.Should().Be(ToastSeverity.Warning);
        flow.VM.AllTags.Should().NotContain(tag => tag.Id == legacy.Id);
    });

    [Fact]
    public Task TypingAndPaste_BlockInvalidCharactersWithoutChangingTheDraft() => host.Run(() =>
    {
        using var flow = CreateFlow();
        flow.Input.Text = "draft";
        foreach (string text in new[] { "more-1", ",", "Ż", "\t", "\u007F" })
        {
            bool invalid = text != "more-1";
            var composition = new TextComposition(InputManager.Current, flow.Input, text);
            var typing = new TextCompositionEventArgs(Keyboard.PrimaryDevice, composition)
            {
                RoutedEvent = TextCompositionManager.PreviewTextInputEvent
            };
            flow.Input.RaiseEvent(typing);
            typing.Handled.Should().Be(invalid);

            var clipboard = new DataObject(DataFormats.UnicodeText, text);
            var paste = new DataObjectPastingEventArgs(clipboard, false, DataFormats.UnicodeText)
            {
                RoutedEvent = DataObject.PastingEvent
            };
            flow.Input.RaiseEvent(paste);
            paste.CommandCancelled.Should().Be(invalid);
            flow.Input.Text.Should().Be("draft");
        }
    });

    [Theory]
    [InlineData("New,tag")]
    [InlineData("Żółw")]
    [InlineData("New\u00A0")]
    public Task Enter_WhenInvalidTextReachesTheViewModel_LeavesItOpenForEditing(string text) => host.Run(() =>
    {
        using var flow = CreateFlow();
        flow.Input.Text = text;

        Press(flow, Key.Enter).Handled.Should().BeTrue();
        Pump();

        flow.Dialogs.Verify(dialog => dialog.ShowError(
            It.Is<string>(message => message.Contains("invalid characters")), "Error", DialogButtons.OK), Times.Once);
        flow.Repo.Verify(repo => repo.GetOrCreate(It.IsAny<Tag>()), Times.Never);
        flow.Input.Text.Should().Be(text);
        flow.Input.IsEnabled.Should().BeTrue();
        flow.Control.IsCommitting.Should().BeFalse();
        flow.Host.Tags.Should().ContainSingle();
        Tokens(flow).Should().ContainSingle();
    });

    [Fact]
    public Task HighlightedSuggestion_IsCommittedOnce() => host.Run(() =>
    {
        using var flow = CreateFlow();
        flow.Input.Text = "Gam";
        flow.Input.FilterSuggestions();
        flow.Input.IsSuggestionOpen = true;
        Press(flow, Key.Down);

        Press(flow, Key.Enter).Handled.Should().BeTrue();
        Pump();

        flow.Input.Text.Should().BeEmpty();
        flow.Host.Tags.Select(tag => tag.Id).Should().Equal(1, 3);
        Tokens(flow).Should().HaveCount(2);
        flow.Repo.Verify(repo => repo.GetOrCreate(It.IsAny<Tag>()), Times.Never);
        flow.Dialogs.VerifyNoOtherCalls();
    });

    [Fact]
    public Task Suggestions_CloseWhenOnlyTheAssignedTagMatches() => host.Run(() =>
    {
        var oop = new Tag { Id = 4, UserId = 7, Name = "oop" };
        using var flow = CreateFlow(null, oop);
        flow.Host.Tags = [new TagVM(oop)];
        flow.Control.Refresh();
        flow.Input.Text = "Gam";
        flow.Input.FilterSuggestions();
        flow.Input.IsSuggestionOpen = true;
        flow.Input.IsSuggestionOpen.Should().BeTrue();

        flow.Input.Text = "oo";
        flow.Input.FilterSuggestions();
        flow.Input.Suggestions.Should().BeEmpty();
        flow.Input.IsSuggestionOpen.Should().BeFalse();

        flow.Input.IsSuggestionOpen = true;
        Pump();
        flow.Input.IsSuggestionOpen.Should().BeFalse();
        Press(flow, Key.Tab).Handled.Should().BeFalse();
        flow.Input.Text.Should().Be("oo");
    });

    [Fact]
    public Task Tab_CyclesSuggestionsAndEnterCommitsTheHighlightedTag() => host.Run(() =>
    {
        using var flow = CreateFlow(null,
            new Tag { Id = 4, UserId = 7, Name = "Gamut" },
            new Tag { Id = 5, UserId = 7, Name = "Gambit" });
        flow.Input.Text = "Gam";
        flow.Input.FilterSuggestions();
        flow.Input.IsSuggestionOpen = true;
        var suggestions = flow.Input.Suggestions.Cast<TagVM>().ToArray();
        suggestions.Should().HaveCount(3);

        foreach (var tag in suggestions.Append(suggestions[0]))
        {
            Press(flow, Key.Tab).Handled.Should().BeTrue();
            flow.Input.Text.Should().Be(tag.Name);
            flow.Input.IsSuggestionOpen.Should().BeTrue();
            flow.VM.SelectedTags.Should().ContainSingle();
        }

        Press(flow, Key.Enter).Handled.Should().BeTrue();
        Pump();
        flow.VM.SelectedTags.Select(tag => tag.Id).Should().Equal(1, suggestions[0].Id);
        flow.Repo.Verify(repo => repo.GetOrCreate(It.IsAny<Tag>()), Times.Never);
    });

    [Fact]
    public Task DuplicateEnter_DoesNotAddOrRenameTheSharedTag() => host.Run(() =>
    {
        using var flow = CreateFlow();
        flow.Input.Text = " ALPHA ";

        Press(flow, Key.Enter);
        Pump();

        flow.Input.Text.Should().BeEmpty();
        flow.Host.Tags.Should().ContainSingle().Which.Name.Should().Be("Alpha");
        Tokens(flow).Should().ContainSingle();
        flow.Repo.Verify(repo => repo.GetOrCreate(It.IsAny<Tag>()), Times.Never);
    });

    [Fact]
    public Task NativeCloseButton_RemovesOnlyTheCardSelection() => host.Run(() =>
    {
        using var flow = CreateFlow();
        var token = Tokens(flow).Single();
        var button = Descendants(token).OfType<Button>().Single(item => item.Name == "TokenCloseButton");

        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump();

        flow.VM.SelectedTags.Should().BeEmpty();
        flow.Host.Tags.Should().BeEmpty();
        Tokens(flow).Should().BeEmpty();
        flow.VM.AllTags.Should().HaveCount(3);
        flow.Repo.Verify(repo => repo.Remove(It.IsAny<long>()), Times.Never);
    });

    [Fact]
    public Task Tokens_FitFullSizeLabelsInsideRoundedBorders() => host.Run(() =>
    {
        var shortTag = new Tag { Id = 4, UserId = 7, Name = "oop" };
        var longTag = new Tag { Id = 5, UserId = 7, Name = "Paradigms" };
        var deepLetters = new Tag { Id = 6, UserId = 7, Name = "quippy" };
        using var flow = CreateFlow(null, shortTag, longTag, deepLetters);
        flow.Host.Tags = [new TagVM(shortTag), new TagVM(longTag), new TagVM(deepLetters)];
        flow.Control.Refresh();
        Pump();

        var tokens = Tokens(flow);
        tokens.Select(token => token.Text).Should().Equal("oop", "Paradigms", "quippy");
        foreach (var token in tokens)
        {
            var border = (Border)token.Template.FindName("TokenBorder", token);
            var label = (TextBlock)token.Template.FindName("TokenTextBlock", token);
            var remove = (Button)token.Template.FindName("TokenCloseButton", token);
            var typeface = new Typeface(label.FontFamily, label.FontStyle, label.FontWeight, label.FontStretch);
            var text = new FormattedText(label.Text, CultureInfo.CurrentCulture, label.FlowDirection, typeface,
                label.FontSize, label.Foreground, VisualTreeHelper.GetDpi(label).PixelsPerDip);

            border.CornerRadius.TopLeft.Should().BeGreaterThan(0);
            label.FontSize.Should().Be(flow.Input.FontSize);
            label.ActualHeight.Should().BeGreaterThanOrEqualTo(text.Height);
            label.ActualWidth.Should().BeGreaterThanOrEqualTo(text.Width);
            var labelBounds = label.TransformToAncestor(border).TransformBounds(new Rect(label.RenderSize));
            var removeBounds = remove.TransformToAncestor(border).TransformBounds(new Rect(remove.RenderSize));
            labelBounds.Bottom.Should().BeLessThanOrEqualTo(border.ActualHeight - 3);
            labelBounds.Right.Should().BeLessThanOrEqualTo(removeBounds.Left);
        }
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Refresh_ReflectsNewOrRevertedDraftWithoutLosingSuggestions(bool revert) => host.Run(() =>
    {
        using var flow = CreateFlow();
        flow.Host.Tags = revert
            ? [new TagVM(new Tag { Id = 2, UserId = 7, Name = "Beta" })]
            : [];
        flow.Input.Text = "Uncommitted";

        flow.Control.Refresh();
        Pump();

        flow.Input.Text.Should().BeEmpty();
        flow.VM.SelectedTags.Select(tag => tag.Id).Should().Equal(revert ? new long[] { 2 } : []);
        flow.Host.Tags.Select(tag => tag.Id).Should().Equal(revert ? new long[] { 2 } : []);
        Tokens(flow).Should().HaveCount(revert ? 1 : 0);
        flow.VM.AllTags.Should().HaveCount(3);
    });

    private static Flow CreateFlow(
        Action<DependencyObject, ToastOptions>? showToast = null, params Tag[] storedTags)
    {
        // Register the same embedded key as the app without starting App or running migrations.
        using (var stream = typeof(App).Assembly.GetManifestResourceStream("FlashMemo.SyncfusionLicense"))
        {
            if (stream is not null)
            {
                using var reader = new StreamReader(stream);
                string key = reader.ReadToEnd().Trim();
                if (!string.IsNullOrWhiteSpace(key))
                    SyncfusionLicenseProvider.RegisterLicense(key);
            }
        }
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        Tag[] tags =
        [
            new() { Id = 1, UserId = 7, Name = "Alpha" },
            new() { Id = 2, UserId = 7, Name = "Beta" },
            new() { Id = 3, UserId = 7, Name = "Gamma" }
        ];
        var repo = new Mock<ITagRepo>(MockBehavior.Strict);
        repo.Setup(value => value.GetFromUser(7)).ReturnsAsync([.. tags, .. storedTags]);
        var tagHost = new TagHost();
        tagHost.Tags.Add(new TagVM(tags[0]));
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        dialogs.Setup(dialog => dialog.ShowError(It.IsAny<string>(), "Error", DialogButtons.OK))
            .Returns(DialogResult.OK);
        var vm = new CardTagsVMF(repo.Object, Mock.Of<IVMEventBus>(), Helpers.GetSafetyNet(dialogs.Object), dialogs.Object)
            .CreateAsync(7, tagHost).GetAwaiter().GetResult();
        var control = showToast is null ? new TagInput() : new TagInput(showToast);
        control.DataContext = vm;
        control.Width = 500;
        var input = (SfTextBoxExt)control.FindName("Input");
        var source = new HwndSource(new HwndSourceParameters("FlashMemo tag input test")
        {
            Width = 600, Height = 200, WindowStyle = unchecked((int)0x80000000)
        });
        source.RootVisual = control; // Hidden host: no visible window or desktop interaction.
        control.Measure(new Size(500, 200));
        control.Arrange(new Rect(0, 0, 500, 200));
        control.UpdateLayout();
        Pump();
        ReferenceEquals(input.SelectedItems, vm.SelectedTags).Should().BeTrue();
        return new(control, input, source, vm, tagHost, repo, dialogs);
    }

    private static KeyEventArgs Press(Flow flow, Key key)
    {
        var args = new KeyEventArgs(Keyboard.PrimaryDevice, flow.Source, Environment.TickCount, key)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent
        };
        flow.Input.RaiseEvent(args);
        return args;
    }

    private static TokenItem[] Tokens(Flow flow) => Descendants(flow.Input).OfType<TokenItem>().ToArray();

    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            yield return child;
            foreach (var descendant in Descendants(child))
                yield return descendant;
        }
    }

    private static void Pump()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,
            (Action)(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }

    private sealed class TagHost : ICardTagsVMHost
    {
        public List<TagVM> Tags { get; set; } = [];
    }

    private sealed record Flow(TagInput Control, SfTextBoxExt Input, HwndSource Source,
        CardTagsVM VM, TagHost Host, Mock<ITagRepo> Repo, Mock<IDialogService> Dialogs) : IDisposable
    {
        public void Dispose() => Source.Dispose();
    }
}