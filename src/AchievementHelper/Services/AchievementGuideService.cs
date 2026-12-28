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
    /// Harvests full, untruncated Steam Community Guide sections and reference links (wikis, maps, videos)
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

        var guideUrls = new List<string>();
        // Search Steam Community FIRST for dedicated collectible/step guides (e.g. "Chirpers", "Trinadores", "Burning Ears")
        // so dedicated guides take priority over 100% all-in-one omnibus guides.
        var steamQueries = subjectKeywords
            .Concat(candidateNames.Take(2))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(3)
            .ToList();

        foreach (var q in steamQueries)
        {
            if (guideUrls.Count >= 4)
                break;
            var hits = await SearchSteamGuidesAsync(game.AppId, q, ct).ConfigureAwait(false);
            foreach (var hit in hits.OrderByDescending(h => IsDedicatedGuideForTarget(h.Title, matchTerms)).Take(2))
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
                && !guideUrls.Contains(baseUrl, StringComparer.OrdinalIgnoreCase))
                guideUrls.Add(baseUrl);
        }

        var details = new List<ParsedGuideDetail>();
        foreach (var url in guideUrls.Take(4))
        {
            var detail = await FetchAndParseGuideAsync(url, ct).ConfigureAwait(false);
            if (detail is not null && detail.Sections.Count > 0)
                details.Add(detail);
        }

        if (_masterGuidesByApp.TryGetValue(game.AppId, out var masters))
        {
            foreach (var m in masters)
            {
                if (!details.Any(d => d.BaseUrl.Equals(m.BaseUrl, StringComparison.OrdinalIgnoreCase)))
                    details.Add(m);
            }
        }

        // Dedicated guides (e.g. "All 72 Chirpers") come first; if any exist, prefer them over mixed 100% guides.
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

        // Always keep existing guide sources and search web/wikis/maps for dedicated location references.
        var primarySubject = subjectKeywords.FirstOrDefault()
            ?? (achievement.HasDifferentEnglishName ? achievement.DisplayNameEnglish : achievement.DisplayName);
        var webQuery = $"\"{game.Name}\" \"{primarySubject}\" locations OR guide OR map";
        var webHits = await SearchDuckDuckGoAsync(webQuery, ct).ConfigureAwait(false);
        foreach (var hit in webHits.Take(3))
        {
            references.Add(new GuideSourceLink
            {
                Title = hit.Title,
                Url = hit.Url,
                SourceName = string.IsNullOrWhiteSpace(hit.Domain) ? L.T("Búsqueda Web / Wiki") : hit.Domain,
                IsDirectReference = true
            });
            if (sections.Count == 0 && !string.IsNullOrWhiteSpace(hit.Snippet) && seenSectionUrls.Add(hit.Url))
                sections.Add(new ChecklistSourceSection(hit.Title, hit.Domain, hit.Url, hit.Snippet));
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
