using System.Net.Http;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Threading;
using System.Xml.Linq;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Services;
using AFMediaBar.Classes.Services.Localization;
using AFMediaBar.Classes.Services.QQMusic;
using AFMediaBar.Classes.Settings;
using AFMediaBar.Resources;
using AFMediaBar.ViewModels.Pages;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AFMediaBar.Layout.Tests;

public sealed partial class SettingsPersistenceServiceTests
{
    private const string LoginFixture = "uin=o11111111; qm_keyst=fixture-A";
    private const string ReplacementFixture = "uin=o22222222; qm_keyst=fixture-B";

    [TestMethod]
    public void Bug210_ManualSignInUsesANamedPasswordBoxWithoutRawBindings()
    {
        var page = XDocument.Load(Path.Combine(AppContext.BaseDirectory,
            "../../../../../src/AFMediaBar/Views/Pages/ExtraFeaturesPage.xaml"));
        var manual = page.Descendants().Single(x =>
            (string?)x.Attribute("AutomationProperties.Name") == "{DynamicResource Loc.Media.QQMusicFavorite.Cookie.Title}");
        XNamespace wpf = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        var box = manual.Descendants(wpf + "PasswordBox").Single();
        Assert.IsFalse(manual.Descendants(wpf + "TextBox").Any());
        Assert.IsNull(box.Attribute("Password"));
        Assert.IsNull(box.Attribute("ToolTip"));
        Assert.AreEqual("{DynamicResource Loc.Media.QQMusicFavorite.Cookie.Label}", (string?)box.Attribute("AutomationProperties.Name"));
        Assert.AreEqual("{DynamicResource Loc.Media.QQMusicFavorite.Cookie.Help}", (string?)box.Attribute("AutomationProperties.HelpText"));
        Assert.IsNotNull(box.Attribute("AutomationProperties.LabeledBy"));
        Assert.IsNotNull(box.Attribute("KeyDown"));
        Assert.IsFalse(manual.Descendants().Any(node => node.Attribute("CommandParameter") != null));
        Assert.IsTrue(manual.Descendants().Any(node =>
            (string?)node.Attribute("Text") == "{Binding ViewModel.QQMusicFavoriteStatusText}"));
        Assert.IsNull(typeof(ExtraFeaturesViewModel).GetProperty("QQMusicCookieInput"));
    }

    [STATestMethod]
    public async Task Bug210_StoredAndQrLoginsNeverPopulateTheViewModelAndRecheckNeedsNoPaste()
    {
        await WithLoginPage(async (vm, reply) =>
        {
            Assert.AreEqual(LoginMessage("Saved"), vm.QQMusicFavoriteStatusText);
            AssertNoRawLogin(vm);
            var previous = SettingsManager.Current.QQMusicFavorite.CookieCipher;
            await vm.SaveQQMusicFavoriteCommand.ExecuteAsync("  ");
            Assert.AreEqual(1, reply.Requests);
            Assert.AreEqual(LoginMessage("Verified"), vm.QQMusicFavoriteStatusText);
            Assert.IsTrue(previous == SettingsManager.Current.QQMusicFavorite.CookieCipher);
            vm.SaveQQMusicQrLogin(new(QQMusicQrPhase.Success, "", ReplacementFixture, "22222222", "Fixture"));
            Assert.IsTrue(vm.HasQQMusicCredential);
            AssertNoRawLogin(vm);
            Assert.AreEqual(Translations.Format("Media.QQMusicFavorite.Status.Valid", "Fixture"), vm.QQMusicFavoriteStatusText);
            vm.ResetExtraFeatures();
            AssertNoRawLogin(vm);
            Assert.AreEqual(LoginMessage("Saved"), vm.QQMusicFavoriteStatusText);
            vm.SignOutQQMusicCommand.Execute(null);
            await vm.SaveQQMusicFavoriteCommand.ExecuteAsync(null);
            Assert.IsFalse(vm.HasQQMusicCredential);
            Assert.AreEqual(LoginMessage("Empty"), vm.QQMusicFavoriteStatusText);
            Assert.AreEqual(1, reply.Requests);
        });
    }

    [STATestMethod]
    public async Task Bug210_OnlyVerifiedDraftsReplaceAnAccountAndFailuresExplainWhatWasKept()
    {
        await WithLoginPage(async (vm, reply) =>
        {
            var original = SettingsManager.Current.QQMusicFavorite.CookieCipher;
            foreach (var error in new[] { "Invalid", "Expired", "NetworkError" })
            {
                reply.Mode = error;
                await vm.SaveQQMusicFavoriteCommand.ExecuteAsync(error == "Invalid" ? "unsupported" : ReplacementFixture);
                Assert.IsTrue(original == SettingsManager.Current.QQMusicFavorite.CookieCipher);
                var reason = LoginMessage(error == "Expired" ? "ExpiredDraft" : error);
                Assert.AreEqual(Translations.Format("Media.QQMusicFavorite.Status.Kept", reason),
                    vm.QQMusicFavoriteStatusText);
                AssertNoRawLogin(vm);
            }
            Assert.AreEqual(2, reply.Requests);
            await vm.SaveQQMusicFavoriteCommand.ExecuteAsync(null);
            Assert.AreEqual(LoginMessage("RecheckFailed"), vm.QQMusicFavoriteStatusText);
            reply.Mode = "Valid";
            await vm.SaveQQMusicFavoriteCommand.ExecuteAsync(ReplacementFixture);
            Assert.AreEqual(Translations.Format("Media.QQMusicFavorite.Status.Valid", "22222222"), vm.QQMusicFavoriteStatusText);
            Assert.IsTrue(original != SettingsManager.Current.QQMusicFavorite.CookieCipher);
            AssertNoRawLogin(vm);
        });
    }

