using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using AFMediaBar.Classes.Models;
using AFMediaBar.Classes.Settings;
using Lyricify.Lyrics.Providers.Web.QQMusic;
using Lyricify.Lyrics.Searchers;
using Lyricify.Lyrics.Searchers.Helpers;

namespace AFMediaBar.Classes.Services.Lyrics;

internal static class QQMusicCatalogLookup
{
    private const int MaxResolvedMidsPerQuery = 3;

    private sealed record Suggestion(string? Mid, string? Name, string? Singer);
    private sealed record SongSuggestions(Suggestion[]? Itemlist);
    private sealed record SuggestionsData(SongSuggestions? Song);
    private sealed record Suggestions(int? Code, SuggestionsData? Data);

    // Smartbox often returns a precise MID in one query while u.y.qq.com desktop search
    // returns code=2001 or the SDK search returns no results. Always inspect full song
    // details before accepting any suggestion.
    internal static async Task<QQMusicSearchResult?> FindAsync(
        Api api, LyricsRequest request, CancellationToken cancellationToken) =>
        (await FindCandidateAsync(api, request,
            LyricsSourcePolicy.ResolvePreferredSourceName(request.SourceAppId) == LyricsSourceCatalog.QQMusic,
            cancellationToken)).Candidate;

    internal static Task<(QQMusicSearchResult? Candidate, bool Ambiguous)> FindWithStatusAsync(
        Api api, LyricsRequest request, CancellationToken cancellationToken) =>
        FindCandidateAsync(api, request, requireSameRelease: true, cancellationToken);

    private static Task<(QQMusicSearchResult? Candidate, bool Ambiguous)> FindCandidateAsync(
        Api api, LyricsRequest request, bool requireSameRelease, CancellationToken cancellationToken) =>
        FindCandidateAsync(
            request,
            requireSameRelease,
            cancellationToken,
            LyricsHttpClients.Catalog,
            async (mid, token) =>
            {
                var detail = await LyricifyHttpTimeoutConfig
                    .AwaitObservingFaultAsync(api.GetSong(mid), token)
                    .ConfigureAwait(false);
                var song = detail?.Data?.FirstOrDefault();
                if (detail?.Code != 0 || song?.Mid != mid || string.IsNullOrWhiteSpace(song.Id) ||
                    song.Singer is null || song.Album is null)
                    return null;
                return new QQMusicSearchResult(song);
            });

    internal static async Task<(QQMusicSearchResult? Candidate, bool Ambiguous)> FindCandidateAsync(
        LyricsRequest request,
        bool requireSameRelease,
        CancellationToken cancellationToken,
        HttpClient httpClient,
        Func<string, CancellationToken, Task<QQMusicSearchResult?>> loadSongDetail)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(TimeSpan.FromMilliseconds(1500));
        var cleanedTitle = LyricsMatchPolicy.WithoutTitleTranslation(LyricsSearch.CleanTitle(request.Title));
        var primaryArtist = LyricsSearch.CleanArtist(request.Artist, request.ArtistSeparators);
        var queries = BuildSmartboxQueries(request, cleanedTitle, primaryArtist);

        try
        {
            foreach (var rawQuery in queries)
            {
                budget.Token.ThrowIfCancellationRequested();
                var escaped = Uri.EscapeDataString(rawQuery);
                var suggestions = await httpClient.GetFromJsonAsync<Suggestions>(
                    $"https://c.y.qq.com/splcloud/fcgi-bin/smartbox_new.fcg?format=json&key={escaped}",
                    budget.Token).ConfigureAwait(false);
                if (suggestions?.Code != 0 || suggestions.Data?.Song?.Itemlist is not { } items || items.Length == 0)
                    continue;

                var (mids, _) = SelectSuggestionMids(request, cleanedTitle, items);
                if (mids.Length == 0)
                    continue;

                var verified = new List<QQMusicSearchResult>();
                var track = LyricsSearch.ToTrackMetadata(request);
                var minimumMatch = LyricsMatchPolicy.ToMinimumMatch(request.MatchStrictness);
                foreach (var mid in mids.Take(MaxResolvedMidsPerQuery))
                {
                    budget.Token.ThrowIfCancellationRequested();
                    var candidate = await loadSongDetail(mid, budget.Token).ConfigureAwait(false);
                    if (candidate is null)
                        continue;
                    if (requireSameRelease && !MatchesRecording(request, candidate))
                        continue;

                    var sdkScore = CompareHelper.CompareTrack(track, candidate);
                    var policyScore = LyricsMatchPolicy.Evaluate(track, candidate, request.ArtistSeparators);
                    candidate.MatchType = request.MatchStrictness == LyricsMatchStrictness.Exact
                        ? sdkScore
                        : (requireSameRelease ? (policyScore > sdkScore ? policyScore : sdkScore) : policyScore);
                    if (candidate.MatchType != CompareHelper.MatchType.NoMatch && candidate.MatchType >= minimumMatch)
                        verified.Add(candidate);
                }

                var distinct = verified.DistinctBy(static c => c.Mid, StringComparer.Ordinal).ToArray();
                if (distinct.Length == 1)
                    return (distinct[0], false);
                if (distinct.Length > 1)
                    return (null, true);
            }

            return (null, false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return (null, false);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or Newtonsoft.Json.JsonException)
        {
            return (null, false);
        }
    }

