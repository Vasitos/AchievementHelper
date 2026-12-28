using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;
using System.Text;
using AchievementHelper.Localization;
using AchievementHelper.Models;

namespace AchievementHelper.Services;

/// <summary>
/// Free, no-AI-key guide aggregator that pulls achievement walkthroughs from Steam Community Guides
/// and public web/wiki search snippets, always preserving clickable source URLs.
/// </summary>
public sealed class AchievementGuideService
{
    private readonly SteamService _steamService;
    private readonly SettingsService _settingsService;
    private readonly AiGuideSummarizer _aiSummarizer;
    private readonly ConcurrentDictionary<int, List<ParsedGuideDetail>> _masterGuidesByApp = new();
    private readonly ConcurrentDictionary<string, ParsedGuideDetail> _parsedGuideCache = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<int, SemaphoreSlim> _appGuideLocks = new();
    private Dictionary<string, AchievementGuide>? _persistedCache;
    private long _steamPausedUntil;

    public AchievementGuideService(SteamService steamService, SettingsService settingsService, HttpClient? aiHttp = null)
    {
        _steamService = steamService;
        _settingsService = settingsService;
        // Models take longer than Steam to answer, above all the free and the local ones.
        _aiSummarizer = new AiGuideSummarizer(aiHttp ?? new HttpClient { Timeout = TimeSpan.FromSeconds(90) });
    }

    public Task TestAiAsync(AppSettings settings, CancellationToken ct) => _aiSummarizer.TestAsync(settings, ct);

    public Task<IReadOnlyList<string>> ListAiModelsAsync(AppSettings settings, CancellationToken ct) => _aiSummarizer.ListModelsAsync(settings, ct);

    /// <summary>Exposes the 90-second AI client so collectible checklists reuse the same timeout and providers.</summary>
    public Task<string?> AskAiAsync(AppSettings settings, string prompt, CancellationToken ct = default) =>
        _aiSummarizer.AskAsync(settings, prompt, ct);

