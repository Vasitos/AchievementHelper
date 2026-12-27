using System.Globalization;
using AchievementHelper.Controls;
using AchievementHelper.Models;
using AchievementHelper.Services;

int passed = 0;
int failed = 0;

void Assert(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException(message);
}

void RunTest(string name, Action test)
{
    try
    {
        test();
        passed++;
        Console.WriteLine($"[PASS] {name}");
    }
    catch (Exception ex)
    {
        failed++;
        Console.WriteLine($"[FAIL] {name}: {ex.Message}");
    }
}

RunTest("SteamIdentityResolver parses SteamID64, profile URL, vanity URL, and raw slug", () =>
{
    var id1 = SteamIdentityResolver.ParseProfileInput("76561198000000001");
    Assert(id1.Kind == SteamInputKind.SteamId64 && id1.Value == "76561198000000001", "Direct SteamID64 failed");

    var id2 = SteamIdentityResolver.ParseProfileInput("https://steamcommunity.com/profiles/76561198000000002/");
    Assert(id2.Kind == SteamInputKind.SteamId64 && id2.Value == "76561198000000002", "Profile URL failed");

    var id3 = SteamIdentityResolver.ParseProfileInput("https://steamcommunity.com/id/mi_usuario/games");
    Assert(id3.Kind == SteamInputKind.VanityName && id3.Value == "mi_usuario", "Vanity URL failed");

    var id4 = SteamIdentityResolver.ParseProfileInput("mi_usuario");
    Assert(id4.Kind == SteamInputKind.VanityName && id4.Value == "mi_usuario", "Raw vanity failed");

    var xmlId = SteamIdentityResolver.ExtractSteamId64FromProfileXml("<profile><steamID64>76561198000000003</steamID64></profile>");
    Assert(xmlId == "76561198000000003", "XML extraction failed");
});

RunTest("SteamApiParser parses GetOwnedGames JSON and Community XML", () =>
{
    const string json = """
    {
      "response": {
        "games": [
          { "appid": 620, "name": "Portal 2", "playtime_forever": 120 },
          { "appid": 400, "name": "Portal", "playtime_forever": 300 }
        ]
      }
    }
    """;
    var games = SteamApiParser.ParseOwnedGamesJson(json);
    Assert(games.Count == 2, "Expected 2 games from JSON");
    Assert(games[0].AppId == 400, "Expected highest playtime game first");

    const string xml = """
    <gamesList>
      <games>
        <game><appID>1091500</appID><name>Cyberpunk 2077</name><hoursOnRecord>45.5</hoursOnRecord></game>
      </games>
    </gamesList>
    """;
    var xmlGames = SteamApiParser.ParseOwnedGamesXml(xml);
    Assert(xmlGames.Count == 1 && xmlGames[0].PlaytimeMinutes == 2730, "Expected 2730 minutes from XML");
});

RunTest("SteamApiParser merges Web API achievements, Spanish+English schemas, and global percentages", () =>
{
    const string globalJson = """
    {
      "achievementpercentages": {
        "achievements": [
          { "name": "ACH_ONE", "percent": 82.5 },
          { "name": "ACH_TWO", "percent": "4.2" }
        ]
      }
    }
    """;
    var globals = SteamApiParser.ParseGlobalPercentagesJson(globalJson);
    Assert(Math.Abs(globals["ACH_TWO"] - 4.2) < 0.001, "String percent parsing failed");

    const string playerJson = """
    {
      "playerstats": {
        "success": true,
        "achievements": [
          { "apiname": "ACH_ONE", "achieved": 1, "unlocktime": 1700000000 },
          { "apiname": "ACH_TWO", "achieved": 0, "unlocktime": 0 }
        ]
      }
    }
    """;
    const string schemaEs = """
    {
      "game": {
        "availableGameStats": {
          "achievements": [
            { "name": "ACH_ONE", "displayName": "Primer Paso", "description": "Completa el tutorial", "hidden": 0, "icon": "https://ex/1.jpg", "icongray": "https://ex/1g.jpg" },
            { "name": "ACH_TWO", "displayName": "Leyenda Oculta", "description": "", "hidden": 1, "icon": "https://ex/2.jpg", "icongray": "https://ex/2g.jpg" }
          ]
        }
      }
    }
    """;
    const string schemaEn = """
    {
      "game": {
        "availableGameStats": {
          "achievements": [
            { "name": "ACH_ONE", "displayName": "First Step", "description": "Finish tutorial", "hidden": 0 },
            { "name": "ACH_TWO", "displayName": "Hidden Legend", "description": "Secret", "hidden": 1 }
          ]
        }
      }
    }
    """;

    var items = SteamApiParser.ParseAndMergeAchievementsFromWebApi(playerJson, schemaEs, schemaEn, globals);
    Assert(items.Count == 2, "Expected 2 achievements");
    var unlocked = items.Where(a => a.IsUnlocked).ToList();
    var missing = items.Where(a => !a.IsUnlocked).ToList();
    Assert(unlocked.Count == 1 && missing.Count == 1, "Separation of unlocked vs missing failed");
    Assert(missing[0].DisplayName == "Leyenda Oculta" && missing[0].DisplayNameEnglish == "Hidden Legend", "Dual-language name merge failed");
    Assert(missing[0].IsHidden && missing[0].IsRare, "Hidden/rare flag failed");
});