    [STATestMethod]
    [DataRow("leave")]
    [DataRow("reset")]
    [DataRow("disable")]
    [DataRow("signout")]
    [DataRow("qr")]
    public async Task Bug210_AStoppedCheckCannotRestoreAStaleLoginOrStatus(string action)
    {
        await WithLoginPage(async (vm, reply) =>
        {
            var original = SettingsManager.Current.QQMusicFavorite.CookieCipher;
            bool checking = false;
            reply.OnRequest = () =>
            {
                checking = vm.QQMusicFavoriteStatusText == LoginMessage("Checking");
                switch (action)
                {
                    case "leave": vm.CancelQQMusicVerification(); break;
                    case "reset": vm.ResetExtraFeatures(); break;
                    case "disable": vm.QQMusicFavoriteEnabled = false; break;
                    case "signout": vm.SignOutQQMusicCommand.Execute(null); break;
                    case "qr": vm.SaveQQMusicQrLogin(new(QQMusicQrPhase.Success, "", LoginFixture, "11111111", "Fixture")); break;
                }
            };
            await vm.SaveQQMusicFavoriteCommand.ExecuteAsync(ReplacementFixture);
            Assert.IsTrue(checking && reply.WasCancelled);
            AssertNoRawLogin(vm);
            var current = SettingsManager.Current.QQMusicFavorite.CookieCipher;
            if (action == "signout") Assert.IsNull(current);
            else if (action == "qr") Assert.IsTrue(QQMusicCookieVault.Load(current)?.RawCookie == LoginFixture);
            else Assert.IsTrue(original == current);
            Assert.AreEqual(action switch
            {
                "qr" => Translations.Format("Media.QQMusicFavorite.Status.Valid", "Fixture"),
                "signout" => LoginMessage("NotConfigured"),
                _ => LoginMessage("Saved")
            }, vm.QQMusicFavoriteStatusText);
        });
    }

    private static string LoginMessage(string suffix) => Translations.Get("Media.QQMusicFavorite.Status." + suffix);

    private static void AssertNoRawLogin(ExtraFeaturesViewModel vm)
    {
        var fields = typeof(ExtraFeaturesViewModel).GetFields(BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsFalse(fields.Where(f => f.FieldType == typeof(string))
            .Any(f => ((string?)f.GetValue(vm))?.Contains("fixture-", StringComparison.Ordinal) == true));
        Assert.IsFalse(vm.QQMusicFavoriteStatusText.Contains("fixture-", StringComparison.Ordinal));
    }

    private static async Task WithLoginPage(Func<ExtraFeaturesViewModel, LoginReply, Task> action)
    {
        var cipher = QQMusicCookieVault.Save(LoginFixture);
        Assert.IsNotNull(cipher);
        SettingsManager.SetUserDefaults(null);
        SettingsManager.Replace(new AppSettings { QQMusicFavorite = new(true, cipher) });
        const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
        var session = (MediaSessionService)RuntimeHelpers.GetUninitializedObject(typeof(MediaSessionService));
        typeof(MediaSessionService).GetField("_lastDiscoveredSources", members)!.SetValue(session, Array.Empty<MediaSourceDescriptor>());
        using var localization = new LocalizationService();
        using var reply = new LoginReply();
        using var service = new QQMusicFavoriteService(session, Dispatcher.CurrentDispatcher, reply);
        var vm = new ExtraFeaturesViewModel(session, new FakeDisplayMonitorService(), localization, service);
        try { await action(vm, reply); }
        finally
        {
            SettingsManager.SettingsChanged -= typeof(ExtraFeaturesViewModel)
                .GetMethod("OnSettingsChanged", members)!.CreateDelegate<EventHandler<SettingsChangedEventArgs>>(vm);
        }
    }

    private sealed class LoginReply : HttpMessageHandler
    {
        internal string Mode { get; set; } = "Valid";
        internal int Requests { get; private set; }
        internal bool WasCancelled { get; private set; }
        internal Action? OnRequest { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Requests++;
            OnRequest?.Invoke();
            WasCancelled = token.IsCancellationRequested;
            token.ThrowIfCancellationRequested();
            if (Mode == "NetworkError") throw new HttpRequestException("offline fixture");
            var data = Mode == "Expired" ? """{"code":0,"req":{"code":1000}}""" :
                """{"code":0,"req":{"code":0,"data":{"dirinfo":{"songnum":0},"songlist":[]}}}""";
            return Task.FromResult(new HttpResponseMessage { Content = new StringContent(data) });
        }
    }
}