    /// <summary>
    /// Harvests full, untruncated Steam Community Guide sections and public web/wiki guide pages
    /// for a collectible, power, or multi-step achievement so checklists can cover 72–300+ items.
    /// </summary>
    public async Task<ChecklistSourceBundle> HarvestChecklistSourcesAsync(
        SteamGame game,
        AchievementItem achievement,
        AchievementGuide guide,
        CancellationToken ct = default)
    {
        var candidateNames = BuildCandidateNames(achievement);
        var subjectKeywords = ChecklistGenerator.ExtractSubjectKeywords(achievement);
        var matchTerms = candidateNames.Concat(subjectKeywords).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var expectedCount = ChecklistGenerator.DetectExpectedCount(achievement, guide);
        var primarySubject = subjectKeywords.FirstOrDefault()
            ?? (achievement.HasDifferentEnglishName ? achievement.DisplayNameEnglish : achievement.DisplayName);

        var guideUrls = new List<string>();
        var steamQueries = new List<string>();
        if (expectedCount is int count && !string.IsNullOrWhiteSpace(primarySubject))
            steamQueries.Add($"{count} {primarySubject}");
        steamQueries.AddRange(subjectKeywords);
        steamQueries.AddRange(candidateNames.Take(2));

        foreach (var q in steamQueries.Distinct(StringComparer.OrdinalIgnoreCase).Take(4))
        {
            if (guideUrls.Count >= 6)
                break;
            var hits = await SearchSteamGuidesAsync(game.AppId, q, ct).ConfigureAwait(false);
            var ranked = hits
                .Where(h => !IsUnrelatedDlcGuide(h.Title, achievement))
                .OrderByDescending(h => IsDedicatedGuideForTarget(h.Title, matchTerms))
                .ThenByDescending(h => expectedCount is int c && h.Title.Contains(c.ToString(), StringComparison.Ordinal))
                .Take(3);

            foreach (var hit in ranked)
            {
                var baseUrl = StripFragment(hit.Url);
                if (!guideUrls.Contains(baseUrl, StringComparer.OrdinalIgnoreCase))
                    guideUrls.Add(baseUrl);
            }
        }

        foreach (var src in guide.Sources)
        {
            var baseUrl = StripFragment(src.Url);
            if (baseUrl.Contains("steamcommunity.com/sharedfiles/filedetails", StringComparison.OrdinalIgnoreCase)
                && !IsUnrelatedDlcGuide(src.Title, achievement)
                && !guideUrls.Contains(baseUrl, StringComparer.OrdinalIgnoreCase))
                guideUrls.Add(baseUrl);
        }

        var details = new List<ParsedGuideDetail>();
        foreach (var url in guideUrls.Take(5))
        {
            var detail = await FetchAndParseGuideAsync(url, ct).ConfigureAwait(false);
            if (detail is not null && detail.Sections.Count > 0 && !IsUnrelatedDlcGuide(detail.Title, achievement))
                details.Add(detail);
        }

        if (_masterGuidesByApp.TryGetValue(game.AppId, out var masters))
        {
            foreach (var m in masters)
            {
                if (!IsUnrelatedDlcGuide(m.Title, achievement)
                    && !details.Any(d => d.BaseUrl.Equals(m.BaseUrl, StringComparison.OrdinalIgnoreCase)))
                    details.Add(m);
            }
        }

        var dedicatedDetails = details.Where(d => IsDedicatedGuideForTarget(d.Title, matchTerms)).ToList();
        var orderedDetails = dedicatedDetails.Count > 0 ? dedicatedDetails : details;

        var sections = new List<ChecklistSourceSection>();
        var references = new List<GuideSourceLink>();
        var seenSectionUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var detail in orderedDetails)
        {
            var isDedicatedGuide = IsDedicatedGuideForTarget(detail.Title, matchTerms);
            var matchedAny = false;

            foreach (var sec in detail.Sections)
            {
                if (string.IsNullOrWhiteSpace(sec.CleanText) || StructuredChecklistExtractor.IsBoilerplateSectionTitle(sec.Title))
                    continue;

                var sectionMatches = isDedicatedGuide
                    || matchTerms.Any(t => t.Length >= 4 && (sec.Title.Contains(t, StringComparison.OrdinalIgnoreCase)
                                                             || sec.CleanText.Contains(t, StringComparison.OrdinalIgnoreCase)));
                if (!sectionMatches)
                    continue;

                var sectionUrl = string.IsNullOrWhiteSpace(sec.SectionId) ? detail.BaseUrl : $"{detail.BaseUrl}#{sec.SectionId}";
                if (seenSectionUrls.Add(sectionUrl))
                {
                    sections.Add(new ChecklistSourceSection(detail.Title, sec.Title, sectionUrl, sec.CleanText, isDedicatedGuide));
                    matchedAny = true;
                }
            }

            if (matchedAny)
            {
                references.Add(new GuideSourceLink
                {
                    Title = detail.Title,
                    Url = detail.BaseUrl,
                    SourceName = L.T("Guía de Steam Community"),
                    IsDirectReference = true
                });
            }
        }

        // Search web/wikis/maps for full location guides (PowerPyx, IGN, Fandom, Game8, etc.) with clean unquoted query for DuckDuckGo HTML.
        var webQuery = expectedCount is int expCount
            ? $"{game.Name} all {expCount} {primarySubject} locations guide"
            : $"{game.Name} all {primarySubject} locations guide";
        var webHits = await SearchDuckDuckGoAsync(webQuery, ct).ConfigureAwait(false);
        foreach (var hit in webHits.Take(4))
        {
            references.Add(new GuideSourceLink
            {
                Title = hit.Title,
                Url = hit.Url,
                SourceName = string.IsNullOrWhiteSpace(hit.Domain) ? L.T("Búsqueda Web / Wiki") : hit.Domain,
                IsDirectReference = true
            });
        }

        // If Steam guides didn't reach the expected collectible count (e.g. only 8 of 72 found), fetch and parse
        // the top public web/wiki guide pages so we can extract all 72/122/243 items!
        var steamContext = ChecklistGenerator.BuildExtractionContext(achievement);
        var steamCount = StructuredChecklistExtractor.Extract(sections, steamContext).Count;
        var needsWebHarvest = expectedCount is int target ? steamCount < (int)(target * 0.7) : steamCount < 5;