RunTest("SteamApiParser parses Community XML achievements and detects private profile", () =>
{
    const string statsEs = """
    <playerstats>
      <privacyState>public</privacyState>
      <achievements>
        <achievement closed="1">
          <apiname>ACH_A</apiname>
          <name>Victoria</name>
          <description>Gana una partida</description>
          <unlockTimestamp>1700000100</unlockTimestamp>
        </achievement>
        <achievement closed="0">
          <apiname>ACH_B</apiname>
          <name>Maestro</name>
          <description>Completa sin daño</description>
        </achievement>
      </achievements>
    </playerstats>
    """;
    var items = SteamApiParser.ParseAchievementsFromCommunityXml(statsEs, null, null);
    Assert(items.Count == 2 && items[0].IsUnlocked && !items[1].IsUnlocked, "Community XML parse failed");

    bool threwPrivacy = false;
    try
    {
        SteamApiParser.ParseAchievementsFromCommunityXml("<playerstats><privacyState>friendsonly</privacyState></playerstats>");
    }
    catch (SteamDataException)
    {
        threwPrivacy = true;
    }
    Assert(threwPrivacy, "Expected SteamDataException for non-public profile");
});

RunTest("SteamGuideHtmlParser extracts guide search results, dedicated sections, and inline blocks", () =>
{
    const string searchHtml = """
    <div class="workshopItem">
      <a href="https://steamcommunity.com/sharedfiles/filedetails/?id=123456789&amp;searchtext=logros">
        <div class="workshopItemTitle">Guía 100% Logros en Español</div>
      </a>
    </div>
    """;
    var searchResults = SteamGuideHtmlParser.ParseGuideSearchResults(searchHtml);
    Assert(searchResults.Count == 1 && searchResults[0].PublishedFileId == "123456789", "Guide search parsing failed");
    Assert(searchResults[0].Title.Contains("100% Logros", StringComparison.Ordinal), "Guide title parsing failed");

    const string guideHtml = """
    <div class="workshopItemTitle">Guía Completa de Logros</div>
    <div id="1001" class="subSection detailBox">
      <div class="subSectionTitle">Leyenda Oculta</div>
      <div class="subSectionDesc">Para conseguir este logro ve al templo norte.<br>Derrota al jefe sin usar pociones.</div>
    </div>
    <div id="1002" class="subSection detailBox">
      <div class="subSectionTitle">Logros de Historia</div>
      <div class="subSectionDesc">
        <b>Primer Paso</b><br>
        Completa el prólogo hablando con el capitán en la plaza.<br><br>
        <b>Otro Logro</b><br>
        Salta desde la torre.
      </div>
    </div>
    """;

    var parsed = SteamGuideHtmlParser.ParseGuideDetailSections(guideHtml, "https://steamcommunity.com/sharedfiles/filedetails/?id=123456789");
    Assert(parsed.Sections.Count == 2, "Expected 2 sections");

    var dedicated = SteamGuideHtmlParser.FindAchievementExcerptsInGuide(parsed, new[] { "Leyenda Oculta" });
    Assert(dedicated.Count == 1, "Expected dedicated section match");
    Assert(dedicated[0].SourceUrl == "https://steamcommunity.com/sharedfiles/filedetails/?id=123456789#1001", "Section anchor URL mismatch");
    Assert(dedicated[0].ExcerptText.Contains("templo norte", StringComparison.OrdinalIgnoreCase), "Excerpt text mismatch");

    var inline = SteamGuideHtmlParser.FindAchievementExcerptsInGuide(parsed, new[] { "Primer Paso" });
    Assert(inline.Count == 1, "Expected inline block match");
    Assert(inline[0].ExcerptText.Contains("prólogo", StringComparison.OrdinalIgnoreCase), "Inline block content mismatch");
    Assert(!inline[0].ExcerptText.Contains("Salta desde la torre", StringComparison.OrdinalIgnoreCase), "Inline block should stop before next achievement");
});

