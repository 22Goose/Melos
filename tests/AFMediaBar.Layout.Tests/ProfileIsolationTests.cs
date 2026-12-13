using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.Credits;
using AFMediaBar.Views.Windows;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

/// <summary>不同配置目录之间的数据边界。 / Application-owned files must stay within the chosen profile.</summary>
[TestClass]
[DoNotParallelize]
public sealed class ProfileIsolationTests
{
    [TestMethod]
    [DataRow("credits")]
    [DataRow("spotify")]
    [DataRow("focus")]
    public void Bug149_SwitchingProfilesMovesEveryOwnedPathWithoutOpeningAnyFiles(string subsystem)
    {
        const string variable = SettingsPersistenceService.DataDirectoryEnvironmentVariable;
        var previous = Environment.GetEnvironmentVariable(variable);
        try
        {
            foreach (var label in new string?[] { "便携 1", "other", null })
            {
                string? directory = label == null ? null : Path.Combine(Path.GetTempPath(), "MelosTests", Guid.NewGuid().ToString("N"), label);
                Environment.SetEnvironmentVariable(variable, directory);
                var root = directory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AFMediaBar");
                var (actual, relative) = subsystem switch
                {
                    "credits" => (new CreditsCacheStore().FilePath, @"cache\credits.json"),
                    "spotify" => (SpotifyConnectionStore.DefaultPath, "spotify.json"),
                    _ => (FocusLyricsWindow.BrowserDataFolder, "FocusWebView2"),
                };
                Assert.AreEqual(Path.Combine(root, relative), actual, subsystem);
                if (directory != null) Assert.IsFalse(Directory.Exists(directory));
            }
        }
        finally { Environment.SetEnvironmentVariable(variable, previous); }
    }
}
