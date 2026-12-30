using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using FlashMemo.Helpers;
using Xceed.Wpf.Toolkit;

namespace FlashMemo.Tests.ViewTests;

[CollectionDefinition("WPF", DisableParallelization = true)]
public class WpfTestCollection : ICollectionFixture<WpfTestHost>;

// WPF controls share one STA thread. Never start FlashMemo.App or open a window:
// these view tests must not run startup migrations or interact with the desktop.
public sealed class WpfTestHost : IDisposable
{
    private readonly BlockingCollection<Action> work = new();
    private readonly Thread thread;

    public WpfTestHost()
    {
        thread = new Thread(() =>
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var resources = app.Resources;
            foreach (string key in new[] { "DeckDimBrush", "DeckNewBrush", "DeckLearnBrush", "DeckDueBrush", "DeckTextBrush" })
                resources[key] = Brushes.White;
            resources["DeckRowHoverBrush"] = new SolidColorBrush(Color.FromRgb(42, 42, 42));
            resources["DeckOptionsButtonStyle"] = new Style(typeof(Button));
            resources["DeckTreeItemStyle"] = new Style(typeof(TreeViewItem));
            resources["DeckExpandToggleStyle"] = new Style(typeof(ToggleButton));
            resources["FlatUIntegerUpDownStyle"] = new Style(typeof(UIntegerUpDown));
            resources["NavButtonStyle"] = new Style(typeof(Button));
            resources["NavSeparatorStyle"] = new Style(typeof(Border));
            resources[typeof(MenuItem)] = new Style(typeof(MenuItem));
            resources[MenuItem.SeparatorStyleKey] = new Style(typeof(Separator));
            resources["HistoryContextItemTemplate"] = new DataTemplate();
            resources["XamlToTextConverter"] = new XamlToTextConverter();
            resources["EnumToReadableTextConverter"] = new EnumToReadableTextConverter();
            resources["NavBorderBrush"] = Brushes.White;
            resources["NavBgBrush"] = Brushes.Black;
            resources["InverseBoolConverter"] = new InverseBoolConverter();
            resources["BoolToVisConverter"] = new BoolToVisConverter();
            resources["InverseBoolToVisConverter"] = new InverseBoolToVisConverter();
            resources["ActivityWeekToMonthLabelConverter"] = new ActivityWeekToMonthLabelConverter();
            resources["ActivityIntensityToBrushConverter"] = new ActivityIntensityToBrushConverter();
            foreach (Action action in work.GetConsumingEnumerable()) action();
            app.Shutdown();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    public Task Run(Action action)
    {
        var result = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        work.Add(() =>
        {
            try { action(); result.SetResult(); }
            catch (Exception e) { result.SetException(e); }
        });
        return result.Task;
    }

    internal static void WaitForScrollAnimation()
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(500), DispatcherPriority.Background,
            (_, _) => frame.Continue = false, Dispatcher.CurrentDispatcher);
        try { Dispatcher.PushFrame(frame); }
        finally { timer.Stop(); }
    }

    public void Dispose()
    {
        work.CompleteAdding();
        thread.Join();
        work.Dispose();
    }
}