RunTest("WebSearchHtmlParser decodes DuckDuckGo redirects and extracts snippets", () =>
{
    const string ddgHtml = """
    <div class="result">
      <a class="result__a" href="//duckduckgo.com/l/?uddg=https%3A%2F%2Fwww.truesteamachievements.com%2Fa123%2Fhidden-legend">Hidden Legend Achievement Guide</a>
      <a class="result__snippet">Defeat the northern boss without healing items to unlock Hidden Legend.</a>
    </div>
    <div class="result">
      <a class="result__a" href="javascript:alert(1)">Bad Link</a>
      <a class="result__snippet">Should be ignored.</a>
    </div>
    """;

    var hits = WebSearchHtmlParser.ParseDuckDuckGoHtmlResults(ddgHtml);
    Assert(hits.Count == 1, "Expected 1 valid web result");
    Assert(hits[0].Url == "https://www.truesteamachievements.com/a123/hidden-legend", "Decoded URL mismatch");
    Assert(hits[0].Domain == "www.truesteamachievements.com", "Domain mismatch");
    Assert(hits[0].Snippet.Contains("northern boss", StringComparison.OrdinalIgnoreCase), "Snippet mismatch");
});

RunTest("AiGuideSummarizer builds and parses Gemini & Ollama JSON payloads", () =>
{
    var gemReq = AiGuideSummarizer.BuildGeminiRequestJson("Resume este logro");
    Assert(gemReq.Contains("Resume este logro", StringComparison.Ordinal), "Gemini request missing prompt");

    const string gemResp = """
    {
      "candidates": [
        {
          "content": {
            "parts": [
              { "text": "• Ve al templo norte.\n• Derrota al jefe sin curarte." }
            ]
          }
        }
      ]
    }
    """;
    var parsedGem = AiGuideSummarizer.ParseGeminiResponseText(gemResp);
    Assert(parsedGem is not null && parsedGem.Contains("templo norte", StringComparison.Ordinal), "Gemini response parse failed");

    var ollamaReq = AiGuideSummarizer.BuildOllamaRequestJson("llama3.2", "Resume este logro");
    Assert(ollamaReq.Contains("llama3.2", StringComparison.Ordinal), "Ollama request missing model");

    const string ollamaResp = """{ "response": "• Habla con el capitán en la plaza." }""";
    var parsedOllama = AiGuideSummarizer.ParseOllamaResponseText(ollamaResp);
    Assert(parsedOllama is not null && parsedOllama.Contains("capitán", StringComparison.Ordinal), "Ollama response parse failed");

    var hiddenPrompt = AiGuideSummarizer.BuildPrompt(
        new SteamGame { AppId = 1245620, Name = "ELDEN RING" },
        new AchievementItem { ApiName = "ACH_SECRET", DisplayName = "Señor del Círculo", DisplayNameEnglish = "Elden Lord", IsHidden = true, Description = "" },
        string.Empty);
    Assert(!hiddenPrompt.Contains("consulta la guía", StringComparison.OrdinalIgnoreCase), "Prompt should not include UI hidden-achievement placeholder");
    Assert(hiddenPrompt.Contains("ignora por completo si en Steam figura como logro oculto", StringComparison.OrdinalIgnoreCase), "Prompt should instruct AI to ignore hidden status");
});

RunTest("SecretProtector encrypts and decrypts API keys via Windows DPAPI", () =>
{
    var encrypted = SecretProtector.Protect("AIzaSyTestKey12345");
    Assert(encrypted.StartsWith("dpapi:", StringComparison.Ordinal), "Expected dpapi: prefix");
    Assert(!encrypted.Contains("AIzaSyTestKey12345", StringComparison.Ordinal), "Plaintext should not appear in protected string");
    var decrypted = SecretProtector.Unprotect(encrypted);
    Assert(decrypted == "AIzaSyTestKey12345", "DPAPI roundtrip failed");
});

RunTest("LocalSteamLibraryService parses libraryfolders.vdf and appmanifest_*.acf", () =>
{
    const string vdf = """
    "libraryfolders"
    {
      "0" { "path" "C:\\Program Files (x86)\\Steam" }
      "1" { "path" "D:\\SteamLibrary" }
    }
    """;
    var paths = LocalSteamLibraryService.ParseLibraryFoldersVdf(vdf);
    Assert(paths.Count == 2 && paths[1] == @"D:\SteamLibrary", "VDF path parse failed");

    const string acf = """
    "AppState"
    {
      "appid" "1091500"
      "name" "Cyberpunk 2077"
    }
    """;
    var app = LocalSteamLibraryService.ParseAppManifestAcf(acf);
    Assert(app is { AppId: 1091500, Name: "Cyberpunk 2077" }, "ACF parse failed");
});

