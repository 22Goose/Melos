using System.Text.Json;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Settings;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

public sealed partial class SettingsPersistenceServiceTests
{
    // V1.4.3 reads launchAtStartup into a non-nullable bool, defaulting to true
    // when missing. An unknown registration must be readable but never opt in.
    private static void AssertRecoveryEnvelope(string path, bool pending, bool launch)
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        var root = document.RootElement;
        Assert.AreEqual(2, root.GetProperty("schemaVersion").GetInt32());
        var startup = root.GetProperty("settings").GetProperty("launchAtStartup");
        Assert.AreEqual(launch ? JsonValueKind.True : JsonValueKind.False, startup.ValueKind);
        Assert.AreEqual(pending, root.TryGetProperty("startupRegistrationPending", out var flag));
        if (pending) Assert.IsTrue(flag.GetBoolean());
    }

    [TestMethod]
    public void Bug334_UnverifiedStartupKeepsBothRecoveryFilesReadableOnRollback()
    {
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, "settings.json");
        File.WriteAllText(path, "invalid");
        using var store = new SettingsPersistenceService(_directory);
        store.Initialize(() => null);
        SettingsManager.Current.LyricsEnabled = false;
        SettingsManager.Current.LayoutLengthScalePercent = 115;
        store.Flush();
        Assert.IsTrue(store.RecoveredStartupUnknown);
        Assert.IsFalse(store.ShouldApplyStartupRegistration);
        AssertRecoveryEnvelope(path, true, false);
        AssertRecoveryEnvelope(path + ".bak", true, false);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void Bug334_IntermediateNullIsRepairedOnceAndExplicitChoiceEndsRecovery(bool enabled)
    {
        var path = SeedPreferences("settings.json",
            """{"launchAtStartup":null,"lyricsEnabled":false,"layoutLengthScalePercent":115}""");
        using (var changed = new SettingsPersistenceService(_directory))
        {
            changed.Initialize(() => null);
            Assert.AreEqual(SettingsRecoverySource.None, changed.RecoverySource);
            Assert.IsTrue(changed.RecoveredStartupUnknown);
            Assert.IsFalse(changed.ShouldApplyStartupRegistration);
            AssertRecoveryEnvelope(path, true, false);
        }
        string previous = File.ReadAllText(path + ".bak");
        using (var second = new SettingsPersistenceService(_directory))
        {
            second.Initialize(() => null);
            Assert.IsFalse(second.ShouldApplyStartupRegistration);
            Assert.IsTrue(second.RecoveredStartupUnknown);
            Assert.AreEqual(previous, File.ReadAllText(path + ".bak"));
            second.ConfirmRecoveredStartup(enabled);
            second.Flush();
            AssertRecoveryEnvelope(path, false, enabled);
        }
        using var confirmed = new SettingsPersistenceService(_directory);
        confirmed.Initialize(() => throw new InvalidOperationException("Already confirmed"));
        Assert.IsTrue(confirmed.ShouldApplyStartupRegistration);
        Assert.AreEqual(enabled, SettingsManager.Current.LaunchAtStartup);
        Assert.IsFalse(SettingsManager.Current.LyricsEnabled);
        Assert.AreEqual(115d, SettingsManager.Current.LayoutLengthScalePercent);
    }
}
