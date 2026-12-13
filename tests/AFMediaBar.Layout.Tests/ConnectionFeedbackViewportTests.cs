using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using AFMediaBar.Classes.Abstractions;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services;
using AFMediaBar.Views.Windows;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>重连结果只在原来的引导和视口中滚入。 / Only reveal a result in the original guide and viewport.</summary>
[TestClass]
[DoNotParallelize]
public sealed class ConnectionFeedbackViewportTests
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic;
    private static T Shell<T>() where T : class => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
    private static void Set(object target, string field, object? value) =>
        target.GetType().GetField(field, Members)!.SetValue(target, value);

    [STATestMethod]
    [DataRow("current", 1)]
    [DataRow("new guide", 0)]
    [DataRow("source disconnected", 0)]
    [DataRow("closing", 0)]
    [DataRow("reopened", 0)]
    [DataRow("retry", 0)]
    [DataRow("scrolled", 0)]
    [DataRow("hidden", 0)]
    [DataRow("copied instead", 0)]
    public void Bug302_ReconnectOnlyBringsTheCurrentResultIntoView(string change, int expected)
    {
        // A pending task prevents catalog startup. Dispose it before completing the synthetic request.
        using var catalog = new MediaSessionCatalog();
        var gate = new TaskCompletionSource();
        Set(catalog, "_connection", gate.Task);
        using var monitor = new QQMusicPlaybackMonitor(() => throw new AssertFailedException("Unexpected native read"));
        var media = Shell<MediaSessionService>();
        Set(media, "_catalog", catalog);
        Set(media, "_sourceProviders", Array.Empty<IMediaSourceProvider>());
        Set(media, "_systemResyncTimer", new DispatcherTimer());
        Set(media, "_qqPlayback", monitor);

        var panel = Shell<TaskbarFullPanelWindow>();
        Set(panel, "_mediaSessionService", media);
        Set(panel, "_activeConnectionResolution", ConnectionPanelStatePolicy.Resolve(MediaSnapshot.Disconnected, [], [], false));
        Set(panel, "_selectedManualGuideId", "lxmusic");
        panel.ConnectionGuideOverlay = new Border();
        panel.ConnectionStatusText = new TextBlock { Text = "Still waiting" };
        panel.ConnectionGuideScroll = new ScrollViewer { Content = new Border { Height = 500 } };
        void Layout()
        {
            panel.ConnectionGuideScroll.Measure(new Size(200, 100));
            panel.ConnectionGuideScroll.Arrange(new Rect(0, 0, 200, 100));
            panel.ConnectionGuideScroll.UpdateLayout();
        }
        Layout();
        int requests = 0;
        panel.ConnectionStatusText.RequestBringIntoView += (_, _) => requests++;
        var original = SynchronizationContext.Current;
        try
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            object? Read(string name) => typeof(TaskbarFullPanelWindow).GetField(name, Members)!.GetValue(panel);
            void Start() => typeof(TaskbarFullPanelWindow).GetMethod("ConnectionPrimaryActionButton_Click", Members)!
                .Invoke(panel, [null, new RoutedEventArgs()]);
            var retry = new TaskCompletionSource();
            Start();
            Assert.AreEqual(0, requests);
            switch (change)
            {
                case "new guide": Set(panel, "_pendingReconnect", null); break;
                case "source disconnected": Set(media, "_transportSourceVersion", 1); break;
                case "closing": Set(panel, "_isClosing", true); break;
                case "reopened":
                case "retry":
                    Set(panel, "_hasAppliedInitialSnapshot", true);
                    typeof(TaskbarFullPanelWindow).GetMethod("RetirePendingReconnect", Members)!.Invoke(panel, null);
                    Assert.IsNull(Read("_pendingReconnect"));
                    Assert.IsNull(Read("_connectionStatusKey"));
                    Assert.AreEqual(false, Read("_hasAppliedInitialSnapshot"));
                    Set(panel, "_panelExitVersion", 2L);
                    if (change == "retry")
                    {
                        Set(catalog, "_connection", retry.Task);
                        Start();
                    }
                    break;
                case "scrolled":
                    panel.ConnectionGuideScroll.ScrollToVerticalOffset(80);
                    Layout();
                    Assert.IsTrue(panel.ConnectionGuideScroll.VerticalOffset > 0);
                    break;
                case "hidden": panel.ConnectionGuideOverlay.Visibility = Visibility.Collapsed; break;
                case "copied instead": Set(panel, "_connectionStatusKey", "Panel.Connect.CopiedFlagsUrl"); break;
            }

            catalog.Dispose();
            gate.SetResult();
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.AreEqual(expected, requests);
            if (change == "retry")
            {
                Assert.IsNotNull(Read("_pendingReconnect"));
                Assert.AreEqual("Panel.Connect.Status.Reconnecting", Read("_connectionStatusKey"));
                retry.SetResult();
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                Assert.IsNull(Read("_pendingReconnect"));
                Assert.AreEqual("Panel.Connect.Status.StillWaiting", Read("_connectionStatusKey"));
                Assert.AreEqual(1, requests);
            }
            Assert.IsFalse(catalog.IsStarted);
        }
        finally { SynchronizationContext.SetSynchronizationContext(original); }
    }
}
