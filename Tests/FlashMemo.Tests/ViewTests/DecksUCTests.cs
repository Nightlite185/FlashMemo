using System.Collections.ObjectModel;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using FlashMemo.Helpers;
using FlashMemo.Model.Persistence;
using FlashMemo.Repositories;
using FlashMemo.Services;
using FlashMemo.View;
using FlashMemo.ViewModel.Bases;
using FlashMemo.ViewModel.Factories;
using FlashMemo.ViewModel.Other;
using FlashMemo.ViewModel.Popups;
using FlashMemo.ViewModel.Windows;
using FlashMemo.ViewModel.Wrappers;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Syncfusion.Licensing;
using Syncfusion.UI.Xaml.SfToastNotification;
using Syncfusion.UI.Xaml.TreeView;
using Syncfusion.UI.Xaml.TreeView.Engine;
using SfTreeViewItem = Syncfusion.UI.Xaml.TreeView.TreeViewItem;

namespace FlashMemo.Tests.ViewTests;

[Collection("WPF")]
public class DecksUCTests(WpfTestHost host)
{
    private const string SyncfusionLicenseResource = "FlashMemo.SyncfusionLicense";

    [DeckScrollFact]
    public Task DeckTree_MouseWheelAnimatesTheExistingScrollViewer() => host.Run(() =>
    {
        using var license = typeof(App).Assembly.GetManifestResourceStream(SyncfusionLicenseResource)!;
        using var reader = new StreamReader(license);
        SyncfusionLicenseProvider.RegisterLicense(reader.ReadToEnd().Trim());

        var (view, vm, _) = CreateView();
        for (int id = 3; id <= 60; id++)
            vm.DeckTree.Add(new DeckNode(new Deck { Id = id, UserId = 1, Name = $"Deck {id}" }, []));

        Layout(view);
        var viewer = Descendants(Tree(view)).OfType<ScrollViewer>().First(candidate => candidate.ScrollableHeight > 0);
        var row = Descendants(viewer).OfType<SfTreeViewItem>().First();
        var offsets = new List<double>();
        viewer.ScrollChanged += (_, e) =>
        {
            if (e.VerticalChange != 0)
                offsets.Add(e.VerticalOffset);
        };

        for (int i = 0; i < 2; i++)
        {
            var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120)
            {
                RoutedEvent = Mouse.PreviewMouseWheelEvent
            };
            row.RaiseEvent(wheel);
            wheel.Handled.Should().BeTrue();
        }
        WpfTestHost.WaitForScrollAnimation();

        offsets.Count.Should().BeGreaterThan(1);
        viewer.VerticalOffset.Should().BeApproximately(96, 1);
    });

    private sealed class DeckScrollFactAttribute : FactAttribute
    {
        public DeckScrollFactAttribute()
        {
            if (typeof(App).Assembly.GetManifestResourceInfo(SyncfusionLicenseResource) is null)
                Skip = "The animated tree requires a Syncfusion license to run headlessly.";
            else if (!SystemParameters.ClientAreaAnimation)
                Skip = "Windows animations are disabled.";
        }
    }

    [Theory]
    [InlineData(null, 2, 0, "Successfully exported 2 cards.")]
    [InlineData(FileFormat.csv, 1, 1, "Imported 1 out of 1 card.")]
    [InlineData(FileFormat.txt, 2, 2, "Imported 2 out of 2 cards.")]
    [InlineData(FileFormat.csv, 2, 3, "Imported 2 out of 3 cards. Skipped 1 with a blank front or back.")]
    [InlineData(FileFormat.txt, 0, 2, "Imported 0 out of 2 cards. Skipped 2 with a blank front or back.")]
    [InlineData(null, 0, 0, null)]
    [InlineData(FileFormat.csv, 0, 0, null)]
    [InlineData(FileFormat.txt, 0, 0, null)]
    [InlineData(null, null, 0, null)]
    [InlineData(FileFormat.csv, null, 0, null)]
    [InlineData(FileFormat.txt, null, 0, null)]
    public Task TransferCompletion_ShowsToastOnlyAfterSuccessfulDismissal(
        FileFormat? importFormat, int? count, int totalRows, string? message)
        => host.Run(() =>
    {
        var shown = new List<ToastOptions>();
        var closed = new List<string>();
        var importer = new Mock<IImportService>(MockBehavior.Strict);
        var bus = new VMEventBus();
        var builder = new Mock<IDeckTreeBuilder>(MockBehavior.Strict);
        var initialDeck = new DeckNode(new Deck { Id = 1, UserId = 1, Name = "First" }, []);
        var refreshedDeck = new DeckNode(new Deck { Id = 1, UserId = 1, Name = "First" }, []);
        builder.SetupSequence(service => service.BuildCountedAsync(1))
            .ReturnsAsync(new[] { initialDeck })
            .ReturnsAsync(new[] { refreshedDeck });
        var view = new DecksUC((sender, options) =>
        {
            var content = (ContentControl)((DecksUC)sender).FindName("PopupContent");
            content.Content.Should().BeNull();
            ((Grid)content.Parent).Visibility.Should().Be(Visibility.Collapsed);
            shown.Add(options);
        }, id =>
        {
            closed.Add(id);
            return true;
        });
        var (_, vm, _) = CreateView(view: view, importVMF: new ImportVMF(importer.Object, bus, Mock.Of<ILastSessionService>()),
            decksBuilder: builder.Object, bus: bus);
        vm.InitAsync().GetAwaiter().GetResult();
        builder.Invocations.Clear();

        UseActiveWindowConditions(view);
        Layout(view);
        view.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        view.Dispatcher.Invoke(() => { }, DispatcherPriority.DataBind);
        FocusBoundaryBehavior.GetIsActive(view).Should().BeTrue();
        try
        {
            PopupVMBase popup;
            if (importFormat is FileFormat format)
            {
                ImportResult? result = count is int importedCount ? new ImportResult(importedCount, totalRows) : null;
                var deck = vm.DeckTree[0];
                vm.SelectedDecks.Add(deck);
                var row = Descendants(Tree(view)).OfType<Grid>()
                    .Single(grid => ReferenceEquals(grid.DataContext, deck) && grid.ContextMenu is not null);
                var importMenu = row.ContextMenu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Import"));
                BindingOperations.GetBinding(importMenu, MenuItem.CommandProperty).Path.Path
                    .Should().Be($"DataContext.{nameof(vm.ShowImportMenuCommand)}");
                vm.ShowImportMenuCommand.Execute(null);
                var importPopup = vm.CurrentPopup.Should().BeOfType<ImportVM>().Subject;
                importPopup.TargetDeckName.Should().Be(deck.Name);
                importPopup.Format = format;
                importPopup.MyPath = $"cards.{format}";
                if (format == FileFormat.csv)
                {
                    importer.Setup(service => service.TryImportCsvAsync("cards.csv", deck)).ReturnsAsync(result).Verifiable();
                }
                else
                {
                    importPopup.FieldSeparator = "::";
                    importPopup.NoteSep = NoteSeparator.Tab;
                    importer.Setup(service => service.TryImportTxtAsync("cards.txt", "::", NoteSeparator.Tab, deck))
                        .ReturnsAsync(result).Verifiable();
                }
                popup = importPopup;
            }
            else
            {
                var exporter = new Mock<IExportService>(MockBehavior.Strict);
                var exportPopup = new ExportVM(1, exporter.Object, () => vm.CurrentPopup = null,
                    [], [], Path.Combine(Path.GetTempPath(), "export.txt"));
                exporter.Setup(service => service.TryExportTxtAsync(exportPopup.MyPath, 1, It.IsAny<ICollection<long>>(), " - ", '\n'))
                    .ReturnsAsync(count);
                vm.CurrentPopup = exportPopup;
                popup = exportPopup;
            }
            view.Dispatcher.Invoke(() => { }, DispatcherPriority.DataBind);
            FocusBoundaryBehavior.GetIsActive(view).Should().BeFalse();

            popup.ConfirmCommand.ExecuteAsync(null).GetAwaiter().GetResult();
            view.Dispatcher.Invoke(() => { }, DispatcherPriority.DataBind);
            importer.Verify();
            importer.VerifyNoOtherCalls();
            bool importedCards = importFormat.HasValue && count > 0;
            builder.Verify(service => service.BuildCountedAsync(1), importedCards ? Times.Once() : Times.Never());
            if (importedCards)
                vm.DeckTree.Should().Equal(refreshedDeck);
            shown.Should().BeEmpty();
            var pendingToast = view.ToastController.PendingToast;

            if (message is null)
            {
                vm.CurrentPopup.Should().BeSameAs(popup);
                FocusBoundaryBehavior.GetIsActive(view).Should().BeFalse();
                pendingToast.Should().BeNull();
                return;
            }

            vm.CurrentPopup.Should().BeNull();
            FocusBoundaryBehavior.GetIsActive(view).Should().BeTrue();
            // Run the queued callback before rendering in the headless test host.
            pendingToast.Should().NotBeNull();
            pendingToast!.Priority.Should().Be(DispatcherPriority.Loaded);
            pendingToast.Priority = DispatcherPriority.DataBind;
            pendingToast.Wait(TimeSpan.FromSeconds(1)).Should().Be(DispatcherOperationStatus.Completed);
            pendingToast.Task.GetAwaiter().GetResult();

            var toast = shown.Should().ContainSingle().Subject;
            toast.Message.Should().Be(message);
            toast.Mode.Should().Be(ToastMode.Window);
            toast.Placement.Should().Be(ToastPlacement.BottomRight);
            toast.Duration.Should().Be(TimeSpan.FromSeconds(3));
            toast.CloseAnimationType.Should().Be(ToastAnimation.FadeOut);
            toast.ShowCloseButton.Should().BeFalse();
            toast.ShowActionButtons.Should().BeFalse();

            view.DataContext = null;
            closed.Should().ContainSingle().Which.Should().Be(toast.Id);
        }
        finally
        {
            view.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
            vm.OnClosed();
        }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task InvalidTransferPopup_DoesNotMarkTheDecksViewInvalid(bool isImport) => host.Run(() =>
    {
        var (view, vm, _) = CreateView();
        try
        {
            UseActiveWindowConditions(view);
            view.Dispatcher.Invoke(() => { }, DispatcherPriority.DataBind);
            FocusBoundaryBehavior.GetIsActive(view).Should().BeTrue();

            ImportExportVMBase transfer = isImport
                ? new ImportVM(() => { }, Mock.Of<IImportService>(), vm.DeckTree[0], new VMEventBus(), "")
                : new ExportVM(1, Mock.Of<IExportService>(), () => { }, [], [], "");
            transfer.Validate().Should().BeFalse();
            vm.CurrentPopup = transfer;
            view.Dispatcher.Invoke(() => { }, DispatcherPriority.DataBind);
            var popup = (ContentControl)view.FindName("PopupContent");
            FocusBoundaryBehavior.GetIsActive(view).Should().BeFalse();

            popup.Content.Should().BeSameAs(transfer);
            popup.Parent.Should().BeOfType<Grid>().Which.Visibility.Should().Be(Visibility.Visible);
            Validation.GetHasError(popup).Should().BeFalse();
            Validation.GetHasError(popup.Parent).Should().BeFalse();
            Validation.GetHasError(view).Should().BeFalse();
        }
        finally
        {
            vm.OnClosed();
        }
    });

    [Fact]
    public Task Tree_AllowsDraggingAndReceivingDrops() => host.Run(() =>
    {
        var (view, vm, _) = CreateView();
        var tree = Tree(view);

        tree.AllowDragging.Should().BeTrue();
        tree.AllowDrop.Should().BeTrue();
        tree.SelectedItems.Should().BeSameAs(vm.SelectedDecks);
    });

    [Theory]
    [InlineData(Key.Enter)]
    [InlineData(Key.Space)]
    public Task Tree_ReviewShortcutStartsReviewForTheCurrentDeck(Key key) => host.Run(() =>
    {
        var (view, vm, _) = CreateView();
        var tree = Tree(view);
        var first = vm.DeckTree[0];
        var current = vm.DeckTree[1];
        vm.SelectedDecks.Add(first);
        vm.SelectedDecks.Add(current);
        tree.CurrentItem = current;
        var reviewRequests = new List<IDeckMeta>();
        vm.OnReviewNavRequest += deck =>
        {
            reviewRequests.Add(deck);
            return Task.CompletedTask;
        };
        using var source = new HwndSource(new HwndSourceParameters("FlashMemo deck keyboard test")
        {
            Width = 1, Height = 1, WindowStyle = unchecked((int)0x80000000)
        });
        var args = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent
        };

        tree.RaiseEvent(args);

        args.Handled.Should().BeTrue();
        reviewRequests.Should().ContainSingle().Which.Should().BeSameAs(current);
    });

    [Fact]
    public Task Tree_DeleteShortcutUsesConfirmationForTheSelectedDecks() => host.Run(() =>
    {
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        dialogs.Setup(service => service.ShowWarning(It.IsAny<string>(), "Delete decks?", DialogButtons.YesNo))
            .Returns(DialogResult.No);
        var options = new Mock<IUserOptionsService>(MockBehavior.Strict);
        options.Setup(service => service.GetFromUser(1)).ReturnsAsync(UserOptions.CreateDefault());
        var (view, vm, repo) = CreateView(dialogs: dialogs.Object, options: options.Object);
        vm.SelectedDecks.Add(vm.DeckTree[0]);
        vm.SelectedDecks.Add(vm.DeckTree[1]);
        using var source = new HwndSource(new HwndSourceParameters("FlashMemo deck delete test")
        {
            Width = 1, Height = 1, WindowStyle = unchecked((int)0x80000000)
        });
        var args = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, Key.Delete)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent
        };

        Tree(view).RaiseEvent(args);

        args.Handled.Should().BeTrue();
        dialogs.Verify(service => service.ShowWarning(It.IsAny<string>(), "Delete decks?", DialogButtons.YesNo), Times.Once);
        vm.SelectedDecks.Should().Equal(vm.DeckTree);
        repo.VerifyNoOtherCalls();
    });

    [Fact]
    public Task Tree_DeleteInTheRenameBoxDoesNotDeleteTheDeck() => host.Run(() =>
    {
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        var options = new Mock<IUserOptionsService>(MockBehavior.Strict);
        var (view, vm, repo) = CreateView(dialogs: dialogs.Object, options: options.Object);
        var deck = vm.DeckTree[0];
        vm.SelectedDecks.Add(deck);
        deck.BeginRenameCommand.Execute(null);
        Layout(view);
        var renameBox = Descendants(Tree(view)).OfType<TextBox>()
            .Single(box => ReferenceEquals(box.DataContext, deck));

        using var source = new HwndSource(new HwndSourceParameters("FlashMemo deck rename test")
        {
            Width = 1, Height = 1, WindowStyle = unchecked((int)0x80000000)
        });
        var args = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, Key.Delete)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent
        };
        renameBox.RaiseEvent(args);

        args.Handled.Should().BeFalse();
        deck.IsRenaming.Should().BeTrue();
        vm.SelectedDecks.Should().Equal(deck);
        options.VerifyNoOtherCalls();
        dialogs.VerifyNoOtherCalls();
        repo.VerifyNoOtherCalls();
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task RightClick_PreservesSelectedRowsOrSelectsOnlyTheUnselectedTarget(bool targetAlreadySelected)
        => host.Run(() =>
    {
        var (view, vm, repo) = CreateView();
        var first = vm.DeckTree[0];
        var second = vm.DeckTree[1];
        var other = new DeckNode(new Deck { Id = 3, UserId = 1, Name = "Other" }, []);
        vm.DeckTree.Add(other);
        vm.SelectedDecks.Add(first);
        vm.SelectedDecks.Add(second);
        Layout(view);
        var target = targetAlreadySelected ? first : other;
        var row = Descendants(Tree(view)).OfType<Grid>()
            .Single(grid => ReferenceEquals(grid.DataContext, target) && grid.ContextMenu is not null);

        row.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Right)
        {
            RoutedEvent = UIElement.PreviewMouseRightButtonDownEvent
        });

        if (targetAlreadySelected)
            vm.SelectedDecks.Should().Equal(first, second);
        else
            vm.SelectedDecks.Should().Equal(other);
        repo.VerifyNoOtherCalls();
    });

    [Fact]
    public Task NativeDrop_ReparentsRootAndPersistsItOnce() => host.Run(() =>
    {
        var (view, vm, repo) = CreateView();
        var tree = Tree(view);
        DeckNode deck = vm.DeckTree[0];
        DeckNode parent = vm.DeckTree[1];

        Drop(tree, tree.Nodes[0], targetRow: 1);

        vm.DeckTree.Should().Equal(parent);
        parent.Children.Should().Equal(deck);
        deck.Parent.Should().BeSameAs(parent);
        parent.IsExpanded.Should().BeTrue();
        repo.Verify(r => r.SaveEditedDeck(It.Is<Deck>(d =>
            d.Id == deck.Id && d.ParentDeckId == parent.Id)), Times.Once);
        repo.VerifyNoOtherCalls();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task RoutedDrop_OnDeckRow_ReparentsAndSavesOnlyOnce(bool fromRowContent) => host.Run(() =>
    {
        var (view, vm, repo) = CreateView();
        var tree = Tree(view);
        DeckNode deck = vm.DeckTree[0];
        DeckNode parent = vm.DeckTree[1];
        var row = Descendants(tree).OfType<SfTreeViewItem>().ElementAt(1);
        row.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        var point = row.TranslatePoint(new Point(row.ActualWidth / 2, row.ActualHeight / 2), tree);
        var args = CreateDragArgs(tree, tree.Nodes[0], tree, point);
        args.RoutedEvent = UIElement.DropEvent;

        UIElement source = fromRowContent ? Descendants(row).OfType<TextBlock>().First() : row;
        source.RaiseEvent(args);

        deck.Parent.Should().BeSameAs(parent);
        vm.DeckTree.Should().Equal(parent);
        parent.Children.Should().Equal(deck);
        repo.Verify(r => r.SaveEditedDeck(It.Is<Deck>(d =>
            d.Id == deck.Id && d.ParentDeckId == parent.Id)), Times.Once);
        repo.VerifyNoOtherCalls();
    });

    [Fact]
    public Task NativeDrop_OnEmptySpace_MovesChildBackToRoot() => host.Run(() =>
    {
        var (view, vm, repo) = CreateView();
        var tree = Tree(view);
        DeckNode parent = vm.DeckTree[0];
        DeckNode child = new(new Deck { Id = 3, UserId = 1, Name = "Child" }, []);
        parent.AddChild(child);
        parent.IsExpanded = true;
        Layout(view);

        Drop(tree, tree.Nodes[0].ChildNodes[0], targetRow: -1);

        parent.Children.Should().BeEmpty();
        child.Parent.Should().BeNull();
        vm.DeckTree.Should().Contain(child);
        repo.Verify(r => r.SaveEditedDeck(It.Is<Deck>(d =>
            d.Id == child.Id && d.ParentDeckId == null)), Times.Once);
        repo.VerifyNoOtherCalls();
    });

    [Fact]
    public Task RoutedDrop_BelowDecks_MovesChildSubtreeToRootAndPersistsNullParent() => host.Run(() =>
    {
        var (view, vm, repo) = CreateView();
        var tree = Tree(view);
        DeckNode parent = vm.DeckTree[0];
        DeckNode child = new(new Deck { Id = 3, UserId = 1, Name = "Child" }, []);
        DeckNode grandchild = new(new Deck { Id = 4, UserId = 1, Name = "Grandchild" }, []);
        parent.AddChild(child);
        child.AddChild(grandchild);
        parent.IsExpanded = true;
        Layout(view);
        var emptyPoint = new Point(tree.ActualWidth / 2, tree.ActualHeight - 8);
        tree.GetNodeAt(emptyPoint).Should().BeNull();
        var args = CreateDragArgs(tree, tree.Nodes[0].ChildNodes[0], tree, emptyPoint);
        args.RoutedEvent = UIElement.DropEvent;
        args.GetPosition(tree).Should().Be(emptyPoint);

        tree.RaiseEvent(args);

        parent.Children.Should().BeEmpty();
        child.Parent.Should().BeNull();
        vm.DeckTree.Should().ContainSingle(deck => ReferenceEquals(deck, child));
        child.Children.Should().Equal(grandchild);
        grandchild.Parent.Should().BeSameAs(child);
        repo.Verify(r => r.SaveEditedDeck(It.Is<Deck>(d =>
            d.Id == child.Id && d.ParentDeckId == null)), Times.Once);
        repo.VerifyNoOtherCalls();
    });

    [Fact]
    public Task RoutedDrop_BelowDecks_WhenAlreadyRoot_DoesNotDuplicateOrSave() => host.Run(() =>
    {
        var (view, vm, repo) = CreateView();
        var tree = Tree(view);
        DeckNode deck = vm.DeckTree[0];
        var args = CreateDragArgs(tree, tree.Nodes[0], tree,
            new Point(tree.ActualWidth / 2, tree.ActualHeight - 8));
        args.RoutedEvent = UIElement.DropEvent;

        tree.RaiseEvent(args);

        deck.Parent.Should().BeNull();
        vm.DeckTree.Should().HaveCount(2);
        vm.DeckTree.Should().ContainSingle(root => ReferenceEquals(root, deck));
        repo.VerifyNoOtherCalls();
    });

    [Fact]
    public Task RoutedDrop_BelowDecks_FromAnotherTree_IsIgnored() => host.Run(() =>
    {
        var (view, vm, repo) = CreateView();
        var tree = Tree(view);
        DeckNode parent = vm.DeckTree[0];
        DeckNode child = new(new Deck { Id = 3, UserId = 1, Name = "Child" }, []);
        parent.AddChild(child);
        parent.IsExpanded = true;
        Layout(view);
        var args = CreateDragArgs(tree, tree.Nodes[0].ChildNodes[0], new SfTreeView(),
            new Point(tree.ActualWidth / 2, tree.ActualHeight - 8));
        args.RoutedEvent = UIElement.DropEvent;

        tree.RaiseEvent(args);

        child.Parent.Should().BeSameAs(parent);
        parent.Children.Should().Equal(child);
        vm.DeckTree.Should().HaveCount(2);
        repo.VerifyNoOtherCalls();
    });

    [Fact]
    public Task NativeDrop_OnDescendant_RejectsCycleWithoutSaving() => host.Run(() =>
    {
        var (view, vm, repo) = CreateView();
        var tree = Tree(view);
        DeckNode parent = vm.DeckTree[0];
        DeckNode child = new(new Deck { Id = 3, UserId = 1, Name = "Child" }, []);
        parent.AddChild(child);
        parent.IsExpanded = true;
        Layout(view);

        Drop(tree, tree.Nodes[0], targetRow: 1);

        parent.Parent.Should().BeNull();
        parent.Children.Should().Equal(child);
        child.Parent.Should().BeSameAs(parent);
        vm.DeckTree.Should().HaveCount(2);
        repo.VerifyNoOtherCalls();
    });

    [Fact]
    public Task NativeDrop_FromAnotherTree_IsIgnored() => host.Run(() =>
    {
        var (view, vm, repo) = CreateView();
        var tree = Tree(view);

        Drop(tree, tree.Nodes[0], targetRow: 1, source: new SfTreeView());

        vm.DeckTree.Should().HaveCount(2);
        vm.DeckTree.Should().OnlyContain(deck => deck.Parent == null && deck.Children.Count == 0);
        repo.VerifyNoOtherCalls();
    });

    [Fact]
    public Task LoadedRow_UsesSubtleHoverAndKeepsSelectionColour() => host.Run(() =>
    {
        var (view, _, _) = CreateView();
        var tree = Tree(view);
        SfTreeViewItem row = Descendants(tree).OfType<SfTreeViewItem>().First();
        row.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        var hover = (Border)row.Template.FindName("PART_HoverBorder", row);

        ((SolidColorBrush)hover.Background).Color.Should().Be(Color.FromRgb(42, 42, 42));
        ((SolidColorBrush)tree.SelectionBackgroundColor).Color.Should().Be(Color.FromArgb(64, 42, 130, 218));
    });

    [Fact]
    public Task DragPreview_IsCompactTranslucentIconWithoutCounters() => host.Run(() =>
    {
        var (view, _, _) = CreateView();
        var preview = (FrameworkElement)Tree(view).DragPreviewTemplate.LoadContent();
        preview.Measure(new Size(900, 600));
        preview.Arrange(new Rect(preview.DesiredSize));
        var outline = Descendants(preview).OfType<System.Windows.Shapes.Rectangle>().Single();

        preview.ActualWidth.Should().BeLessThan(50);
        preview.ActualHeight.Should().BeLessThan(50);
        Descendants(preview).OfType<TextBlock>().Should().BeEmpty();
        ((SolidColorBrush)outline.Fill).Color.A.Should().BeInRange((byte)1, (byte)127);
        outline.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        outline.HasAnimatedProperties.Should().BeTrue();
    });

    [Fact]
    public Task Expander_UsesHandCursorAndRotatesWhenExpanded() => host.Run(() =>
    {
        var (view, vm, _) = CreateView();
        vm.DeckTree[0].AddChild(new(new Deck { Id = 3, UserId = 1, Name = "Child" }, []));
        Layout(view);
        var tree = Tree(view);
        var row = Descendants(tree).OfType<SfTreeViewItem>().First();
        var expander = (ContentControl)row.Template.FindName("PART_ExpanderView", row);
        var glyph = Descendants(expander).OfType<System.Windows.Shapes.Path>().Single();

        Descendants(expander).OfType<Grid>().Should().Contain(grid => grid.Cursor == Cursors.Hand);
        ((SolidColorBrush)glyph.Stroke).Color.Should().Be(Color.FromRgb(154, 165, 177));
        glyph.RenderTransform.Value.IsIdentity.Should().BeTrue();

        tree.Nodes[0].IsExpanded = true;
        Layout(view);

        glyph.RenderTransform.Should().BeOfType<RotateTransform>().Subject.Angle.Should().Be(90);
        vm.DeckTree[0].IsExpanded.Should().BeTrue();
    });

    [Fact]
    public Task ActiveDropTarget_UsesHoverColourAndReturnsToNormalState() => host.Run(() =>
    {
        var (view, _, _) = CreateView();
        var row = Descendants(Tree(view)).OfType<SfTreeViewItem>().First();
        row.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        var background = (Border)row.Template.FindName("BorderContent", row);
        var expander = (ContentControl)row.Template.FindName("PART_ExpanderView", row);

        VisualStateManager.GoToState(row, "DropAsChild", false).Should().BeTrue();
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Render);

        ((SolidColorBrush)background.Background).Color.Should().Be(Color.FromRgb(42, 42, 42));
        ((SolidColorBrush)background.BorderBrush).Color.Should().Be(Color.FromRgb(42, 42, 42));
        ((SolidColorBrush)expander.Background).Color.Should().Be(Color.FromRgb(42, 42, 42));

        VisualStateManager.GoToState(row, "Normal", false).Should().BeTrue();
        var root = (FrameworkElement)row.Template.FindName("ROOT", row);
        VisualStateManager.GetVisualStateGroups(root).OfType<VisualStateGroup>()
            .Single(group => group.Name == "DropStates").CurrentState.Name.Should().Be("Normal");
    });

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task Heatmap_IsVisibleOnlyWhenEnabledAndLoaded(bool enabled, bool loadFails) => host.Run(() =>
    {
        var options = new Mock<IUserOptionsService>(MockBehavior.Strict);
        options.Setup(service => service.GetFromUser(1))
            .ReturnsAsync(UserOptions.CreateDefault() with { ShowHeatmap = enabled });
        var activity = new Mock<IActivityVMBuilder>(MockBehavior.Strict);
        if (loadFails)
            activity.Setup(service => service.BuildWeeks(1, It.IsAny<int>())).ThrowsAsync(new IOException());
        else
            activity.Setup(service => service.BuildWeeks(1, It.IsAny<int>()))
                .ReturnsAsync(Array.Empty<ActivityWeekVM>());
        var dialogs = new Mock<IDialogService>(MockBehavior.Strict);
        dialogs.Setup(service => service.ShowError(It.IsAny<string>(), "Error", DialogButtons.RetryCancel))
            .Returns(DialogResult.Cancel);
        var factory = new HeatmapVMF(activity.Object, options.Object, new VMEventBus(),
            Helpers.GetSafetyNet(dialogs.Object));
        var heatmap = factory.CreateAsync(1).GetAwaiter().GetResult();
        var (view, vm, _) = CreateView(heatmap);

        var border = Descendants(view).OfType<Border>().Single(element =>
            BindingOperations.GetBinding(element, UIElement.VisibilityProperty)?.Path.Path == "Heatmap.Visibility");

        vm.Heatmap.Should().BeSameAs(heatmap);
        border.Visibility.Should().Be(enabled && !loadFails ? Visibility.Visible : Visibility.Collapsed);
        heatmap.OnClosed();
    });

    private static (DecksUC View, DecksVM VM, Mock<IDeckRepo> Repo) CreateView(HeatmapVM? heatmap = null,
        DecksUC? view = null, ImportVMF? importVMF = null, IDeckTreeBuilder? decksBuilder = null, IVMEventBus? bus = null,
        IDialogService? dialogs = null, IUserOptionsService? options = null)
    {
        var repo = new Mock<IDeckRepo>(MockBehavior.Strict);
        repo.Setup(r => r.SaveEditedDeck(It.IsAny<Deck>())).Returns(Task.CompletedTask);
        bus ??= new VMEventBus();
        heatmap ??= new HeatmapVM(null!, null!, bus, 1,
            Helpers.GetSafetyNet());
        var vm = new DecksVM(repo.Object, decksBuilder!, heatmap, null!, options!, 1, bus, null!,
            NullLogger<DecksVM>.Instance, dialogs ?? Mock.Of<IDialogService>(), null!, Helpers.GetSafetyNet(), Helpers.GetMapper(), importVMF!);
        vm.DeckTree.Add(new(new Deck { Id = 1, UserId = 1, Name = "First" }, []));
        vm.DeckTree.Add(new(new Deck { Id = 2, UserId = 1, Name = "Second" }, []));
        view ??= new DecksUC();
        view.DataContext = vm;
        Layout(view);
        return (view, vm, repo);
    }

    private static void UseActiveWindowConditions(DecksUC view)
    {
        var activationStyles = new ResourceDictionary
        {
            Source = new Uri("/FlashMemo;component/View/ViewActivationStyles.xaml", UriKind.Relative)
        };
        var activationStyle = (Style)activationStyles["ViewActivationStyle"];
        var conditions = activationStyle.Triggers.OfType<MultiDataTrigger>().Single().Conditions;
        // Supply the two window conditions in the headless host and exercise the real popup binding.
        foreach (var condition in conditions)
        {
            if (condition.Binding is Binding { Path.Path: nameof(Window.IsActive) or nameof(UIElement.IsVisible) })
                condition.Binding = new Binding { Source = true };
        }
        view.Resources.MergedDictionaries.Add(activationStyles);
    }

    private static SfTreeView Tree(DecksUC view) => (SfTreeView)view.FindName("DeckTree");

    private static void Layout(FrameworkElement view)
    {
        view.Measure(new Size(900, 600));
        view.Arrange(new Rect(0, 0, 900, 600));
        view.UpdateLayout();
    }

    private static void Drop(SfTreeView tree, TreeViewNode dragged, int targetRow, SfTreeView? source = null)
    {
        var args = CreateDragArgs(tree, dragged, source ?? tree, new Point(100, 80));
        var controller = new TestDropController();
        tree.DragDropController = controller;
        controller.Drop(args, targetRow);
    }

    private static DragEventArgs CreateDragArgs(SfTreeView tree, TreeViewNode dragged, SfTreeView source, Point point)
    {
        var data = new DataObject();
        data.SetData("Source", source);
        data.SetData("Nodes", new ObservableCollection<TreeViewNode> { dragged });
        // WPF exposes no public constructor for synthetic drag events. Exercise
        // Syncfusion's real drop controller with its documented data format.
        var constructor = typeof(DragEventArgs).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic)
            .Single(c => c.GetParameters().Length == 5);
        return (DragEventArgs)constructor.Invoke(
            [data, DragDropKeyStates.LeftMouseButton, DragDropEffects.Move, tree, point]);
    }

    private sealed class TestDropController : TreeViewDragDropController
    {
        public void Drop(DragEventArgs args, int row) => ProcessOnDrop(args, row);
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }
}