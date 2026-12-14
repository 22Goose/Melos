using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Xml.Linq;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services;
using AFMediaBar.Views.Windows;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>桌面歌词跳转提示和禁用状态。/ Checks hover and disabled states for seekable desktop lyrics.</summary>
[TestClass]
public sealed class DesktopSeekLyricTests
{
    [STATestMethod]
    [DataRow("CardContextLyricButton")]
    [DataRow("WideContextLyricButton")]
    public void Bug420_SeekableLinesBrightenOnHoverAndStaticLinesKeepTheArrow(string key)
    {
        // Load both real styles without starting a media session, opening a window or moving the pointer.
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "src", "AFMediaBar.slnx")))
            root = root.Parent;
        var doc = XDocument.Load(Path.Combine(root!.FullName, "src", "AFMediaBar", "Views", "Windows", "DesktopMusicCardWindow.xaml"));
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var styles = new XElement(doc.Root!.GetDefaultNamespace() + "ResourceDictionary", new XAttribute(XNamespace.Xmlns + "x", x),
            doc.Descendants().Where(e => (string?)e.Attribute(x + "Key") is "CardContextLyricButton" or "WideContextLyricButton"));
        var resources = (ResourceDictionary)XamlReader.Parse(styles.ToString());
        var card = (DesktopMusicCardWindow)RuntimeHelpers.GetUninitializedObject(typeof(DesktopMusicCardWindow));
        typeof(FrameworkElement).GetConstructor(Type.EmptyTypes)!.Invoke(card, null);
        var apply = typeof(DesktopMusicCardWindow).GetMethod("ApplyCurrentLyricInk", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var button = new Button { Resources = card.Resources, Style = (Style)resources[key] };
        button.ApplyTemplate();
        var hover = button.Template.Triggers.OfType<Trigger>().Single(t => t.Property == UIElement.IsMouseOverProperty);
        double emphasis = (double)hover.Setters.OfType<Setter>().Single(s => s.Property == UIElement.OpacityProperty).Value;
        var album = PanelColorFieldPolicy.FinishAlbumSurface(
            PanelColorFieldPolicy.BuildFromColor(Colors.MidnightBlue, null, false, true), Colors.Coral);
        apply.Invoke(card, [album, true]);
        Assert.IsTrue(button.Opacity >= 0.5 && button.Opacity < emphasis);

        foreach (string hex in new[] { "#232323", "#DDDDDD", "#757575", "#767676", "#254A6E", "#232323" })
        {
            var bg = SolidCardThemePalette.ParseSolidColor(hex);
            apply.Invoke(card, [SolidCardThemePalette.BuildColorFieldPalette(bg, false, false), false]);
            var rest = button.Opacity;
            Assert.IsTrue(rest >= 0.5 && rest < emphasis && emphasis <= 1, $"{key}, {hex}, {rest:F3} to {emphasis:F3}");
            Assert.AreSame(Cursors.Hand, button.Cursor);
            button.IsEnabled = false;
            Assert.AreSame(Cursors.Arrow, button.Cursor);
            Assert.AreEqual(1d, button.Opacity);
            button.IsEnabled = true;
            Assert.AreEqual(rest, button.Opacity);
        }
    }
}
