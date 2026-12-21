using AFMediaBar.Classes.Models.Updates;

namespace AFMediaBar.Classes.Services.Updates;

/// <summary>
/// 安装包下载来源的编排策略。 / Ordering policy for installer download sources.
/// </summary>
public static class UpdateSourcePlanPolicy
{
    // Windows' home region is independent of the app's UI language. No network lookup.
    internal static bool IsMainlandRegion()
    {
        try
        {
            return string.Equals(Windows.System.UserProfile.GlobalizationPreferences.HomeGeographicRegion,
                "CN", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    internal static IReadOnlyList<UpdateDownloadSource> Prioritize(
        IReadOnlyList<UpdateDownloadSource> plan, bool mainland, string? lastVerifiedHost)
    {
        // A verified publication puts the domestic copy first so earlier clients
        // also sample it. Reserve two of four probe slots for the direct hosts.
        if (plan.Count >= 2 && IsDomesticPair(plan[0], plan[1]))
        {
            bool domesticFirst = string.Equals(lastVerifiedHost, plan[0].HostName, StringComparison.OrdinalIgnoreCase) ||
                mainland && !string.Equals(lastVerifiedHost, plan[1].HostName, StringComparison.OrdinalIgnoreCase);
            int end = 2;
            while (end < plan.Count && plan[end].IsAccelerated) end++;
            return [plan[domesticFirst ? 0 : 1], plan[domesticFirst ? 1 : 0],
                .. plan.Skip(2).Take(end - 2).OrderByDescending(s =>
                    string.Equals(s.HostName, lastVerifiedHost, StringComparison.OrdinalIgnoreCase)),
                .. plan.Skip(end)];
        }

        // Keep the publisher's package order. A remembered host can only move an
        // existing entry inside its own GitHub group, never supply a URL.
        if (plan.Count < 2 || (!mainland && string.IsNullOrEmpty(lastVerifiedHost))) return plan;
        var ordered = new List<UpdateDownloadSource>(plan.Count);
        for (int i = 0; i < plan.Count;)
        {
            int first = i++;
            while (i < plan.Count && plan[i].IsAccelerated) i++;
            if (i == first + 1 || !GitHubAcceleratorPolicy.CanAccelerate(plan[first].Url))
            {
                for (int j = first; j < i; j++) ordered.Add(plan[j]);
                continue;
            }
            ordered.AddRange(plan.Skip(first).Take(i - first)
                .OrderByDescending(s => string.Equals(s.HostName, lastVerifiedHost, StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(s => mainland && s.IsAccelerated));
        }
        return ordered;
    }

    // Only reorder the two entries supplied by the manifest. Never manufacture a
    // mirror from the region, a preference, a network response or a guessed owner.
    internal static bool IsDomesticPair(UpdateDownloadSource mirror, UpdateDownloadSource origin)
    {
        const string prefix = "https://github.com/Yourkaikai/Melos/releases/download/";
        return !mirror.IsAccelerated && !origin.IsAccelerated &&
            origin.Url.StartsWith(prefix, StringComparison.Ordinal) &&
            mirror.Url.StartsWith("https://cnb.cool/", StringComparison.Ordinal) &&
            mirror.Url.EndsWith("/-/releases/download/" + origin.Url[prefix.Length..], StringComparison.Ordinal);
    }

    /// <summary>
    /// 按清单顺序展开完整尝试序列：每条直链后面紧跟它自己的加速候选。
    ///
    /// 前四个地址参与下载前选路。测速结果相同或无法测速时按此顺序尝试。
    /// Expands the full attempt sequence in manifest order, with each direct link followed by its own accelerator
    /// candidates.
    ///
    /// The first four URLs are sampled. This order breaks ties and prioritizes unmeasured fallbacks.
    /// </summary>
    /// <param name="manifest">清单；为 null 时没有可尝试来源。/ Manifest; null means nothing can be tried.</param>
    /// <returns>去重后的尝试序列。/ Deduplicated attempt sequence.</returns>
    public static IReadOnlyList<UpdateDownloadSource> BuildDownloadPlan(UpdateManifest? manifest)
    {
        if (manifest is null || manifest.Packages.Count == 0)
        {
            return [];
        }

        var plan = new List<UpdateDownloadSource>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var package in manifest.Packages)
        {
            AddSource(plan, seen, package.Url, isAccelerated: false);

            foreach (var accelerated in GitHubAcceleratorPolicy.Expand(package.Url, manifest.Accelerators))
            {
                AddSource(plan, seen, accelerated, isAccelerated: true);
            }
        }

        return plan;
    }

    /// <summary>
    /// 选择下一个尚未尝试的来源。
    /// Selects the next source that has not been attempted yet.
    /// </summary>
    /// <param name="plan">完整尝试序列。/ Full attempt sequence.</param>
    /// <param name="attemptedUrls">本次运行中已经失败过的地址。/ Addresses that already failed during this run.</param>
    /// <returns>下一个来源；没有剩余来源时为 null。/ The next source, or null when none is left.</returns>
    public static UpdateDownloadSource? SelectNext(
        IReadOnlyList<UpdateDownloadSource> plan,
        IReadOnlyCollection<string>? attemptedUrls)
    {
        foreach (var source in plan)
        {
            if (attemptedUrls is null || !attemptedUrls.Contains(source.Url))
            {
                return source;
            }
        }

        return null;
    }

    /// <summary>
    /// 是否已经没有可尝试的自动下载来源（清单没给安装包，或所有来源都已失败）。
    /// Whether no automatic download source is left, either because the manifest offered none or because every
    /// source failed.
    /// </summary>
    /// <param name="plan">完整尝试序列。/ Full attempt sequence.</param>
    /// <param name="attemptedUrls">已经失败过的地址。/ Addresses that already failed.</param>
    public static bool IsManualOnly(
        IReadOnlyList<UpdateDownloadSource> plan,
        IReadOnlyCollection<string>? attemptedUrls) =>
        SelectNext(plan, attemptedUrls) is null;

    private static void AddSource(
        List<UpdateDownloadSource> plan,
        HashSet<string> seen,
        string url,
        bool isAccelerated)
    {
        if (!seen.Add(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return;
        }

        plan.Add(new UpdateDownloadSource(url, uri.Host.ToLowerInvariant(), isAccelerated));
    }
}
