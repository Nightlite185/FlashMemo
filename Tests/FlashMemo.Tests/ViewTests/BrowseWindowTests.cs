using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using FlashMemo.Model;
using FlashMemo.Model.Persistence;
using FlashMemo.Repositories;
using FlashMemo.Services;
using FlashMemo.View;
using FlashMemo.ViewModel.Bases;
using FlashMemo.ViewModel.Other;
using FlashMemo.ViewModel.Windows;
using FlashMemo.ViewModel.Wrappers;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using SmoothScrollViewer = EleCho.WpfSuite.Controls.ScrollViewer;

namespace FlashMemo.Tests.ViewTests;

[Collection("WPF")]
public class BrowseWindowTests(WpfTestHost host)
{
    [Theory]
    [InlineData(Key.Enter)]
    [InlineData(Key.Space)]
    [InlineData(Key.Delete)]
    public Task GridShortcut_UsesTheCurrentSelection(Key key) => host.Run(() =>
    {
        const long userId = 7;
        var deck = new Deck { Id = 1, UserId = userId, Name = "Deck" };
        CardEntity[] cards = [CreateCard(1, deck), CreateCard(2, deck)];
        var query = new Mock<ICardQueryService>(MockBehavior.Strict);
        query.Setup(service => service.GetCardsWhere(It.IsAny<Filters>(), It.IsAny<CardsOrder>(),
            It.IsAny<SortingDirection>())).ReturnsAsync(cards);
        var repo = new Mock<ICardRepo>(MockBehavior.Strict);
        var options = new Mock<IUserOptionsService>(MockBehavior.Strict);
        options.Setup(service => service.GetFromUser(userId))
            .ReturnsAsync(UserOptions.CreateDefault() with { ConfirmCardDeletion = false });
        repo.Setup(service => service.DeleteCards(It.IsAny<IEnumerable<long>>())).Returns(Task.CompletedTask);
        var bus = new VMEventBus();
        var dialogs = Mock.Of<IDialogService>();
        var net = Helpers.GetSafetyNet(dialogs);
        var filters = new FiltersVM(null!, null!, bus, Mock.Of<ILastSessionService>(), userId, net);
        filters.RememberAppliedFilters(Filters.GetEmpty(userId));
        var vm = new BrowseVM(query.Object, filters, userId, bus, net);
        var menu = new CardCtxMenuVM(null!, repo.Object, vm, null!, bus, options.Object, userId, vm,
            NullLogger<CardCtxMenuVM>.Instance, dialogs, net, Helpers.GetMapper(), null!);
        vm.InitializeAsync(menu).GetAwaiter().GetResult();
        var window = new BrowseWindow { VM = vm, DataContext = vm };

        try
        {
            var requests = new List<NavigationRequest>();
            vm.NavRequested += request =>
            {
                requests.Add(request);
                return Task.CompletedTask;
            };

            var grid = (DataGrid)window.FindName("CardsGrid");
            grid.ItemsSource = vm.CardsView;
            var visible = vm.CardsView.Cast<CardVM>().ToArray();
            grid.SelectedItem = visible[0];
            vm.OpenCtxMenu();
            grid.CurrentItem = visible[1];
            grid.SelectedItem = visible[1];
            grid.SelectedItems.Cast<CardVM>().Should().Equal(visible[1]);

            using var source = new HwndSource(new HwndSourceParameters("FlashMemo browse shortcut test")
            {
                Width = 1, Height = 1, WindowStyle = unchecked((int)0x80000000)
            });
            var shortcut = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key)
            {
                RoutedEvent = Keyboard.PreviewKeyDownEvent
            };
            grid.RaiseEvent(shortcut);

            shortcut.Handled.Should().BeTrue();
            if (key == Key.Delete)
            {
                repo.Verify(service => service.DeleteCards(It.Is<IEnumerable<long>>(ids => ids.SequenceEqual(new long[] { 2 }))),
                    Times.Once);
                vm.CardsView.Cast<CardVM>().Should().Equal(visible[0]);
                requests.Should().BeEmpty();
            }
            else
            {
                requests.Should().Equal(new EditCardNavRequest(2, userId));
                repo.VerifyNoOtherCalls();
            }
        }
        finally
        {
            window.Close();
            vm.OnClosed();
        }
    });

    [Fact]
    public Task GridContextMenu_LoadsTheSvgForEachAction() => host.Run(() =>
    {
        var window = new BrowseWindow();
        try
        {
            var grid = (DataGrid)window.FindName("CardsGrid");
            var actions = grid.ContextMenu.Items.OfType<MenuItem>().ToArray();

            actions.Select(item => item.Header).Should().Equal("Edit card", "Move cards", "Reschedule",
                "Forget", "Bury / Unbury", "Suspend / Unsuspend", "Delete");
            foreach (var item in actions)
            {
                var image = item.Icon.Should().BeOfType<Image>().Subject;
                var drawing = image.Source.Should().BeOfType<DrawingImage>().Subject;
                drawing.Drawing.Bounds.IsEmpty.Should().BeFalse($"the {item.Header} icon should contain SVG geometry");
            }
        }
        finally { window.Close(); }
    });

    [Theory]
    [InlineData(2, false, 120, true)]
    [InlineData(2, false, -120, true)]
    [InlineData(40, false, 120, true)]
    [InlineData(40, false, -120, false)]
    [InlineData(40, true, 120, false)]
    [InlineData(40, true, -120, true)]
    public Task TagWheel_ScrollsTheSidebarOnlyAtTheTagListEdge(
        int tagCount, bool startsAtBottom, int delta, bool forwardsToSidebar) => host.Run(() =>
    {
        var window = new BrowseWindow();
        try
        {
            var sidebar = (SmoothScrollViewer)window.FindName("FiltersScrollViewer");
            var tags = (ItemsControl)window.FindName("TagsFilterItems");
            tags.Should().BeOfType<ItemsControl>();
            tags.ItemsSource = Enumerable.Range(1, tagCount)
                .Select(index => new TagVM(new Tag { Name = $"Tag {index}" })).ToArray();

            var root = (FrameworkElement)window.Content;
            root.Measure(new Size(900, 280));
            root.Arrange(new Rect(0, 0, 900, 280));
            var tagScroll = (SmoothScrollViewer)tags.Template.FindName("TagsFilterScrollViewer", tags);

            void FlushLayout()
            {
                window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                root.UpdateLayout();
            }

            FlushLayout();
            (tagScroll.ScrollableHeight == 0).Should().Be(tagCount == 2);
            var sidebarMiddle = sidebar.ScrollableHeight / 2;
            sidebarMiddle.Should().BeGreaterThan(0);
            sidebar.ScrollToVerticalOffset(sidebarMiddle);
            if (startsAtBottom)
                tagScroll.ScrollToEnd();
            FlushLayout();

            var sidebarBefore = sidebar.VerticalOffset;
            var tagsBefore = tagScroll.VerticalOffset;
            sidebarBefore.Should().BeApproximately(sidebarMiddle, 0.1);
            tagsBefore.Should().Be(startsAtBottom ? tagScroll.ScrollableHeight : 0);
            var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, delta)
            {
                RoutedEvent = Mouse.MouseWheelEvent
            };
            tagScroll.RaiseEvent(wheel);
            wheel.Handled.Should().BeTrue();
            WpfTestHost.WaitForScrollAnimation();
            FlushLayout();

            var sidebarMovement = sidebar.VerticalOffset - sidebarBefore;
            var tagMovement = tagScroll.VerticalOffset - tagsBefore;
            var expectedDirection = -Math.Sign(delta);
            Math.Sign(sidebarMovement).Should().Be(forwardsToSidebar ? expectedDirection : 0);
            Math.Sign(tagMovement).Should().Be(forwardsToSidebar ? 0 : expectedDirection);

        }
        finally { window.Close(); }
    });

    [Fact]
    public Task CardGridWheel_AnimatesByPixelsAndKeepsRowsVirtualized() => host.Run(() =>
    {
        var window = new BrowseWindow();
        try
        {
            var grid = (DataGrid)window.FindName("CardsGrid");
            grid.Columns.Add(new DataGridTextColumn { Binding = new Binding() });
            grid.ItemsSource = Enumerable.Range(1, 256).ToArray();

            var root = (FrameworkElement)window.Content;
            root.Measure(new Size(900, 280));
            root.Arrange(new Rect(0, 0, 900, 280));
            root.UpdateLayout();

            var viewer = (SmoothScrollViewer)grid.Template.FindName("DG_ScrollViewer", grid);
            var headers = (DataGridColumnHeadersPresenter)viewer.Template.FindName("PART_ColumnHeadersPresenter", viewer);
            headers.ActualHeight.Should().BeGreaterThan(0);
            viewer.ExtentHeight.Should().BeGreaterThan(256);
            grid.ItemContainerGenerator.ContainerFromIndex(255).Should().BeNull();

            var offsets = new List<double>();
            viewer.ScrollChanged += (_, e) =>
            {
                if (e.VerticalChange != 0)
                    offsets.Add(e.VerticalOffset);
            };
            var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120)
            {
                RoutedEvent = Mouse.MouseWheelEvent
            };
            viewer.RaiseEvent(wheel);

            wheel.Handled.Should().BeTrue();
            WpfTestHost.WaitForScrollAnimation();
            offsets.Count.Should().BeGreaterThan(1);

            viewer.VerticalOffset.Should().BeGreaterThan(0);
            grid.ItemContainerGenerator.ContainerFromIndex(255).Should().BeNull();
        }
        finally { window.Close(); }
    });

    private static CardEntity CreateCard(long id, Deck deck) => new()
    {
        Id = id,
        Deck = deck,
        DeckId = deck.Id,
        UserId = deck.UserId,
        Note = new XamlNoteSerializer().Deserialize($"Front {id}", $"Back {id}")
    };
}