using System.Globalization;
using System.Windows.Controls;
using System.Windows.Input;
using System.Xml.Linq;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Settings;
using AFMediaBar.Components;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

[TestClass]
public sealed class ScreenPositionEditorTests
{
    [STATestMethod]
    public void Bug170_NotificationAnchorsMatchTheirCoordinatesAndDoNotWrap()
    {
        var markup = XDocument.Load(Path.Combine(AppContext.BaseDirectory,
            "../../../../../src/AFMediaBar/Components/NotificationPositionPicker.xaml"));
        var grid = new ScreenPositionGrid();
        var choices = markup.Descendants().Where(e => e.Name.LocalName == "RadioButton").ToArray();
        var follow = choices.Single(e => e.Attribute("Grid.Row") == null);
        StringAssert.Contains(follow.Attribute("Content")!.Value, "Media.Notification.Position.Capsule}");
        StringAssert.Contains(follow.Attribute("IsChecked")!.Value, "ConverterParameter=Capsule}");
        var anchors = Enum.GetValues<TrackChangeNotificationPosition>().Where(p => p != TrackChangeNotificationPosition.Capsule).ToArray();
        foreach (var choice in choices.Where(e => e != follow))
        {
            int row = int.Parse(choice.Attribute("Grid.Row")!.Value, CultureInfo.InvariantCulture);
            int column = int.Parse(choice.Attribute("Grid.Column")!.Value, CultureInfo.InvariantCulture);
            string key = (row == 0 ? "Top" : "Bottom") + new[] { "Left", "Center", "Right" }[column];
            Assert.IsTrue(Enum.TryParse<TrackChangeNotificationPosition>(key, out var position));
            StringAssert.Contains(choice.Attribute("Content")!.Value, $"Media.Notification.Position.{key}}}");
            var binding = choice.Attribute("IsChecked")!.Value;
            StringAssert.Contains(binding, "Binding TrackChangeNotificationPosition, Mode=TwoWay");
            StringAssert.Contains(binding, $"ConverterParameter={key}}}");
            var button = new RadioButton { Tag = position };
            Grid.SetRow(button, row);
            Grid.SetColumn(button, column);
            grid.Children.Add(button);
        }

        var options = grid.Children.OfType<RadioButton>().ToArray();
        CollectionAssert.AreEquivalent(anchors, options.Select(b => (TrackChangeNotificationPosition)b.Tag).ToArray());
        foreach (var button in options)
        {
            var row = Grid.GetRow(button);
            var column = Grid.GetColumn(button);
            RadioButton? Find(int r, int c) => options.SingleOrDefault(b => Grid.GetRow(b) == r && Grid.GetColumn(b) == c);
            Assert.AreSame(Find(row, column - 1), grid.Neighbor(button, Key.Left));
            Assert.AreSame(Find(row, column + 1), grid.Neighbor(button, Key.Right));
            Assert.AreSame(Find(row - 1, column), grid.Neighbor(button, Key.Up));
            Assert.AreSame(Find(row + 1, column), grid.Neighbor(button, Key.Down));
        }
    }

    [DataTestMethod]
    [DataRow("通知放哪里")]
    [DataRow("通知放哪裡")]
    [DataRow("notification position")]
    public void Bug170_SearchOpensTheNotificationScreenEditor(string query)
    {
        var result = SettingsSearchPolicy.Search(query, SettingsSearchIndex.Entries).First();
        Assert.AreEqual("Media.Notification.Position.Title", result.TargetKey);
        Assert.AreEqual("Common.Group.TrackChangeNotification", result.GroupKey);
    }
}