    internal static string[] BuildSmartboxQueries(LyricsRequest request, string cleanedTitle, string primaryArtist)
    {
        var list = new List<string>(2);
        var exact = $"{request.Title} {request.Artist}".Trim();
        if (exact.Length > 0)
            list.Add(exact);

        var cleaned = $"{cleanedTitle} {primaryArtist}".Trim();
        if (cleaned.Length > 0 && !list.Contains(cleaned, StringComparer.OrdinalIgnoreCase))
            list.Add(cleaned);

        return list.ToArray();
    }

    private static bool AllowsBilingualAlias(LyricsRequest request) =>
        LyricsSearch.ToDurationMilliseconds(request.DurationSeconds) is > 0 &&
        request.MatchStrictness != LyricsMatchStrictness.Exact;

    private static (string[] Mids, bool ExactTitleMatches) SelectSuggestionMids(
        LyricsRequest request, string cleanedTitle, Suggestion[] items)
    {
        var exactMids = items.Where(s => SameText(request.Title, s.Name) &&
                                         SameArtists(request, s.Singer?.Split('/'), allowAlias: false) &&
                                         !string.IsNullOrWhiteSpace(s.Mid))
            .Select(s => s.Mid!)
            .Distinct(StringComparer.Ordinal)
            .Take(MaxResolvedMidsPerQuery)
            .ToArray();
        if (exactMids.Length > 0)
            return (exactMids, true);

        // QQ Smartbox returns base song names (e.g. omitting "(Live)" or bilingual translation suffixes);
        // allow cleaned/bilingual pre-filtering only as a fetch hint—every returned MID still undergoes
        // full GetSong() detail verification via MatchesRecording / LyricsMatchPolicy.Evaluate.
        var allowAlias = AllowsBilingualAlias(request);
        var hasCleanedHint = !string.IsNullOrWhiteSpace(cleanedTitle) && !SameText(request.Title, cleanedTitle);
        if (!hasCleanedHint && !allowAlias)
            return ([], false);

        var cleanedMids = items.Where(s =>
                ((hasCleanedHint && SameText(cleanedTitle, s.Name)) ||
                 (allowAlias && QQMusicDesktopCatalog.SameLabel(request.Title, s.Name, allowAlias: true))) &&
                SameArtists(request, s.Singer?.Split('/'), allowAlias) &&
                !string.IsNullOrWhiteSpace(s.Mid))
            .Select(s => s.Mid!)
            .Distinct(StringComparer.Ordinal)
            .Take(MaxResolvedMidsPerQuery)
            .ToArray();
        return (cleanedMids, false);
    }

    internal static bool MatchesRecording(LyricsRequest request, QQMusicSearchResult candidate) =>
        MatchesRecording(request, candidate.Title, candidate.Artists, candidate.Album, candidate.DurationMs);

    internal static bool MatchesRecording(
        LyricsRequest request, string? title, string[]? artists, string? album, double? durationMs)
    {
        var allowAlias = AllowsBilingualAlias(request);
        return QQMusicDesktopCatalog.SameLabel(request.Title, title, allowAlias) &&
            SameArtists(request, artists, allowAlias) &&
            (string.IsNullOrWhiteSpace(request.Album) || QQMusicDesktopCatalog.SameLabel(request.Album, album, allowAlias)) &&
            (LyricsSearch.ToDurationMilliseconds(request.DurationSeconds) is not { } expectedMs ||
             durationMs is > 0 && Math.Abs(durationMs.Value - expectedMs) <= 2000);
    }

    // Keep version suffixes and all credited singers. QQ song detail reports whole seconds.
    private static bool SameText(string? left, string? right) => !string.IsNullOrWhiteSpace(left) &&
        string.Equals(left.Trim().Normalize(NormalizationForm.FormKC),
            right?.Trim().Normalize(NormalizationForm.FormKC), StringComparison.OrdinalIgnoreCase);

    private static bool SameArtists(LyricsRequest request, string[]? singers, bool allowAlias = false)
    {
        if (singers is not { Length: > 0 })
            return false;
        if (QQMusicDesktopCatalog.SameLabel(request.Artist, string.Join("/", singers), allowAlias))
            return true;

        var separators = request.ArtistSeparators ?? ArtistSeparatorSettings.Default.Separators;
        var expected = ArtistSeparatorPolicy.Split(request.Artist, separators);
        return expected.Length == singers.Length &&
            expected.Zip(singers, (exp, act) => QQMusicDesktopCatalog.SameLabel(exp, act, allowAlias)).All(match => match);
    }
}
