using System.Windows.Threading;
using AFMediaBar.Classes.Abstractions;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

[TestClass, DoNotParallelize]
public sealed class ProviderSnapshotDispatcherTests
{
    [STATestMethod]
    public void Bug239_NewUiUpdateCannotBeOvertakenByAnOlderQueuedTrack()
    {
        var ui = Dispatcher.CurrentDispatcher;
        var received = new List<string>();
        var first = new Player("one");
        var second = new Player("two");
        using var updates = new ProviderSnapshotDispatcher(ui, (provider, snapshot) =>
        {
            Assert.IsTrue(ui.CheckAccess());
            received.Add(((Player)provider).Id + "/" + (snapshot?.Title ?? "-"));
        });
        var a = MediaSnapshot.Disconnected with { IsConnected = true, Title = "A" };
        var b = a with { Title = "B" };
        FromWorker(() =>
        {
            updates.Publish(first, a);
            updates.Publish(first, null);
        });
        Assert.AreEqual(0, received.Count);
        updates.Publish(second, b);
        CollectionAssert.AreEqual(new[] { "one/A", "one/-", "two/B" }, received);
        Pump(ui);
        Assert.AreEqual(3, received.Count, "The original callback cannot reapply A.");
    }

    [STATestMethod]
    public void Bug239_AReentrantSongChangeFinishesDeliveryOfThePreviousOneFirst()
    {
        var ui = Dispatcher.CurrentDispatcher;
        var received = new List<string>();
        var player = new Player("one");
        player.SnapshotChanged += (_, snapshot) =>
        {
            if (snapshot?.Title == "A")
                player.Fire(snapshot with { Title = "B" });
        };
        using var updates = new ProviderSnapshotDispatcher(ui, (provider, snapshot) =>
        {
            received.Add("start " + snapshot?.Title);
            player.Notify(snapshot);
            received.Add("end " + snapshot?.Title);
        });
        player.Send = updates.Publish;
        player.Fire(MediaSnapshot.Disconnected with { Title = "A" });
        CollectionAssert.AreEqual(new[] { "start A", "end A", "start B", "end B" }, received);
    }

    [STATestMethod]
    public void Bug239_WorkerOnlyBurstsStayOrderedAndDisposeDropsQueuedUpdates()
    {
        var ui = Dispatcher.CurrentDispatcher;
        var received = new List<int>();
        var player = new Player("one");
        using var updates = new ProviderSnapshotDispatcher(ui, (_, snapshot) =>
        {
            Assert.IsTrue(ui.CheckAccess());
            received.Add((int)snapshot!.Position);
        });
        FromWorker(() =>
        {
            for (int i = 0; i < 120; ++i)
                updates.Publish(player, MediaSnapshot.Disconnected with { Position = i });
        });
        Pump(ui);
        CollectionAssert.AreEqual(Enumerable.Range(0, 120).ToArray(), received);
        FromWorker(() => updates.Publish(player, null));
        updates.Dispose();
        updates.Publish(player, null);
        Pump(ui);
        Assert.AreEqual(120, received.Count);
    }

    private static void FromWorker(Action publish) =>
        Assert.IsTrue(Task.Run(publish).Wait(TimeSpan.FromSeconds(5)), "Provider must not wait for the UI.");

    private static void Pump(Dispatcher ui) => ui.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    private sealed class Player(string id) : IMediaSourceProvider
    {
        public string Id { get; } = id;
        public event Action<IMediaSourceProvider, MediaSnapshot?>? SnapshotChanged;
        public Action<IMediaSourceProvider, MediaSnapshot?>? Send { get; set; }
        public void Fire(MediaSnapshot? snapshot) => Send!(this, snapshot);
        public void Notify(MediaSnapshot? snapshot) => SnapshotChanged?.Invoke(this, snapshot);
        public bool CanHandle(string sourceId) => sourceId == Id;
        public void UpdateSessionSnapshot(MediaSnapshot snapshot) { }
        public void Start() { }
        public void Dispose() { }
    }
}