        if (needsWebHarvest)
        {
            var webCandidates = webHits
                .Where(h => !IsUnrelatedDlcGuide(h.Title, achievement) && IsFetchableWebGuideUrl(h.Url))
                .OrderByDescending(h => ScoreWebGuideDomain(h.Domain))
                .Take(3);

            foreach (var hit in webCandidates)
            {
                var webHtml = await FetchPublicWebGuideHtmlAsync(hit.Url, ct).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(webHtml))
                    continue;

                var webSections = WebGuideHtmlParser.ExtractSections(webHtml, hit.Url, hit.Title);
                if (webSections.Count > 0)
                    sections.AddRange(webSections);

                // If this page is a wiki hub (e.g. IGN's "Chirpers" linking to Vavilov, VDNH, Forester Village sub-pages),
                // follow up to 6 same-domain zone sub-pages to collect all items across every area!
                var subLinks = WebGuideHtmlParser.ExtractSubGuideLinks(webHtml, hit.Url, matchTerms);
                foreach (var subUrl in subLinks.Take(6))
                {
                    var subHtml = await FetchPublicWebGuideHtmlAsync(subUrl, ct).ConfigureAwait(false);
                    if (string.IsNullOrWhiteSpace(subHtml))
                        continue;
                    var subSections = WebGuideHtmlParser.ExtractSections(subHtml, subUrl, hit.Title);
                    if (subSections.Count > 0)
                        sections.AddRange(subSections);
                }
            }
        }

        // Fallback to the already-loaded guide text if deep harvesting returned no sections.
        if (sections.Count == 0)
        {
            var rawText = string.IsNullOrWhiteSpace(guide.RawSourceText) ? guide.SummaryText : guide.RawSourceText;
            var fallbackUrl = guide.Sources.FirstOrDefault(s => !string.IsNullOrWhiteSpace(s.Url))?.Url
                ?? guide.FallbackSearchLinks.FirstOrDefault()?.Url
                ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(rawText) && !string.IsNullOrWhiteSpace(fallbackUrl))
                sections.Add(new ChecklistSourceSection(achievement.DisplayName, string.Empty, fallbackUrl, rawText));
        }

        references.AddRange(guide.Sources);
        references.Add(new GuideSourceLink
        {
            Title = L.T("Buscar mapa y ubicaciones: {0}", primarySubject),
            Url = $"https://duckduckgo.com/?q={Uri.EscapeDataString($"\"{game.Name}\" \"{primarySubject}\" all locations map guide")}",
            SourceName = L.T("Mapa / Ubicaciones"),
            IsDirectReference = false
        });
        references.Add(new GuideSourceLink
        {
            Title = L.T("Buscar videoguía: {0}", primarySubject),
            Url = $"https://www.youtube.com/results?search_query={Uri.EscapeDataString($"{game.Name} {primarySubject} all locations guide")}",
            SourceName = "YouTube",
            IsDirectReference = false
        });

        var dedupedRefs = references
            .Where(r => !string.IsNullOrWhiteSpace(r.Url))
            .DistinctBy(r => r.Url, StringComparer.OrdinalIgnoreCase)
            .Take(8)
            .ToList();

        return new ChecklistSourceBundle(sections, dedupedRefs);
    }

    /// <summary>
    /// Harvests sections directly from a user-supplied Steam Community Guide or public web/wiki URL
    /// (following wiki hub sub-pages automatically when applicable).
    /// </summary>
    public async Task<ChecklistSourceBundle?> HarvestChecklistFromUrlAsync(
        string url,
        AchievementItem achievement,
        CancellationToken ct = default)
    {
        if (!Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            return null;

        var cleanUrl = StripFragment(uri.AbsoluteUri);
        var sections = new List<ChecklistSourceSection>();
        var refs = new List<GuideSourceLink>
        {
            new() { Title = uri.Host, Url = cleanUrl, SourceName = uri.Host, IsDirectReference = true }
        };

        if (cleanUrl.Contains("steamcommunity.com/sharedfiles/filedetails", StringComparison.OrdinalIgnoreCase))
        {
            var detail = await FetchAndParseGuideAsync(cleanUrl, ct).ConfigureAwait(false);
            if (detail is not null)
            {
                refs[0] = new GuideSourceLink { Title = detail.Title, Url = detail.BaseUrl, SourceName = L.T("Guía de Steam Community"), IsDirectReference = true };
                foreach (var sec in detail.Sections)
                {
                    if (string.IsNullOrWhiteSpace(sec.CleanText) || StructuredChecklistExtractor.IsBoilerplateSectionTitle(sec.Title))
                        continue;
                    var secUrl = string.IsNullOrWhiteSpace(sec.SectionId) ? detail.BaseUrl : $"{detail.BaseUrl}#{sec.SectionId}";
                    sections.Add(new ChecklistSourceSection(detail.Title, sec.Title, secUrl, sec.CleanText, IsDedicatedGuide: true));
                }
            }
        }
        else
        {
            var html = await FetchPublicWebGuideHtmlAsync(cleanUrl, ct).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(html))
                return null;

            sections.AddRange(WebGuideHtmlParser.ExtractSections(html, cleanUrl, uri.Host));
            var matchTerms = BuildCandidateNames(achievement)
                .Concat(ChecklistGenerator.ExtractSubjectKeywords(achievement))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            foreach (var subUrl in WebGuideHtmlParser.ExtractSubGuideLinks(html, cleanUrl, matchTerms).Take(6))
            {
                var subHtml = await FetchPublicWebGuideHtmlAsync(subUrl, ct).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(subHtml))
                    sections.AddRange(WebGuideHtmlParser.ExtractSections(subHtml, subUrl, uri.Host));
            }
        }

        return sections.Count > 0 ? new ChecklistSourceBundle(sections, refs) : null;
    }

    private static string StripFragment(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return string.Empty;
        var hash = url.IndexOf('#');
        return (hash >= 0 ? url[..hash] : url).Trim();
    }

    /// <summary>
    /// True when a Steam guide title specifically targets this achievement/collectible (e.g. "All 72 Chirpers")
    /// rather than being a general 100% all-achievements omnibus guide.
    /// </summary>
    public static bool IsDedicatedGuideForTarget(string? guideTitle, IReadOnlyList<string> matchTerms)
    {
        if (string.IsNullOrWhiteSpace(guideTitle))
            return false;

        if (guideTitle.Contains("100%", StringComparison.OrdinalIgnoreCase)
            || guideTitle.Contains("All Achievements", StringComparison.OrdinalIgnoreCase)
            || guideTitle.Contains("Todos los logros", StringComparison.OrdinalIgnoreCase))
            return false;

        return matchTerms.Any(t => t.Length >= 4 && guideTitle.Contains(t, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsUnrelatedDlcGuide(string? guideTitle, AchievementItem achievement)
    {
        if (string.IsNullOrWhiteSpace(guideTitle))
            return false;

        // Never reject a guide whose title explicitly mentions THIS achievement (e.g. "ARCHIVIST and LEGACY-Part 1").
        if ((!string.IsNullOrWhiteSpace(achievement.DisplayName) && achievement.DisplayName.Length >= 4 && guideTitle.Contains(achievement.DisplayName, StringComparison.OrdinalIgnoreCase))
            || (!string.IsNullOrWhiteSpace(achievement.DisplayNameEnglish) && achievement.DisplayNameEnglish.Length >= 4 && guideTitle.Contains(achievement.DisplayNameEnglish, StringComparison.OrdinalIgnoreCase)))
            return false;

        var achText = $"{achievement.DisplayName} {achievement.DisplayNameEnglish} {achievement.Description}";
        if (achText.Contains("DLC", StringComparison.OrdinalIgnoreCase))
            return false;

        return guideTitle.Contains("DLC", StringComparison.OrdinalIgnoreCase)
               || (guideTitle.Contains("Limbo", StringComparison.OrdinalIgnoreCase) && !achText.Contains("Limbo", StringComparison.OrdinalIgnoreCase))
               || (guideTitle.Contains("Annihilation Instinct", StringComparison.OrdinalIgnoreCase) && !achText.Contains("Annihilation", StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsFetchableWebGuideUrl(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            return false;

        var host = uri.Host;
        return !host.Contains("youtube.com", StringComparison.OrdinalIgnoreCase)
               && !host.Contains("youtu.be", StringComparison.OrdinalIgnoreCase)
               && !host.Contains("reddit.com", StringComparison.OrdinalIgnoreCase)
               && !host.Contains("twitter.com", StringComparison.OrdinalIgnoreCase)
               && !host.Contains("x.com", StringComparison.OrdinalIgnoreCase)
               && !host.Contains("tiktok.com", StringComparison.OrdinalIgnoreCase)
               && !host.Contains("twitch.tv", StringComparison.OrdinalIgnoreCase)
               && !host.Contains("store.steampowered.com", StringComparison.OrdinalIgnoreCase);
    }

    private static int ScoreWebGuideDomain(string? domain)
    {
        if (string.IsNullOrWhiteSpace(domain))
            return 0;

        if (domain.Contains("powerpyx", StringComparison.OrdinalIgnoreCase)) return 100;
        if (domain.Contains("fandom.com", StringComparison.OrdinalIgnoreCase) || domain.Contains("wiki", StringComparison.OrdinalIgnoreCase)) return 90;
        if (domain.Contains("ign.com", StringComparison.OrdinalIgnoreCase)) return 85;
        if (domain.Contains("game8", StringComparison.OrdinalIgnoreCase) || domain.Contains("gamesradar", StringComparison.OrdinalIgnoreCase)) return 80;
        if (domain.Contains("trueachievements", StringComparison.OrdinalIgnoreCase) || domain.Contains("truesteamachievements", StringComparison.OrdinalIgnoreCase)) return 75;
        if (domain.Contains("polygon.com", StringComparison.OrdinalIgnoreCase) || domain.Contains("eurogamer", StringComparison.OrdinalIgnoreCase)) return 70;
        return 30;
    }

    private async Task<string?> FetchPublicWebGuideHtmlAsync(string url, CancellationToken ct)
    {
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(8));

            // Fandom wikis expose clean article HTML via MediaWiki's public parse API (avoids sidebar/ad noise).
            if (WebGuideHtmlParser.TryBuildFandomApiUrl(url) is { } fandomApiUrl)
            {
                using var apiReq = new HttpRequestMessage(HttpMethod.Get, fandomApiUrl);
                using var apiResp = await _steamService.Http.SendAsync(apiReq, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token).ConfigureAwait(false);
                if (apiResp.IsSuccessStatusCode && !(apiResp.Content.Headers.ContentLength > 2_000_000))
                {
                    var json = await apiResp.Content.ReadAsStringAsync(timeoutCts.Token).ConfigureAwait(false);
                    var parsedHtml = WebGuideHtmlParser.ExtractMediaWikiParsedHtml(json);
                    if (!string.IsNullOrWhiteSpace(parsedHtml))
                        return parsedHtml;
                }
            }

            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.AcceptLanguage.ParseAdd("en-US,en;q=0.9,es;q=0.8");
            using var resp = await _steamService.Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
                return null;
            if (resp.Content.Headers.ContentLength > 2_000_000)
                return null;
            return await resp.Content.ReadAsStringAsync(timeoutCts.Token).ConfigureAwait(false);
        }
        catch when (!ct.IsCancellationRequested)
        {
            return null;
        }
    }
    public async Task<AchievementGuide> GetGuideForAchievementAsync(
        SteamGame game,
        AchievementItem achievement,
        bool forceRefresh = false,
        AppSettings? aiSettings = null,
        CancellationToken ct = default)
    {
        _persistedCache ??= await _settingsService.LoadGuidesCacheAsync(ct).ConfigureAwait(false);

        var cacheKey = SettingsService.BuildCacheKey(game.AppId, achievement.ApiName);
        if (!forceRefresh && _persistedCache.TryGetValue(cacheKey, out var cached) && cached.Language == L.Language && (cached.AiUsedOnlySources || !cached.IsAiEnhanced))
            return cached.AiFailed ? await SummarizeAndSaveAsync(cached, cacheKey, game, achievement, aiSettings, ct).ConfigureAwait(false) : cached;

        var candidateNames = BuildCandidateNames(achievement);
        var excerpts = new List<ExtractedGuideExcerpt>();

        // 1. Search comprehensive game-level 100% achievement guides (cached per AppId)
        var masterGuides = await GetOrLoadMasterGuidesAsync(game.AppId, ct).ConfigureAwait(false);
        foreach (var guide in masterGuides)
        {
            excerpts.AddRange(SteamGuideHtmlParser.FindAchievementExcerptsInGuide(guide, candidateNames));
        }

        // 2. Specific Steam Community Guides search for this achievement name
        if (excerpts.Count < 2)
        {
            var searchTerms = new List<string> { achievement.DisplayName };
            if (achievement.HasDifferentEnglishName)
                searchTerms.Add(achievement.DisplayNameEnglish);

            foreach (var term in searchTerms.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (excerpts.Count >= 3)
                    break;

                var specificResults = await SearchSteamGuidesAsync(game.AppId, term, ct).ConfigureAwait(false);
                foreach (var hit in specificResults.Take(2))
                {
                    var detail = await FetchAndParseGuideAsync(hit.Url, ct).ConfigureAwait(false);
                    if (detail is null) continue;
                    excerpts.AddRange(SteamGuideHtmlParser.FindAchievementExcerptsInGuide(detail, candidateNames));
                }
            }
        }

        // Deduplicate excerpts by source URL + text prefix
        var topExcerpts = excerpts
            .OrderByDescending(e => e.MatchScore)
            .ThenByDescending(e => e.ExcerptText.Length)
            .DistinctBy(e => e.SourceUrl)
            .Take(2)
            .ToList();

        // 3. Web/Wiki fallback snippets (TrueSteamAchievements, Fandom, Reddit, etc.)
        var webSnippets = new List<WebSearchResultItem>();
        if (topExcerpts.Count < 2)
        {
            var primaryName = achievement.HasDifferentEnglishName
                ? achievement.DisplayNameEnglish
                : achievement.DisplayName;
            var query = $"\"{game.Name}\" \"{primaryName}\" achievement guide{(L.Language == L.English ? "" : $" OR {L.AchievementsSearchWord}")}";
            webSnippets = await SearchDuckDuckGoAsync(query, ct).ConfigureAwait(false);
        }

        var sources = new List<GuideSourceLink>();
        var imageUrls = new List<string>();
        var summaryBuilder = new StringBuilder();

        if (topExcerpts.Count > 0)
        {
            foreach (var ex in topExcerpts)
            {
                summaryBuilder.AppendLine(L.T("📘 Guía de Steam: «{0}» — {1}", ex.GuideTitle, ex.SectionTitle));
                summaryBuilder.AppendLine(ex.ExcerptText);
                summaryBuilder.AppendLine();

                if (ex.ImageUrls is not null)
                {
                    foreach (var img in ex.ImageUrls)
                    {
                        if (!imageUrls.Contains(img, StringComparer.OrdinalIgnoreCase) && imageUrls.Count < 6)
                            imageUrls.Add(img);
                    }
                }

                sources.Add(new GuideSourceLink
                {
                    Title = $"{ex.GuideTitle} ({ex.SectionTitle})",
                    Url = ex.SourceUrl,
                    SourceName = L.T("Guía de Steam Community"),
                    IsDirectReference = true
                });
            }
        }

        if (webSnippets.Count > 0)
        {
            foreach (var web in webSnippets.Take(3))
            {
                if (!string.IsNullOrWhiteSpace(web.Snippet))
                {
                    summaryBuilder.AppendLine($"🌐 {web.Title} ({web.Domain})");
                    summaryBuilder.AppendLine(web.Snippet);
                    summaryBuilder.AppendLine();
                }

                sources.Add(new GuideSourceLink
                {
                    Title = web.Title,
                    Url = web.Url,
                    SourceName = string.IsNullOrWhiteSpace(web.Domain) ? L.T("Búsqueda Web / Wiki") : web.Domain,
                    IsDirectReference = true
                });
            }
        }

        bool hasExtracted = topExcerpts.Count > 0 || webSnippets.Any(w => !string.IsNullOrWhiteSpace(w.Snippet));
        if (!hasExtracted)
        {
            summaryBuilder.AppendLine(
                L.T("No se pudo extraer un fragmento directo automático para este logro (puede ser un logro muy nuevo o estar en una guía con formato de imagen)."));
            summaryBuilder.AppendLine(
                L.T("Usa los enlaces directos de abajo para abrir las guías de Steam, wikis o videoguías en tu navegador."));
        }

        var fallbackLinks = BuildFallbackLinks(game, achievement);
        var rawText = summaryBuilder.ToString().Trim();
        var result = new AchievementGuide
        {
            AchievementApiName = achievement.ApiName,
            Language = L.Language,
            SummaryText = rawText,
            RawSourceText = rawText,
            Sources = sources,
            FallbackSearchLinks = fallbackLinks,
            ImageUrls = imageUrls,
            FetchedAt = DateTimeOffset.Now,
            HasExtractedContent = hasExtracted
        };
        // Not saved: the guides of Steam are missing.
        if (IsSteamPaused && topExcerpts.Count == 0)
            return result with { Notice = L.T("Steam recibió muchas peticiones y pide esperar. Vuelve a buscar esta guía en un minuto.") };
        return await SummarizeAndSaveAsync(result, cacheKey, game, achievement, aiSettings, ct).ConfigureAwait(false);
    }

    private async Task<AchievementGuide> SummarizeAndSaveAsync(
        AchievementGuide guide, string cacheKey, SteamGame game, AchievementItem achievement, AppSettings? aiSettings, CancellationToken ct)
    {
        // Without sources the AI would answer from memory and invent the steps.
        if (aiSettings is not null && guide.HasExtractedContent)
        {
            try
            {
                var aiSummary = await _aiSummarizer.TrySummarizeGuideAsync(
                    aiSettings, game, achievement, guide.SummaryText, ct).ConfigureAwait(false);
                if (aiSummary?.Contains(AiGuideSummarizer.NoAnswer, StringComparison.Ordinal) == true)
                    guide = guide with { AiFailed = false, Notice = L.T("Las fuentes no explican este logro con claridad, así que la IA no lo resumió. Abre los enlaces.") };
                else if (aiSummary is not null)
                    guide = guide with { SummaryText = aiSummary, IsAiEnhanced = true, AiUsedOnlySources = true, AiFailed = false, Notice = null };
            }
            catch (AiSummaryException ex)
            {
                // The guide without AI is still useful.
                guide = guide with { AiFailed = true, Notice = ex.Message };
            }
        }

        if (guide.HasExtractedContent)
        {
            _persistedCache![cacheKey] = guide;
            await _settingsService.SaveGuideToCacheAsync(game.AppId, guide, ct).ConfigureAwait(false);
        }

        return guide;
    }

    private bool IsSteamPaused => Environment.TickCount64 < Interlocked.Read(ref _steamPausedUntil);

    /// <summary>Steam limits the requests of each connection. More of them would only make the wait longer.</summary>
    private async Task<string> GetSteamPageAsync(string url, CancellationToken ct)
    {
        if (IsSteamPaused)
            throw new HttpRequestException("Steam asked to wait", null, HttpStatusCode.TooManyRequests);
        try
        {
            return await _steamService.Http.GetStringAsync(url, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.TooManyRequests)
        {
            Interlocked.Exchange(ref _steamPausedUntil, Environment.TickCount64 + 60_000);
            throw;
        }
    }

    private async Task<List<ParsedGuideDetail>> GetOrLoadMasterGuidesAsync(int appId, CancellationToken ct)
    {
        if (_masterGuidesByApp.TryGetValue(appId, out var existing))
            return existing;

        var appLock = _appGuideLocks.GetOrAdd(appId, _ => new SemaphoreSlim(1, 1));
        await appLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_masterGuidesByApp.TryGetValue(appId, out existing))
                return existing;

            var urls = new[]
            {
                $"https://steamcommunity.com/app/{appId}/guides/?searchText={Uri.EscapeDataString(L.AchievementsSearchWord)}&browsefilter=toprated",
                $"https://steamcommunity.com/app/{appId}/guides/?searchText=achievement&browsefilter=toprated"
            };

            var guideHits = new List<SteamGuideSearchResult>();
            var failed = false;
            foreach (var url in urls)
            {
                try
                {
                    var html = await GetSteamPageAsync(url, ct).ConfigureAwait(false);
                    // Two of each language. A guide of every achievement helps more than a popular one about something else.
                    guideHits.AddRange(SteamGuideHtmlParser.ParseGuideSearchResults(html)
                        .OrderByDescending(g => g.Title.Contains("100%", StringComparison.Ordinal)).Take(2));
                }
                catch when (!ct.IsCancellationRequested)
                {
                    failed = true;
                }
            }

            var topGuides = new List<ParsedGuideDetail>();
            foreach (var hit in guideHits.DistinctBy(g => g.PublishedFileId))
            {
                var detail = await FetchAndParseGuideAsync(hit.Url, ct).ConfigureAwait(false);
                failed |= detail is null;
                if (detail is not null && detail.Sections.Count > 0)
                    topGuides.Add(detail);
            }

            // An incomplete list is not kept, so the next achievement asks Steam again.
            if (!failed)
                _masterGuidesByApp[appId] = topGuides;
            return topGuides;
        }
        finally
        {
            appLock.Release();
        }
    }

    private async Task<List<SteamGuideSearchResult>> SearchSteamGuidesAsync(int appId, string query, CancellationToken ct)
    {
        try
        {
            var url = $"https://steamcommunity.com/app/{appId}/guides/?searchText={Uri.EscapeDataString(query)}&browsefilter=toprated";
            var html = await GetSteamPageAsync(url, ct).ConfigureAwait(false);
            return SteamGuideHtmlParser.ParseGuideSearchResults(html);
        }
        catch when (!ct.IsCancellationRequested)
        {
            return new List<SteamGuideSearchResult>();
        }
    }

    private async Task<ParsedGuideDetail?> FetchAndParseGuideAsync(string guideUrl, CancellationToken ct)
    {
        if (_parsedGuideCache.TryGetValue(guideUrl, out var cached))
            return cached;

        try
        {
            var html = await GetSteamPageAsync(guideUrl, ct).ConfigureAwait(false);
            var parsed = SteamGuideHtmlParser.ParseGuideDetailSections(html, guideUrl);
            _parsedGuideCache[guideUrl] = parsed;
            return parsed;
        }
        catch when (!ct.IsCancellationRequested)
        {
            return null;
        }
    }

    private async Task<List<WebSearchResultItem>> SearchDuckDuckGoAsync(string query, CancellationToken ct)
    {
        try
        {
            var url = $"https://html.duckduckgo.com/html/?q={Uri.EscapeDataString(query)}";
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.AcceptLanguage.ParseAdd(L.Language == L.English ? "en" : $"{L.Language},en;q=0.8");
            using var resp = await _steamService.Http.SendAsync(req, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
                return new List<WebSearchResultItem>();

            var html = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return WebSearchHtmlParser.ParseDuckDuckGoHtmlResults(html);
        }
        catch when (!ct.IsCancellationRequested)
        {
            return new List<WebSearchResultItem>();
        }
    }

    private static List<string> BuildCandidateNames(AchievementItem achievement)
    {
        var list = new List<string>();
        if (!string.IsNullOrWhiteSpace(achievement.DisplayName))
            list.Add(achievement.DisplayName.Trim());
        if (!string.IsNullOrWhiteSpace(achievement.DisplayNameEnglish))
            list.Add(achievement.DisplayNameEnglish.Trim());
        if (!string.IsNullOrWhiteSpace(achievement.ApiName) && !achievement.ApiName.StartsWith("ACH_", StringComparison.OrdinalIgnoreCase))
            list.Add(achievement.ApiName.Trim());

        return list.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static List<GuideSourceLink> BuildFallbackLinks(SteamGame game, AchievementItem achievement)
    {
        var searchName = achievement.HasDifferentEnglishName
            ? achievement.DisplayNameEnglish
            : achievement.DisplayName;

        return new List<GuideSourceLink>
        {
            new()
            {
                Title = L.T("Buscar en Guías de Steam Community"),
                Url = $"https://steamcommunity.com/app/{game.AppId}/guides/?searchText={Uri.EscapeDataString(achievement.DisplayName)}",
                SourceName = "Steam Guides",
                IsDirectReference = false
            },
            new()
            {
                Title = L.T("Buscar guía en TrueSteamAchievements / Web"),
                Url = $"https://duckduckgo.com/?q={Uri.EscapeDataString($"\"{game.Name}\" \"{searchName}\" achievement guide")}",
                SourceName = L.T("Búsqueda Web"),
                IsDirectReference = false
            },
            new()
            {
                Title = L.T("Ver logros y guías en SteamHunters"),
                Url = $"https://steamhunters.com/apps/{game.AppId}/achievements",
                SourceName = "SteamHunters",
                IsDirectReference = false
            },
            new()
            {
                Title = L.T("Buscar videoguía en YouTube"),
                Url = $"https://www.youtube.com/results?search_query={Uri.EscapeDataString($"{game.Name} {searchName} achievement guide")}",
                SourceName = "YouTube",
                IsDirectReference = false
            }
        };
    }
}
