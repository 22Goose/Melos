using System.Text.RegularExpressions;
using System.Windows.Media;
using AFMediaBar.Classes.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Wpf.Ui.Appearance;

namespace AFMediaBar.Layout.Tests;

/// <summary>安装包、窗口与托盘标识回归。 / Installer, window and tray artwork regressions.</summary>
[TestClass]
public sealed class AppIconTests
{
    [TestMethod]
    public void TrayFollowsTheSystemModeInHighContrast()
    {
        // The system taskbar and application window can have opposite backgrounds.
        Assert.AreEqual(AppIconPolicy.DarkTrayArtworkUri,
            AppIconPolicy.ResolveTrayArtworkUri(WindowsThemeDetector.ThemeMode.Light, ApplicationTheme.HighContrast, Colors.Black));
        Assert.AreEqual(AppIconPolicy.LightTrayArtworkUri,
            AppIconPolicy.ResolveTrayArtworkUri(WindowsThemeDetector.ThemeMode.Dark, ApplicationTheme.HighContrast, Colors.White));
        Assert.AreEqual(AppIconPolicy.LightArtworkUri, AppIconPolicy.ResolveArtworkUri(ApplicationTheme.HighContrast, Colors.Black));
        Assert.AreEqual(AppIconPolicy.DarkArtworkUri, AppIconPolicy.ResolveArtworkUri(ApplicationTheme.HighContrast, Colors.White));
    }

    [TestMethod]
    public void WindowAndTrayFollowTheirOwnSurfaceWhenThemesDisagree()
    {
        foreach (var theme in new[] { ApplicationTheme.Dark, ApplicationTheme.Light })
        {
            Assert.AreEqual(theme == ApplicationTheme.Dark ? AppIconPolicy.LightArtworkUri : AppIconPolicy.DarkArtworkUri,
                AppIconPolicy.ResolveArtworkUri(theme, Colors.White));
            foreach (var system in new[] { WindowsThemeDetector.ThemeMode.Light, WindowsThemeDetector.ThemeMode.Dark })
            {
                Assert.AreEqual(system == WindowsThemeDetector.ThemeMode.Dark ? AppIconPolicy.LightTrayArtworkUri : AppIconPolicy.DarkTrayArtworkUri,
                    AppIconPolicy.ResolveTrayArtworkUri(system, theme, Colors.Black));
            }
        }
    }

    [TestMethod]
    public void UpgradeRefreshesTheExistingDesktopShortcutWithTheExecutableArtwork()
    {
        var root = FindRepositoryRoot();
        var project = Path.Combine(root, "src", "AFMediaBar");
        var installer = File.ReadAllText(Path.Combine(root, "installer", "AFMediaBar.iss"));
        var build = File.ReadAllText(Path.Combine(project, "AFMediaBar.csproj"));
        StringAssert.Contains(build, @"<ApplicationIcon>Assets\icon_dark.ico</ApplicationIcon>");
        StringAssert.Contains(build, @"Include=""Assets\icon_dark.ico"" TargetPath=""Assets\Melos-Shortcut.ico""");
        StringAssert.Contains(installer, @"SetupIconFile=..\src\AFMediaBar\Assets\icon_dark.ico");
        StringAssert.Contains(installer, @"IconFilename: ""{app}\Assets\Melos-Shortcut.ico""");
        StringAssert.Contains(File.ReadAllText(Path.Combine(root, "tools", "relaunch-app.ps1")), @"Assets\Melos-Shortcut.ico");
        foreach (var name in new[] { "icon_dark", "icon_white", "tray_dark", "tray_white" })
        {
            var bytes = File.ReadAllBytes(Path.Combine(project, "Assets", name + ".ico"));
            var frames = new System.Windows.Media.Imaging.IconBitmapDecoder(new MemoryStream(bytes),
                System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad).Frames;
            var sizes = name.StartsWith("tray_", StringComparison.Ordinal)
                ? new[] { 16, 20, 24, 28, 32, 36, 40, 44, 48, 56, 64, 72, 80 }
                : new[] { 16, 20, 24, 32, 40, 48, 64, 96, 128, 256 };
            CollectionAssert.IsSubsetOf(sizes, frames.Where(f => f.PixelHeight == f.PixelWidth).Select(f => f.PixelWidth).ToArray());
        }
    }