RunTest("SteamApiParser applies incremental stat progress and SteamGuideHtmlParser extracts images", () =>
{
    const string statsJson = """{ "playerstats": { "stats": [ { "name": "KILLS", "value": 42 } ] } }""";
    var stats = SteamApiParser.ParseUserStatsJson(statsJson);
    var list = new List<AchievementItem>
    {
        new() { ApiName = "ACH_KILLS", Description = "Elimina 100 enemigos", IsUnlocked = false }
    };
    SteamApiParser.ApplyStatProgressToAchievements(list, stats);
    Assert(list[0].HasProgress && list[0].ProgressCurrent == 42 && list[0].ProgressMax == 100, "Stat progress failed");

    const string htmlWithImages = """
    <img src="https://steamcommunity.com/economy/emoticon/smile" />
    <img src="https://images.steamusercontent.com/ugc/12345/map.png" />
    """;
    var imgs = SteamGuideHtmlParser.ExtractImageUrls(htmlWithImages);
    Assert(imgs.Count == 1 && imgs[0].EndsWith("map.png", StringComparison.Ordinal), "Image extraction failed");
});

RunTest("UpdateCheckerService detects newer GitHub release version", () =>
{
    const string json = """{ "tag_name": "v1.1.0", "html_url": "https://github.com/Vasitos/AchievementHelper/releases/tag/v1.1.0" }""";
    var update = UpdateCheckerService.ParseLatestReleaseJson(json, "1.0.0");
    Assert(update is not null && update.LatestVersion == "v1.1.0", "Update detection failed");
    Assert(UpdateCheckerService.ParseLatestReleaseJson(json, "1.1.0") is null, "Same version should not trigger update");
    var built = typeof(UpdateCheckerService).Assembly.GetName().Version!;
    Assert(Version.Parse(UpdateCheckerService.CurrentVersion) == new Version(built.Major, built.Minor, built.Build), "CurrentVersion must match the built version");
});

RunTest("MarkdownRenderer tokenizes bold, italic, and code cleanly", () =>
{
    var tokens = MarkdownRenderer.TokenizeInline("Para obtener **You are Fired!** en *Librarian* usa `Esc`.");
    Assert(tokens.Any(t => t.Kind == "bold" && t.Text == "You are Fired!"), "Bold token failed");
    Assert(tokens.Any(t => t.Kind == "italic" && t.Text == "Librarian"), "Italic token failed");
    Assert(tokens.Any(t => t.Kind == "code" && t.Text == "Esc"), "Code token failed");
});

RunTest("SteamApiParser sanitizes unescaped ampersands in Steam Community XML", () =>
{
    const string gamesXml = """
    <gamesList>
      <games>
        <game><appID>123</appID><name>Mages & Monsters <1 <3</name><hoursOnRecord>2.0</hoursOnRecord></game>
      </games>
    </gamesList>
    """;
    var games = SteamApiParser.ParseOwnedGamesXml(gamesXml);
    Assert(games.Count == 1 && games[0].Name == "Mages & Monsters <1 <3", "Unescaped & or < in game XML failed");

    const string achXml = """
    <playerstats>
      <privacyState>public</privacyState>
      <achievements>
        <achievement closed="0">
          <apiname>ACH_1</apiname>
          <name>Rock & Roll</name>
          <description>Win & survive</description>
        </achievement>
      </achievements>
    </playerstats>
    """;
    var achs = SteamApiParser.ParseAchievementsFromCommunityXml(achXml);
    Assert(achs.Count == 1 && achs[0].DisplayName == "Rock & Roll", "Unescaped & in achievement XML failed");

    bool threwFriendlyNoStats = false;
    try
    {
        SteamApiParser.ParseAchievementsFromCommunityXml("<!DOCTYPE html><html><body>No stats</body></html>");
    }
    catch (SteamDataException ex)
    {
        threwFriendlyNoStats = ex.Message.Contains("no tiene logros", StringComparison.OrdinalIgnoreCase);
    }
    Assert(threwFriendlyNoStats, "Expected friendly SteamDataException when Steam returns HTML for game without achievements");
});

Console.WriteLine();
Console.WriteLine($"Resumen: {passed} pruebas pasaron, {failed} fallaron.");
return failed == 0 ? 0 : 1;