    /// <summary>
    /// 每一处被引用的图标素材都必须真的存在。
    ///
    /// 守的故障：真实发生过一次——四张旧图标被删除、两张新图标放进来，而 `.csproj`、`SettingsWindow.xaml` 与安装脚本仍然
    /// 指向旧文件。XAML 上的表现是图标画不出来，安装脚本上的表现是 CI 直接编译失败，两者都不会出现在"生成成功"里。
    /// Guards a failure that really happened once: four old icons were deleted and two new ones added while the `.csproj`,
    /// `SettingsWindow.xaml` and the installer script still pointed at the old files. In XAML the symptom is an icon that never
    /// draws, in the installer script it is a CI build that fails, and neither appears in a successful build.
    /// </summary>
    [TestMethod]
    public void EveryReferencedIconAssetExists()
    {
        var root = FindRepositoryRoot();
        var appRoot = Path.Combine(root, "src", "AFMediaBar");
        var missing = new List<string>();
        var checkedCount = 0;

        foreach (var xaml in Directory.EnumerateFiles(appRoot, "*.xaml", SearchOption.AllDirectories).Where(IsSourceFile))
        {
            var text = File.ReadAllText(xaml);
            foreach (Match match in Regex.Matches(text, @"pack://application:,,,/(Assets/[^""'\s]+)"))
            {
                checkedCount++;
                var target = Path.Combine(appRoot, match.Groups[1].Value.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(target))
                {
                    missing.Add($"{Path.GetFileName(xaml)} → {match.Groups[1].Value}");
                }
            }
        }

        var projectFile = Path.Combine(appRoot, "AFMediaBar.csproj");
        foreach (Match match in Regex.Matches(File.ReadAllText(projectFile), @"(?:ApplicationIcon|Include|Remove)=""(Assets\\[^""]+)"""))
        {
            var relative = match.Groups[1].Value;

            // 通配项允许匹配到零个文件（赞助收款码就是"用户以后再放"的），因此只检查具体文件名。
            // A wildcard entry may legitimately match nothing (the sponsor payment codes are added later), so only concrete names
            // are checked.
            if (relative.Contains('*'))
            {
                continue;
            }

            checkedCount++;
            if (!File.Exists(Path.Combine(appRoot, relative)))
            {
                missing.Add($"AFMediaBar.csproj → {relative}");
            }
        }

        var installerScript = Path.Combine(root, "installer", "AFMediaBar.iss");
        foreach (Match match in Regex.Matches(File.ReadAllText(installerScript), @"\.\.\\src\\AFMediaBar\\([^""\r\n]+)"))
        {
            checkedCount++;
            var relative = match.Groups[1].Value;
            if (!File.Exists(Path.Combine(appRoot, relative)))
            {
                missing.Add($"AFMediaBar.iss → {relative}");
            }
        }

        Assert.IsTrue(checkedCount >= 4, $"只检查到 {checkedCount} 处素材引用，扫描逻辑可能已经失效。");
        Assert.AreEqual(
            0,
            missing.Count,
            "以下位置引用了不存在的素材：\n  " + string.Join("\n  ", missing));
    }

    /// <summary>排除 obj 与 bin：生成目录里会出现从 XAML 复制出来的中间文件。/ Excludes obj and bin, whose generated copies of XAML would otherwise be scanned too.</summary>
    private static bool IsSourceFile(string path) =>
        !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) &&
        !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase);

    /// <summary>从测试输出目录向上找到含解决方案与主项目的仓库根。/ Walks up from the test output directory to the repository root holding the solution and the app project.</summary>
    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "src", "AFMediaBar", "AFMediaBar.csproj")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("找不到仓库根目录。");
    }
}
