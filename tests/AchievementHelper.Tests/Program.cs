using System.Formats.Tar;
using System.Globalization;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using AchievementHelper;
using AchievementHelper.Controls;
using AchievementHelper.Localization;
using AchievementHelper.Models;
using AchievementHelper.Services;
using AchievementHelper.Services.Platform;
using AchievementHelper.ViewModels;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;

L.Use("es"); // The computer that runs the tests can be in any language.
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

    var profile = SteamIdentityResolver.ParseProfileXml("<profile><steamID64>76561198000000003</steamID64><steamID><![CDATA[Ana & <Luis>]]></steamID><privacyState>private</privacyState><avatarMedium><![CDATA[https://example.com/a_medium.jpg]]></avatarMedium></profile>");
    Assert(profile is { Name: "Ana & <Luis>", AvatarUrl: "https://example.com/a_medium.jpg" }, "Name or picture failed");
    Assert(SteamIdentityResolver.ParseProfileXml("<response><error>x</error></response>") is null && SteamIdentityResolver.ParseProfileXml("<!DOCTYPE html>") is null, "Other answers must not be a profile");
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
    var idLast = SteamGuideHtmlParser.ParseGuideDetailSections(guideHtml.Replace("id=\"1001\" class=\"subSection detailBox\"", "class=\"subSection detailBox\" id=\"1001\""), "https://x/?id=1");
    Assert(idLast.Sections is [{ SectionId: "1001" }, { SectionId: "1002" }], "The id after the class was lost");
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

    var routerReq = AiGuideSummarizer.BuildChatRequestJson("openrouter/free", "Resume este logro");
    Assert(routerReq.Contains("\"model\":\"openrouter/free\"") && routerReq.Contains("\"content\":\"Resume este logro\""), "OpenRouter request failed");
    Assert(AiGuideSummarizer.ParseChatResponseText("""{ "choices": [ { "message": { "content": " • Ve al templo. " } } ] }""") == "• Ve al templo.", "OpenRouter response parse failed");
    foreach (var bad in new[] { """{ "error": { "code": 402, "message": "x" } }""", """{ "choices": [] }""", """{ "choices": [ { "message": { "content": null } } ] }""", "<html>" })
        Assert(AiGuideSummarizer.ParseChatResponseText(bad) is null, $"'{bad}' has no answer");

    var hiddenPrompt = AiGuideSummarizer.BuildPrompt(
        new SteamGame { AppId = 1245620, Name = "ELDEN RING" },
        new AchievementItem { ApiName = "ACH_SECRET", DisplayName = "Señor del Círculo", DisplayNameEnglish = "Elden Lord", IsHidden = true, Description = "" },
        "Vence al jefe final.");
    Assert(hiddenPrompt.Contains("Vence al jefe final.") && hiddenPrompt.Contains(AiGuideSummarizer.NoAnswer) && !hiddenPrompt.Contains("complétalo"), "The AI must answer only from the sources");
    Assert(!hiddenPrompt.Contains("consulta la guía", StringComparison.OrdinalIgnoreCase), "Prompt should not include UI hidden-achievement placeholder");
    Assert(hiddenPrompt.Contains("ignora por completo si en Steam figura como logro oculto", StringComparison.OrdinalIgnoreCase), "Prompt should instruct AI to ignore hidden status");
});

if (OperatingSystem.IsWindows())
RunTest("DpapiSecretProtector encrypts and decrypts API keys via Windows DPAPI", () =>
{
    var protector = new DpapiSecretProtector();
    var encrypted = protector.Protect("AIzaSyTestKey12345");
    Assert(encrypted.StartsWith("dpapi:", StringComparison.Ordinal), "Expected dpapi: prefix");
    Assert(!encrypted.Contains("AIzaSyTestKey12345", StringComparison.Ordinal), "Plaintext should not appear in protected string");
    var decrypted = protector.Unprotect(encrypted);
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

RunTest("AiGuideSummarizer uses any service compatible with OpenAI and explains its errors", () =>
{
    var handler = new RecordingHandler();
    var ai = new AiGuideSummarizer(new HttpClient(handler));
    string? Ask(string endpoint, string key, string provider = AiGuideSummarizer.ProviderOpenAiCompatible) => ai.TrySummarizeGuideAsync(
        new AppSettings { AiProvider = provider, OpenAiEndpoint = endpoint, OpenAiApiKey = key, OpenAiModel = "m" },
        new SteamGame { AppId = 620, Name = "Portal 2" }, new AchievementItem { ApiName = "A", DisplayName = "A" }, "Texto").GetAwaiter().GetResult();
    string Error(Func<string?> ask)
    {
        try { ask(); }
        catch (AiSummaryException ex) { return ex.Message; }
        throw new InvalidOperationException("An error was expected");
    }

    handler.Body = """{ "choices": [ { "message": { "content": "Hecho" } } ] }""";
    Assert(Ask("https://ai.example.com/v1/", "KEY") == "Hecho" && handler.Url == "https://ai.example.com/v1/chat/completions" && handler.Key == "KEY", "The base address failed");
    Assert(Ask("http://192.168.1.5:1234/v1/chat/completions", "") == "Hecho" && handler.Url == "http://192.168.1.5:1234/v1/chat/completions" && handler.Key is null, "A service without a key failed");
    Assert(Ask("http://localhost:1234/v1", "KEY") == "Hecho", "A key may travel inside this computer");

    handler.Url = null;
    Assert(Error(() => Ask("http://ai.example.com/v1", "KEY")).Contains("https") && handler.Url is null, "The key must not travel unencrypted");
    Error(() => Ask("file:///etc/passwd", ""));
    Assert(Error(() => Ask("", "", AiGuideSummarizer.ProviderOpenRouter)).Contains("Falta la API key") && handler.Url is null, "A missing key must be explained without a request");
    Assert(Ask("", "", AiGuideSummarizer.ProviderNone) is null, "Without AI there is no error");

    foreach (var (status, expected) in new[] { (401, "rechazó"), (402, "sin créditos"), (429, "sin créditos"), (500, "HTTP 500") })
    {
        handler.Status = status;
        var message = Error(() => Ask("https://ai.example.com/v1", "SECRET"));
        Assert(message.Contains(expected) && !message.Contains("SECRET"), $"HTTP {status} gave '{message}'");
    }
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
    const string withAssets = """
    { "tag_name": "v1.1.0", "html_url": "https://example.com", "assets": [
      { "name": "a.exe", "browser_download_url": "https://example.com/a.exe", "digest": "sha256:ABC" },
      { "name": "b.exe", "browser_download_url": "https://example.com/b.exe", "digest": null },
      { "name": "c.exe" } ] }
    """;
    var assets = UpdateCheckerService.ParseLatestReleaseJson(withAssets, "1.0.0")!.Assets!;
    Assert(assets.Count == 1 && assets[0] == new AppUpdateAsset("a.exe", "https://example.com/a.exe", "ABC"), "Only downloads with a hash can be installed");
    var built = typeof(UpdateCheckerService).Assembly.GetName().Version!;
    Assert(Version.Parse(UpdateCheckerService.CurrentVersion) == new Version(built.Major, built.Minor, built.Build), "CurrentVersion must match the built version");
});

RunTest("AppUpdater downloads, checks and installs a new version", () => InTempDirectory(dir =>
{
    using var archive = new MemoryStream();
    using (var gzip = new GZipStream(archive, CompressionLevel.Fastest, leaveOpen: true))
    using (var tar = new TarWriter(gzip))
        tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, "AchievementHelper") { DataStream = new MemoryStream("new"u8.ToArray()), Mode = (UnixFileMode)0b111_101_101 });

    foreach (var (asset, content) in new[] { ("AchievementHelper-Portable-x64.exe", "new"u8.ToArray()), ("AchievementHelper-Linux-x64.tar.gz", archive.ToArray()) })
    {
        var data = Path.Combine(dir, asset);
        var program = Path.Combine(dir, "program");
        File.WriteAllText(program, "old");
        var http = new HttpClient(new FixedAnswer(content));
        AppUpdater Updater(string version) => new(http, asset, data, program, version);
        AppUpdateInfo Update(string hash, string url = "https://github.com/Vasitos/AchievementHelper/releases/download/v2.0.0/x") => new("v2.0.0", "https://example.com", [new(asset, url, hash)]);
        var good = Update(Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant());

        Assert(Updater("1.0.0").CanInstall(good), "A valid update must be installable");
        Assert(!Updater("0.0.0").CanInstall(good), "A development build must not replace itself");
        Assert(!Updater("1.0.0").CanInstall(Update(good.Assets![0].Sha256, "https://example.com/x")), "Downloads must come from this repository");
        Assert(!Updater("1.0.0").CanInstall(new AppUpdateInfo("v2.0.0", "https://example.com")), "A release without downloads cannot be installed");

        try
        {
            Updater("1.0.0").DownloadAsync(Update(new string('0', 64))).GetAwaiter().GetResult();
            Assert(false, "A wrong hash must be rejected");
        }
        catch (InvalidDataException) { }
        Assert(!Directory.EnumerateFiles(data, "*", SearchOption.AllDirectories).Any(), "A rejected download must be deleted");

        Updater("1.0.0").DownloadAsync(good).GetAwaiter().GetResult();
        var ready = Directory.EnumerateFiles(data, "*", SearchOption.AllDirectories).Single();
        AppUpdater.Install(ready, program, int.MaxValue, restart: false);
        Assert(File.ReadAllText(program) == "new", "The program was not replaced");
        if (!OperatingSystem.IsWindows() && asset.EndsWith(".gz"))
            Assert(File.GetUnixFileMode(program).HasFlag(UnixFileMode.UserExecute), "The program must be executable");

        Updater("1.0.0").DeleteOldDownloads();
        Assert(File.Exists(ready), "A newer download must stay");
        Updater("2.0.0").DeleteOldDownloads();
        Assert(!File.Exists(ready), "An installed download must be deleted");
    }
}));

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
        threwFriendlyNoStats = ex.Message.Contains("API Key", StringComparison.OrdinalIgnoreCase);
    }
    Assert(threwFriendlyNoStats, "Expected friendly SteamDataException when Steam returns HTML for game without achievements");
});

RunTest("PlatformServices selects the adapters of each system and rejects unsupported ones", () =>
{
    var windows = PlatformServices.For(OSPlatform.Windows);
    Assert(windows.Secrets.GetType().Name == "DpapiSecretProtector" && windows.SteamLocator.GetType().Name == "WindowsSteamLocator", "Windows adapters failed");

    var linux = PlatformServices.For(OSPlatform.Linux);
    Assert(linux.Secrets is LinuxSecretProtector && linux.SteamLocator is LinuxSteamLocator, "Linux adapters failed");

    var expected = OperatingSystem.IsWindows() ? windows : linux;
    Assert(PlatformServices.Create().Secrets.GetType() == expected.Secrets.GetType(), "Create must match the running system");

    bool rejected = false;
    try { PlatformServices.For(OSPlatform.OSX); }
    catch (PlatformNotSupportedException) { rejected = true; }
    Assert(rejected, "macOS must be rejected explicitly");
});

RunTest("LinuxSecretProtector encrypts with the keyring key", () => InTempDirectory(dir =>
{
    var keyring = new FakeKeyring();
    var protector = new LinuxSecretProtector(keyring, Path.Combine(dir, "secret.key"));
    var encrypted = protector.Protect("AIzaSyTestKey12345");
    Assert(encrypted.StartsWith("keyring:", StringComparison.Ordinal) && !encrypted.Contains("AIzaSy", StringComparison.Ordinal), "Expected an encrypted keyring value");
    Assert(encrypted != protector.Protect("AIzaSyTestKey12345"), "Each encryption needs its own nonce");
    Assert(protector.Protect(encrypted) == encrypted, "A protected value must not be encrypted twice");
    Assert(new LinuxSecretProtector(keyring, "unused").Unprotect(encrypted) == "AIzaSyTestKey12345", "Roundtrip failed");
    Assert(!File.Exists(Path.Combine(dir, "secret.key")), "The key file is only for systems without a keyring");

    var damaged = encrypted[..^8] + "AAAAAAA=";
    Assert(protector.Unprotect(damaged).Length == 0 && protector.Unprotect("keyring:x").Length == 0, "Damaged values must be rejected");
    Assert(protector.Unprotect("dpapi:AAAA").Length == 0, "A key copied from Windows must not be used as plain text");
}));

RunTest("LinuxSecretProtector falls back to a private key file without a keyring", () => InTempDirectory(dir =>
{
    var keyFile = Path.Combine(dir, "data", "secret.key");
    var encrypted = new LinuxSecretProtector(new FakeKeyring { Available = false }, keyFile).Protect("AIzaSyTestKey12345");
    Assert(encrypted.StartsWith("keyfile:", StringComparison.Ordinal) && !encrypted.Contains("AIzaSy", StringComparison.Ordinal), "Expected an encrypted key file value");

    // A later start, now with a keyring, still reads it.
    Assert(new LinuxSecretProtector(new FakeKeyring(), keyFile).Unprotect(encrypted) == "AIzaSyTestKey12345", "Key file roundtrip failed");
    if (!OperatingSystem.IsWindows())
    {
        Assert(File.GetUnixFileMode(keyFile) == (UnixFileMode.UserRead | UnixFileMode.UserWrite), "Key file must be 0600");
        Assert(File.GetUnixFileMode(Path.GetDirectoryName(keyFile)!) == (UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute), "Folder must be 0700");
    }
}));

RunTest("SettingsService keeps a stored API key while the keyring is locked", () => InTempDirectory(dir =>
{
    var keyring = new FakeKeyring();
    SettingsService NewService() => new(dir, new LinuxSecretProtector(keyring, Path.Combine(dir, "secret.key")));
    NewService().SaveSettingsAsync(new AppSettings { SteamApiKey = "ABC123", OpenRouterApiKey = "ROUTER456", OpenAiApiKey = "OPENAI789", Language = "ja", AutoUpdate = false }).GetAwaiter().GetResult();
    var json = File.ReadAllText(Path.Combine(dir, "settings.json"));
    Assert(!json.Contains("ABC123", StringComparison.Ordinal) && !json.Contains("ROUTER456", StringComparison.Ordinal) && !json.Contains("OPENAI789", StringComparison.Ordinal), "API key written in plain text");
    if (!OperatingSystem.IsWindows())
        Assert(File.GetUnixFileMode(Path.Combine(dir, "settings.json")) == (UnixFileMode.UserRead | UnixFileMode.UserWrite), "settings.json must be 0600");

    keyring.Available = false;
    var locked = NewService();
    var settings = locked.LoadSettingsAsync().GetAwaiter().GetResult();
    Assert(settings.SteamApiKey.Length == 0, "A locked keyring cannot return the key");
    locked.SaveSettingsAsync(settings).GetAwaiter().GetResult();

    keyring.Available = true;
    var unlocked = NewService();
    settings = unlocked.LoadSettingsAsync().GetAwaiter().GetResult();
    Assert(settings is { SteamApiKey: "ABC123", OpenRouterApiKey: "ROUTER456", OpenAiApiKey: "OPENAI789", Language: "ja", AutoUpdate: false } && unlocked.ReadLanguage() == "ja", "Saving while locked erased the key");

    settings.SteamApiKey = string.Empty;
    unlocked.SaveSettingsAsync(settings).GetAwaiter().GetResult();
    Assert(NewService().LoadSettingsAsync().GetAwaiter().GetResult().SteamApiKey.Length == 0, "The user must be able to remove the key");
}));

RunTest("LocalSteamLibraryService finds games in Linux Steam folders", () => InTempDirectory(home =>
{
    var dataHome = Path.Combine(home, ".local", "share");
    void AddGame(string library, int appId)
    {
        var steamapps = Directory.CreateDirectory(Path.Combine(library, "steamapps")).FullName;
        File.WriteAllText(Path.Combine(steamapps, $"appmanifest_{appId}.acf"), $"\"AppState\"\n{{\n\t\"appid\"\t\t\"{appId}\"\n\t\"name\"\t\t\"Game {appId}\"\n}}\n");
    }

    var native = Path.Combine(dataHome, "Steam");
    AddGame(native, 620);
    AddGame(Path.Combine(home, ".var", "app", "com.valvesoftware.Steam", ".local", "share", "Steam"), 400);
    AddGame(Path.Combine(home, "Games"), 70);
    File.WriteAllText(Path.Combine(native, "steamapps", "libraryfolders.vdf"), $$"""
    "libraryfolders"
    {
      "0" { "path" "{{native.Replace(@"\", @"\\")}}" }
      "1" { "path" "{{Path.Combine(home, "Games").Replace(@"\", @"\\")}}" }
    }
    """);
    if (!OperatingSystem.IsWindows())
    {
        Directory.CreateDirectory(Path.Combine(home, ".steam"));
        Directory.CreateSymbolicLink(Path.Combine(home, ".steam", "steam"), native);
    }

    var locator = new LinuxSteamLocator(home, dataHome);
    Assert(locator.FindSteamRoots().Count == 2, "Native and Flatpak roots expected once each");
    var ids = LocalSteamLibraryService.GetInstalledAppIds(locator, out var names);
    Assert(ids.SetEquals(new[] { 620, 400, 70 }) && names[70] == "Game 70", "Installed games failed");

    const string vdf = """{ "path" "/mnt/Games" "path" "/mnt/games" }""";
    Assert(LocalSteamLibraryService.ParseLibraryFoldersVdf(vdf, locator.PathComparer).Count == 2, "Linux paths are case-sensitive");
    Assert(LocalSteamLibraryService.ParseLibraryFoldersVdf(vdf).Count == 1, "Windows paths are not");
    Assert(new LinuxSteamLocator(Path.Combine(home, "none"), Path.Combine(home, "none")).FindSteamRoots().Count == 0, "Missing Steam must not fail");
}));

RunTest("LocalSteamLibraryService finds the Steam accounts of this computer", () => InTempDirectory(home =>
{
    void WriteAccount(string root, uint id32, string name, DateTime timestamp)
    {
        Directory.CreateDirectory(Path.Combine(root, "steamapps"));
        var cfgDir = Directory.CreateDirectory(Path.Combine(root, "userdata", id32.ToString(CultureInfo.InvariantCulture), "config")).FullName;
        var cfgPath = Path.Combine(cfgDir, "localconfig.vdf");
        File.WriteAllText(cfgPath, $"\"UserLocalConfigStore\"\n{{\n\t\"friends\"\n\t{{\n\t\t\"PersonaName\"\t\t\"{name}\"\n\t}}\n}}\n");
        File.SetLastWriteTimeUtc(cfgPath, timestamp);
    }

    var native = Path.Combine(home, ".local", "share", "Steam");
    var flatpak = Path.Combine(home, ".var", "app", "com.valvesoftware.Steam", ".local", "share", "Steam");
    var locator = new LinuxSteamLocator(home, Path.Combine(home, ".local", "share"));
    Assert(LocalSteamLibraryService.GetAccounts(locator).Count == 0, "Missing Steam must not fail");

    var t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    // 76561198000000001 -> id32 = 39734273, 002 -> 39734274, 003 -> 39734275
    WriteAccount(native, 39734273, "Ana", t0.AddSeconds(100));
    WriteAccount(native, 39734274, """Lu}is \"El {Rey\" \\o/""", t0.AddSeconds(300));
    WriteAccount(flatpak, 39734273, "Ana", t0.AddSeconds(200));
    WriteAccount(flatpak, 39734275, "", t0.AddSeconds(50));
    var accounts = LocalSteamLibraryService.GetAccounts(locator);
    Assert(accounts.Select(a => a.SteamId64[^1]).SequenceEqual("213"), "Accounts must appear once, the most recent first");
    Assert(accounts[0].Name == """Lu}is "El {Rey" \o/""", $"Name with quotes and braces failed: {accounts[0].Name}");
    Assert(accounts[2].Name == "76561198000000003", "An account without a name shows its SteamID");
    Assert(LocalSteamLibraryService.ParseLoginUsersVdf("\"users\" { \"76561198000000001\" { \"PersonaName\"").Count == 0, "A cut file must not fail");
}));

RunTest("LocalSteamLibraryService reads played games from localconfig.vdf", () =>
{
    var playtimes = LocalSteamLibraryService.ParsePlaytimes("""
    "UserLocalConfigStore"
    {
      "friends" { "1" { "name" "a } \" { b" "Playtime" "9" } }
      "Software" { "Valve" { "Steam" {
        "apps"
        {
          "620" { "LastPlayed" "1" "cloud" { "used_files" "3" } "Playtime" "966" }
          "70" { "Playtime" "0" }
          "400" { "LastPlayed" "1" }
          "99999999999" { "Playtime" "5" }
        }
      } } }
      "apps" { "10" { "Playtime" "7" } }
    }
    """);
    Assert(playtimes.Count == 2 && playtimes[620] == 966 && playtimes[70] == 0, "Unexpected playtimes");
    Assert(LocalSteamLibraryService.ParsePlaytimes("} } \"apps\" { \"620").Count == 0, "A damaged file must not fail");
});

RunTest("SteamStatsFileParser reads achievements and rejects damaged files", () =>
{
    var items = SteamStatsFileParser.ParseAchievements(SteamFiles.Schema(), SteamFiles.UserStats(), 620);
    Assert(items.Count == 3 && items.Count(i => i.IsUnlocked) == 1, "Unexpected achievements");
    var (first, secret, last) = (items[0], items[1], items[2]);
    Assert(first is { ApiName: "ACH_0", DisplayName: "Primero", DisplayNameEnglish: "First", Description: "Haz algo", IsUnlocked: false, IsHidden: false }, "Languages failed");
    Assert(first.IconUrl.EndsWith("/apps/620/a.jpg"), "Icon failed");
    Assert(secret is { IsHidden: true, IsUnlocked: false, Description: "" }, "A locked secret must not show its text");
    Assert(last is { DisplayName: "Plain", IsUnlocked: true } && last.UnlockTime!.Value.ToUnixTimeSeconds() == 1700000000, "The last bit or the unlock time failed");

    foreach (var broken in new[] { SteamFiles.Schema()[..40], Array.Empty<byte>(), new byte[] { 5, 0 }, new byte[4000] })
    {
        try { SteamStatsFileParser.ParseAchievements(broken, SteamFiles.UserStats(), 620); }
        catch (InvalidDataException) { continue; }
        throw new Exception("A damaged file must throw InvalidDataException");
    }
});

RunTest("SteamArtwork finds the pictures of newer games with one request", () =>
{
    var handler = new RecordingHandler { Status = 500 };
    var artwork = new SteamArtwork(new HttpClient(handler));
    string? Find(string url) => artwork.FindAsync(url).GetAwaiter().GetResult();
    var game = new SteamGame { AppId = 3527290 };

    Assert(Find(game.HeaderImageUrl) is null, "A failed request has no picture");
    handler.Status = 200;
    handler.Body = """{ "response": { "store_items": [ { "appid": 3527290, "assets": { "asset_url_format": "steam/apps/3527290/${FILENAME}?t=1", "header": "aa/header_alt.jpg", "library_capsule": "bb/library_capsule.jpg" } } ] } }""";
    Assert(Find(game.HeaderImageUrl) == "https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/3527290/aa/header_alt.jpg?t=1", "The header must be asked again after a failure");
    handler.Url = null;
    Assert(Find(game.CoverImageUrl)?.EndsWith("/bb/library_capsule.jpg?t=1") == true && Find(game.LogoImageUrl) is null && Find(game.HeroImageUrl) is null, "The other pictures failed");
    Assert(Find("https://example.com/steam/apps/1/header.jpg") is null && handler.Url is null, "Only one request for each game, and none for other addresses");

    foreach (var bad in new[] { "", "[]", "{}", """{ "response": { "store_items": [] } }""", """{ "response": { "store_items": [ { "success": 15 } ] } }""", """{ "response": { "store_items": [ { "assets": { "asset_url_format": 1 } } ] } }""" })
        Assert(SteamApiParser.ParseStoreArtworkJson(bad).Count == 0, $"'{bad}' has no pictures");
});

RunTest("SteamGuideHtmlParser matches complete words only", () =>
{
    int Hits(string title, string name, string line = "Texto sin relación con el logro.") => SteamGuideHtmlParser.FindAchievementExcerptsInGuide(
        new ParsedGuideDetail("1", "Guía", "https://steamcommunity.com/x", [new SteamGuideSection("s", title, "", line + "\nHabla con el herrero y termina su encargo.")]), [name]).Count;

    Assert(Hits("Tesoro del norte", "Oro") == 0 && Hits("Otros", "Oro", "Busca el tesoro") == 0, "A piece of a word is not the achievement");
    Assert(Hits("1.Oro", "Oro") == 1 && Hits("Logro: Oro!", "Oro") == 1 && Hits("El tesoro y el oro", "Oro") == 1 && Hits("Otros", "Oro", "3) Oro - secreto") == 1, "A complete word was not found");
    Assert(Hits("Dont Look Back", "Don't Look Back") == 1 && Hits("金トロフィー獲得", "トロフィー") == 1, "Apostrophes or Japanese failed");
    Assert(Hits("Cualquiera", "???") == 0, "A name with only symbols matched everything");
});

RunTest("SteamApiParser reads goals with thousands separators", () =>
{
    double? Goal(string description)
    {
        var items = new List<AchievementItem> { new() { ApiName = "KILLS", Description = description } };
        SteamApiParser.ApplyStatProgressToAchievements(items, new Dictionary<string, double> { ["KILLS"] = 4200 });
        return items[0].ProgressMax;
    }
    foreach (var text in new[] { "Elimina 10.000 enemigos", "Kill 10,000 enemies", "Elimina 10 000 enemigos", "Elimina 10\u00A0000 enemigos", "Elimina 10000 enemigos" })
        Assert(Goal(text) == 10000, $"'{text}' gave {Goal(text)}");
    Assert(Goal("Gana 1.000.000 de monedas") == 1000000 && Goal("Gana 50 veces.") == 50 && Goal("Termina el juego") is null, "Another goal failed");
});

RunTest("SettingsService never loses notes or writes a key that it cannot encrypt", () => InTempDirectory(dir =>
{
    var service = new SettingsService(dir, new LinuxSecretProtector(new FakeKeyring(), Path.Combine(dir, "secret.key")));
    var path = Path.Combine(dir, "achievement_notes.json");
    void Pin(string name) => service.SaveNoteAsync(1, name, new AchievementNote { IsPinned = true }).GetAwaiter().GetResult();
    int Notes() => service.LoadNotesAsync().GetAwaiter().GetResult().Count;
    Pin("A");
    Pin("B");
    Assert(Notes() == 2 && !File.Exists(path + ".tmp"), "The notes were not saved");

    File.WriteAllText(path, """{ "1:A": { "IsPinned": true }, "1:B" """);
    Assert(Notes() == 0, "A damaged file must not stop the app");
    Pin("C");
    Assert(Notes() == 1 && File.ReadAllText(path + ".bak").Contains("1:B"), "The damaged file must be kept in a copy");

    Assert(service.SaveSettingsAsync(new AppSettings { SteamApiKey = "OLD" }).GetAwaiter().GetResult(), "The settings were not saved");
    var broken = new SettingsService(dir, new BrokenProtector());
    Assert(!broken.SaveSettingsAsync(new AppSettings { SteamApiKey = "NEW" }).GetAwaiter().GetResult(), "The failure must be reported");
    Assert(!File.ReadAllText(Path.Combine(dir, "settings.json")).Contains("NEW") && service.LoadSettingsAsync().GetAwaiter().GetResult().SteamApiKey == "OLD", "The old key was lost, or the new one was written in plain text");

    service.ClearAllDataAsync().GetAwaiter().GetResult();
    Assert(!File.Exists(path) && !File.Exists(path + ".bak"), "Clearing the data must also remove the copy");
}));

RunTest("SteamService finds games whose name is a number", () =>
{
    var details = """{"2048":{"success":false}}""";
    var hits = """{ "items": [ { "id": 674310, "name": "THE 2048" } ] }""";
    List<SteamGame> Search() => new SteamService(new FakeSteam((url, _) => Task.FromResult(url.Contains("appdetails") ? details : hits))).SearchSteamStoreGamesAsync("2048").GetAwaiter().GetResult();
    Assert(Search() is [{ AppId: 674310 }], "The game was not found by name");
    details = """{"2048":{"success":true,"data":{"name":"Exact"}}}""";
    Assert(Search() is [{ AppId: 2048, Name: "Exact" }, { AppId: 674310 }], "The AppID must be first");
    (details, hits) = ("""{"2048":{"success":false}}""", """{ "items": [] }""");
    Assert(Search() is [{ AppId: 2048 }], "An AppID out of the store must still open");
});

RunTest("AchievementGuideService asks again after a cancelled or failed load", () => InTempDirectory(dir =>
{
    const string list = """<a href="https://steamcommunity.com/sharedfiles/filedetails/?id=77"><div class="workshopItemTitle">Guía</div></a>""";
    const string detail = """<div class="workshopItemTitle">Guía 100%</div><div class="subSection detailBox" id="5"><div class="subSectionTitle">Oro</div><div class="subSectionDesc">Habla con el herrero y termina su encargo.</div><div style="clear: both"></div></div>""";
    Assert(SteamGuideHtmlParser.ParseGuideSearchResults(list).Count == 1 && SteamGuideHtmlParser.ParseGuideDetailSections(detail, "https://x/?id=77").Sections.Count == 1, "The sample pages are wrong");

    string mode = "wait";
    var asked = new TaskCompletionSource();
    var steam = new SteamService(new FakeSteam(async (url, ct) =>
    {
        if (mode == "wait")
        {
            asked.TrySetResult();
            await Task.Delay(Timeout.Infinite, ct);
        }
        if (mode == "fail")
            throw new HttpRequestException("offline");
        // Only the general guides answer: they are the ones that were lost.
        return url.Contains("id=77") ? detail : (url.Contains("searchText=logros") || url.Contains("searchText=achievement&")) && url.Contains("browsefilter=") ? list : "";
    }));
    var guides = new AchievementGuideService(steam, new SettingsService(dir, new LinuxSecretProtector(new FakeKeyring(), Path.Combine(dir, "secret.key"))));
    Task<AchievementGuide> Open(CancellationToken ct = default) => guides.GetGuideForAchievementAsync(new SteamGame { AppId = 5, Name = "Juego" }, new AchievementItem { ApiName = "GOLD", DisplayName = "Oro" }, ct: ct);

    using var cts = new CancellationTokenSource();
    var first = Open(cts.Token);
    asked.Task.Wait(5000);
    cts.Cancel();
    try { first.GetAwaiter().GetResult(); Assert(false, "A cancelled load must not give a guide"); }
    catch (OperationCanceledException) { }

    mode = "fail";
    Assert(!Open().GetAwaiter().GetResult().HasExtractedContent, "Without a connection there is no guide");
    mode = "ok";
    Assert(Open().GetAwaiter().GetResult() is { HasExtractedContent: true } guide && guide.SummaryText.Contains("herrero"), "The guides of the game were lost until the app closes");

    int requests = 0;
    var busy = new AchievementGuideService(new SteamService(new FakeSteam((url, _) =>
    {
        if (url.Contains("duckduckgo"))
            return Task.FromResult("");
        requests++;
        throw new HttpRequestException("busy", null, System.Net.HttpStatusCode.TooManyRequests);
    })), new SettingsService(dir, new LinuxSecretProtector(new FakeKeyring(), Path.Combine(dir, "secret.key"))));
    Assert(busy.GetGuideForAchievementAsync(new SteamGame { AppId = 6, Name = "Juego" }, new AchievementItem { ApiName = "B", DisplayName = "B" }).GetAwaiter().GetResult() is { Notice.Length: > 0 } && requests == 1, $"The app must wait when Steam asks for it ({requests})");
}));

RunTest("RemoteImage only loads http and https addresses", () =>
{
    Assert(RemoteImage.IsSupportedUrl("https://example.com/a.png"), "https failed");
    Assert(!RemoteImage.IsSupportedUrl("file:///etc/passwd") && !RemoteImage.IsSupportedUrl("") && !RemoteImage.IsSupportedUrl(null), "Other addresses must be rejected");
});

// From here on the tests use the real views on Avalonia's headless platform, without a display.
AppBuilder.Configure<App>().UseHeadless(new AvaloniaHeadlessPlatformOptions()).SetupWithoutStarting();

RunTest("MarkdownRenderer puts the whole guide in one selectable text", () =>
{
    var block = new SelectableTextBlock();
    MarkdownRenderer.SetMarkdownText(block, "# Pasos\r\nHabla con **Ana**.\n\n1. Uno\n2. Dos\n\n- Punto `F5`");
    block.SelectAll();
    var lines = block.SelectedText.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    Assert(lines.SequenceEqual(new[] { "Pasos", "Habla con Ana.", "1. Uno", "2. Dos", "•  Punto  F5" }), $"Unexpected text: {string.Join('|', lines)}");
});

RunTest("L follows the language of the system unless the user chose one", () =>
{
    foreach (var (chosen, system, expected) in new[] { ("", "es-MX", "es"), ("", "ja-JP", "ja"), ("", "en-GB", "en"), ("", "fr-FR", "en"), ("ja", "es-ES", "ja") })
    {
        L.Use(chosen, CultureInfo.GetCultureInfo(system));
        Assert(L.Language == expected, $"'{chosen}' on {system} gave {L.Language}");
    }
    L.Use("en");
    Assert(L.T("Faltantes ({0})", 3) == "Missing (3)", "Translation with arguments failed");
    L.Use("es");
    Assert(L.T("Faltantes ({0})", 3) == "Faltantes (3)", "Spanish must stay as written");
});

RunTest("Translations has every text of the app", () =>
{
    var root = Path.Combine(Path.GetDirectoryName(SourcePath())!, "..", "..", "src", "AchievementHelper");
    var used = new HashSet<string>();
    foreach (var file in Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories).Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")))
    {
        if (file.EndsWith(".cs"))
            used.UnionWith(Regex.Matches(File.ReadAllText(file), """\bL\.T\("((?:[^"\\]|\\.)*)""").Select(m => Regex.Unescape(m.Groups[1].Value)));
        else if (file.EndsWith(".axaml"))
            used.UnionWith(Regex.Matches(File.ReadAllText(file), @"\{l:T '([^']*)'").Select(m => System.Net.WebUtility.HtmlDecode(m.Groups[1].Value)));
    }
    Assert(used.Count > 200, "The texts were not found in the source");
    used.UnionWith([
        "Más fáciles primero (% global alto)", "Más difíciles / raros primero (% global bajo)", "Alfabético (A - Z)", "Fecha de desbloqueo (recientes)",
        "Todas", "Solo fijados", "Perdible", "Multijugador", "DLC", AiGuideSummarizer.ProviderNone, AiGuideSummarizer.ProviderOpenAiCompatible, AiGuideSummarizer.ProviderOllama]);

    Assert(!used.Except(Translations.All.Keys).Any(), "Not translated: " + string.Join(" | ", used.Except(Translations.All.Keys)));
    Assert(!Translations.All.Keys.Except(used).Any(), "No longer used: " + string.Join(" | ", Translations.All.Keys.Except(used)));
    static string Places(string text) => string.Join(",", Regex.Matches(text, @"\{(\d)").Select(m => m.Groups[1].Value).Order());
    foreach (var (spanish, (english, japanese)) in Translations.All)
        Assert(Places(spanish) == Places(english) && Places(spanish) == Places(japanese), $"Different arguments: {spanish}");
});

foreach (var language in new[] { L.Spanish, L.English, L.Japanese })
RunTest($"MainWindow fits its minimum sizes and names every control ({language})", () => InTempDirectory(dir =>
{
    L.Use(language);
    var viewModel = new MainViewModel(new SettingsService(dir, new LinuxSecretProtector(new FakeKeyring(), Path.Combine(dir, "secret.key"))), new SteamService(), new LinuxSteamLocator(dir, dir), new FakeDesktop());
    var window = new MainWindow();
    window.Show();
    window.DataContext = viewModel;
    viewModel.IsSettingsExpanded = true;
    viewModel.IsFriendCompareExpanded = true;
    viewModel.AvailableUpdate = new AppUpdateInfo("v99.10.10", "https://example.com");
    viewModel.SelectedGame = new SteamGame { AppId = 620, Name = "Portal 2", PlaytimeMinutes = 1810 };
    var achievement = new AchievementItem { ApiName = "ACH_1", DisplayName = "Logro de prueba", Guide = new AchievementGuide { SummaryText = "Texto" } };
    viewModel.DisplayedAchievements.Add(achievement);
    viewModel.SelectedAchievement = achievement;

    foreach (var compact in new[] { false, true })
    foreach (var (tab, provider) in new[]
    {
        ("account", AiGuideSummarizer.ProviderNone), ("ai", AiGuideSummarizer.ProviderGemini), ("ai", AiGuideSummarizer.ProviderOpenRouter), ("ai", AiGuideSummarizer.ProviderOpenAiCompatible),
        ("ai", AiGuideSummarizer.ProviderOllama), ("app", AiGuideSummarizer.ProviderNone)
    })
    {
        viewModel.IsCompactMode = compact;
        viewModel.SettingsTab = tab;
        viewModel.AiProvider = provider;
        window.Width = viewModel.WindowMinWidth;
        window.Height = window.MinHeight;
        Dispatcher.UIThread.RunJobs();

        var controls = window.GetVisualDescendants().OfType<Control>()
            .Where(c => c is Button or TextBox or ComboBox or ListBox or ListBoxItem or ProgressBar or GridSplitter && c.IsEffectivelyVisible && c.TemplatedParent is null)
            .ToList();
        Assert(controls.Count > 20, "The window did not render");
        foreach (var control in controls)
        {
            var name = ControlAutomationPeer.CreatePeerForElement(control).GetName();
            Assert(name?.Any(char.IsLetter) == true, $"{control.GetType().Name} has no accessible name");

            foreach (var area in control.GetVisualAncestors().Where(v => v == window || v is Border b && (b.Classes.Contains("panel") || b.Classes.Contains("dialog"))))
            {
                var left = control.TranslatePoint(default, area)!.Value.X;
                Assert(left >= 0 && left + control.Bounds.Width <= area.Bounds.Width + 0.5, $"'{name}' is cut off at {window.Width} px");
            }
        }
    }
    window.Close();
    L.Use(L.Spanish);
}));

RunTest("SettingsView opens from the profile and closes with Escape", () => InTempDirectory(dir =>
{
    var viewModel = new MainViewModel(new SettingsService(dir, new LinuxSecretProtector(new FakeKeyring(), Path.Combine(dir, "secret.key"))), new SteamService(new EmptySteam()), new LinuxSteamLocator(dir, dir), new FakeDesktop());
    var window = new MainWindow();
    window.Show();
    window.DataContext = viewModel;
    viewModel.IsSettingsExpanded = false;
    Dispatcher.UIThread.RunJobs();
    var view = window.GetVisualDescendants().OfType<SettingsView>().Single();
    var profile = window.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("account"));
    Assert(!view.IsVisible, "The settings must start closed");

    profile.Focus();
    profile.Command!.Execute(null);
    Dispatcher.UIThread.RunJobs();
    Assert(view.IsVisible && view.IsKeyboardFocusWithin, "The keyboard must go into the settings");

    window.KeyPress(Avalonia.Input.Key.Escape, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.Escape, null);
    Dispatcher.UIThread.RunJobs();
    Assert(!view.IsVisible && profile.IsFocused, "Escape must close the settings and give the focus back");
    window.Close();
}));

RunTest("MainWindow connects with a detected account and keeps the API key", () => InTempDirectory(dir =>
{
    var config = Directory.CreateDirectory(Path.Combine(dir, "Steam", "userdata", "39734273", "config")).FullName;
    Directory.CreateDirectory(Path.Combine(dir, "Steam", "steamapps"));
    File.WriteAllText(Path.Combine(config, "localconfig.vdf"), "\"UserLocalConfigStore\" { \"friends\" { \"PersonaName\" \"Ana\" } }");
    var steam = new SteamService();
    steam.Http.Timeout = TimeSpan.FromMilliseconds(1); // No real requests: only the profile and the key matter here.
    var settings = new SettingsService(dir, new LinuxSecretProtector(new FakeKeyring(), Path.Combine(dir, "secret.key")));
    var viewModel = new MainViewModel(settings, steam, new LinuxSteamLocator(dir, dir), new FakeDesktop());
    var window = new MainWindow();
    window.Show();
    window.DataContext = viewModel;
    Dispatcher.UIThread.RunJobs();
    viewModel.SteamApiKey = "KEY"; // After the window has loaded the saved settings.

    var button = window.GetVisualDescendants().OfType<Button>().First(b => ControlAutomationPeer.CreatePeerForElement(b).GetName() == "Usar la cuenta Ana");
    Assert(button.IsEffectivelyVisible, "The account is not offered");
    button.Command!.Execute(button.CommandParameter);
    for (int i = 0; i < 500 && viewModel.IsBusyGames; i++)
    {
        Dispatcher.UIThread.RunJobs();
        Thread.Sleep(10);
    }

    var saved = settings.LoadSettingsAsync().GetAwaiter().GetResult();
    Assert(viewModel.ResolvedSteamId64 == "76561198000000001" && saved.SteamProfileInput == "76561198000000001", "The account was not connected");
    Assert(viewModel.ConnectedAccount?.Name == "Ana", "The header must show the name, also offline");
    Assert(viewModel.SteamApiKey == "KEY" && saved.SteamApiKey == "KEY", "The API key must be kept");
    window.Close();
}));

RunTest("MainViewModel uses the Steam files of this computer when Steam gives nothing", () => InTempDirectory(dir =>
{
    var root = Path.Combine(dir, "Steam");
    void Write(string path, byte[] content)
    {
        var file = Path.Combine(root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllBytes(file, content);
    }
    byte[] Text(string text) => System.Text.Encoding.UTF8.GetBytes(text);

    Write("steamapps/appmanifest_620.acf", Text("\"AppState\" { \"appid\" \"620\" \"name\" \"Portal 2\" }"));
    Write("steamapps/appmanifest_228980.acf", Text("\"AppState\" { \"appid\" \"228980\" \"name\" \"Steamworks Common Redistributables\" }"));
    Write("userdata/39734273/config/localconfig.vdf", Text("\"Steam\" { \"apps\" { \"620\" { \"Playtime\" \"90\" } } }"));
    Write("appcache/stats/UserGameStatsSchema_620.bin", SteamFiles.Schema());
    Write("appcache/stats/UserGameStats_39734273_620.bin", SteamFiles.UserStats());

    Write("appcache/stats/UserGameStats_39734273_400.bin", SteamFiles.UserStats());
    var played = LocalSteamLibraryService.GetPlayedGames(new LinuxSteamLocator(dir, dir), "76561198000000001").Select(g => g.AppId);
    Assert(played.Order().SequenceEqual(new[] { 400, 620, 228980 }), "Games with achievements but no playtime must be listed");

    var steam = new SteamService();
    steam.Http.Timeout = TimeSpan.FromMilliseconds(1); // Every request fails, as without a connection.
    var desktop = new FakeDesktop();
    var viewModel = new MainViewModel(new SettingsService(dir, new LinuxSecretProtector(new FakeKeyring(), Path.Combine(dir, "secret.key"))), steam, new LinuxSteamLocator(dir, dir), desktop);
    void Wait(Func<bool> busy)
    {
        for (int i = 0; i < 500 && busy(); i++)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }
    }

    viewModel.SteamProfileInput = "76561198000000001";
    viewModel.ConnectAndLoadGamesCommand.Execute(null);
    Wait(() => viewModel.IsBusyGames);
    Assert(viewModel.DisplayedGames.Count == 1 && viewModel.DisplayedGames[0] is { Name: "Portal 2", PlaytimeMinutes: 90, IsInstalled: true }, "The local library was not used");
    Assert(!viewModel.HasError && !viewModel.IsSettingsExpanded, "Local data is not an error");

    viewModel.SelectedGame = viewModel.DisplayedGames[0];
    Wait(() => viewModel.IsBusyAchievements);
    Assert(viewModel.TotalCount == 3 && viewModel.UnlockedCount == 1 && !viewModel.HasError, "The local achievements were not used");

    // Another account has no files here, so it must not get this one's games.
    viewModel.SteamProfileInput = "76561198000000002";
    viewModel.ConnectAndLoadGamesCommand.Execute(null);
    Wait(() => viewModel.IsBusyGames);
    Assert(viewModel.HasError, "Without any data the user must see an error");
}));

RunTest("MainWindow offers the API key guide only when a key would help", () => InTempDirectory(dir =>
{
    var steam = new SteamService(new EmptySteam());
    var desktop = new FakeDesktop();
    var viewModel = new MainViewModel(new SettingsService(dir, new LinuxSecretProtector(new FakeKeyring(), Path.Combine(dir, "secret.key"))), steam, new LinuxSteamLocator(dir, dir), desktop);
    var window = new MainWindow();
    window.Show();
    window.DataContext = viewModel;
    Dispatcher.UIThread.RunJobs();
    Button Guide() => window.GetVisualDescendants().OfType<Button>().First(b => b.Content as string == "Cómo obtener una API Key");
    void Connect(string key)
    {
        viewModel.SteamApiKey = key;
        viewModel.SteamProfileInput = "76561198000000001";
        viewModel.ConnectAndLoadGamesCommand.Execute(null);
        for (int i = 0; i < 500 && viewModel.IsBusyGames; i++)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }
        Dispatcher.UIThread.RunJobs();
    }

    Connect("");
    Assert(viewModel.IsSettingsExpanded && Guide().IsEffectivelyVisible, "The guide is not offered");
    Guide().Command!.Execute(Guide().CommandParameter);
    Assert(desktop.Opened.SequenceEqual(new[] { "https://vasitos.github.io/AchievementHelper/#api-key" }), "The guide must open the website");
    Connect("KEY");
    Assert(!Guide().IsEffectivelyVisible, "With a key the guide is not needed");
    window.Close();
}));

RunTest("AI is on for a new user, stays off when removed and is asked again after a failure", () => InTempDirectory(dir =>
{
    var settings = new SettingsService(dir, new LinuxSecretProtector(new FakeKeyring(), Path.Combine(dir, "secret.key")));
    var fresh = settings.LoadSettingsAsync().GetAwaiter().GetResult();
    Assert(fresh.AiProvider == AiGuideSummarizer.ProviderOpenAiCompatible && AiGuideSummarizer.BuildChatUrl(fresh.OpenAiEndpoint, "").Contains("pollinations") && fresh.OpenAiModel.Length > 0, "A new user has no AI");
    settings.SaveSettingsAsync(new AppSettings { AiProvider = AiGuideSummarizer.ProviderNone }).GetAwaiter().GetResult();
    Assert(settings.LoadSettingsAsync().GetAwaiter().GetResult().AiProvider == AiGuideSummarizer.ProviderNone, "The AI came back after it was removed");

    settings.SaveGuideToCacheAsync(620, new AchievementGuide
    {
        AchievementApiName = "A", Language = L.Language, SummaryText = "Pasos", HasExtractedContent = true, AiFailed = true, Sources = [new GuideSourceLink()]
    }).GetAwaiter().GetResult();
    var handler = new RecordingHandler { Status = 402 };
    AchievementGuide Open(AppSettings ai) => new AchievementGuideService(new SteamService(new EmptySteam()), settings, new HttpClient(handler))
        .GetGuideForAchievementAsync(new SteamGame { AppId = 620, Name = "Portal 2" }, new AchievementItem { ApiName = "A", DisplayName = "A" }, aiSettings: ai).GetAwaiter().GetResult();

    Assert(Open(fresh) is { SummaryText: "Pasos", AiFailed: true, Notice.Length: > 0 }, "A failure must keep the guide");
    handler.Status = 200;
    handler.Body = """{ "choices": [ { "message": { "content": "Resumen" } } ] }""";
    Assert(Open(fresh) is { SummaryText: "Resumen", IsAiEnhanced: true, AiFailed: false, Sources.Count: 1 }, "The AI was not asked again");
    handler.Url = null;
    Assert(Open(fresh).SummaryText == "Resumen" && handler.Url is null, "A finished summary must come from the cache");

    void Save(AchievementGuide guide) => settings.SaveGuideToCacheAsync(620, guide with { AchievementApiName = "A", Language = L.Language, HasExtractedContent = true }).GetAwaiter().GetResult();
    Save(new AchievementGuide { SummaryText = "Pasos", AiFailed = true });
    handler.Body = """{ "choices": [ { "message": { "content": "SIN_DATOS" } } ] }""";
    Assert(Open(fresh) is { SummaryText: "Pasos", IsAiEnhanced: false, AiFailed: false, Notice.Length: > 0 }, "Without an answer in the sources, their text must stay");
    // Summaries of older versions can have invented steps.
    Save(new AchievementGuide { SummaryText = "Inventado", IsAiEnhanced = true });
    handler.Url = null;
    Assert(Open(fresh) is { HasExtractedContent: false, IsAiEnhanced: false } guide && guide.SummaryText != "Inventado" && handler.Url is null, "Without sources the AI must not be asked");
}));

RunTest("AiGuideSummarizer reads the models of every service", () =>
{
    string Models(string json) => string.Join(",", AiGuideSummarizer.ParseModels(json));
    Assert(Models("""{ "data": [ { "id": "z/paid" }, { "id": "b/x:free" }, { "id": "openrouter/free" }, { "id": "a/paid" } ] }""") == "openrouter/free,b/x:free,a/paid,z/paid", "The free models must be first");
    Assert(Models("""{ "models": [ { "name": "models/gemini-a", "supportedGenerationMethods": [ "generateContent" ] }, { "name": "models/embed", "supportedGenerationMethods": [ "embedContent" ] } ] }""") == "gemini-a", "Gemini failed");
    Assert(Models("""{ "models": [ { "name": "llama3.2:latest" } ] }""") == "llama3.2:latest", "Ollama failed");
    Assert(Models("""[ { "name": "openai-fast" } ]""") == "openai-fast", "A plain list failed");
    foreach (var bad in new[] { "", "**Welcome**", "{}", "[1]", """{ "data": null }""", """[ { "x": 1 } ]""" })
        Assert(Models(bad) == "", $"'{bad}' is not a list of models");
    Assert(AiGuideSummarizer.BuildModelsUrl("https://ai.example.com/v1/chat/completions", "K") == "https://ai.example.com/v1/models", "The full address failed");
    Assert(AiGuideSummarizer.BuildModelsUrl(AppSettings.DefaultOpenAiEndpoint + "/", "") == "https://text.pollinations.ai/models", "The list of Pollinations failed");
});

RunTest("SettingsView lists the models and keeps the one that the user writes", () => InTempDirectory(dir =>
{
    var port = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
    port.Start();
    var address = $"http://localhost:{((System.Net.IPEndPoint)port.LocalEndpoint).Port}";
    port.Stop();
    using var server = new System.Net.HttpListener();
    server.Prefixes.Add(address + "/");
    server.Start();
    _ = Task.Run(() =>
    {
        while (true)
        {
            System.Net.HttpListenerContext context;
            try { context = server.GetContext(); }
            catch { return; } // The test has ended.
            context.Response.StatusCode = context.Request.RawUrl == "/v1/models" ? 200 : 404;
            context.Response.Close(System.Text.Encoding.UTF8.GetBytes("""{ "data": [ { "id": "model-b" }, { "id": "model-a" } ] }"""), willBlock: false);
        }
    });

    var settings = new SettingsService(dir, new LinuxSecretProtector(new FakeKeyring(), Path.Combine(dir, "secret.key")));
    settings.SaveSettingsAsync(new AppSettings { AiProvider = AiGuideSummarizer.ProviderNone, OpenAiEndpoint = "", OpenAiModel = "" }).GetAwaiter().GetResult();
    var viewModel = new MainViewModel(settings, new SteamService(new EmptySteam()), new LinuxSteamLocator(dir, dir), new FakeDesktop());
    var window = new MainWindow();
    window.Show();
    window.DataContext = viewModel;
    void Wait(Func<bool> until)
    {
        for (int i = 0; i < 500 && !until(); i++)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }
        Dispatcher.UIThread.RunJobs();
    }
    _ = viewModel.InitializeAsync();
    Wait(() => viewModel.OpenAiModel.Length > 0);
    Assert(viewModel.OpenAiEndpoint == AppSettings.DefaultOpenAiEndpoint && viewModel.OpenAiModel == AppSettings.DefaultOpenAiModel, "An empty service must get the default one");
    Assert(viewModel.AiProvider == AiGuideSummarizer.ProviderNone, "The AI must stay off");

    viewModel.IsSettingsExpanded = true;
    viewModel.SettingsTab = "ai";
    viewModel.AiProvider = AiGuideSummarizer.ProviderOpenAiCompatible;
    viewModel.OpenAiEndpoint = address + "/v1";
    Dispatcher.UIThread.RunJobs();
    ComboBox Box() => window.GetVisualDescendants().OfType<ComboBox>().Single(c => c.IsEditable && c.IsEffectivelyVisible);
    Box().Text = "my-model";
    Assert(viewModel.OpenAiModel == "my-model", "A written model was lost");

    Box().IsDropDownOpen = true;
    Wait(() => viewModel.AiModels.Count > 0);
    Assert(viewModel.AiModels.SequenceEqual(["model-a", "model-b"]) && viewModel.OpenAiModel == "my-model" && Box().Text == "my-model", $"Opening the list left '{viewModel.OpenAiModel}' and {viewModel.AiModels.Count} models: {viewModel.AiStatus}");
    Box().SelectedIndex = 1;
    Dispatcher.UIThread.RunJobs();
    Assert(viewModel.OpenAiModel == "model-b", "The chosen model was not used");
    Box().IsDropDownOpen = false;

    var others = (viewModel.GeminiModel, viewModel.OpenRouterModel, viewModel.OllamaModel);
    foreach (var provider in new[] { AiGuideSummarizer.ProviderGemini, AiGuideSummarizer.ProviderOpenRouter, AiGuideSummarizer.ProviderOllama, AiGuideSummarizer.ProviderNone, AiGuideSummarizer.ProviderOpenAiCompatible })
    {
        viewModel.AiProvider = provider;
        Dispatcher.UIThread.RunJobs();
    }
    Assert(viewModel.AiModels.Count == 0 && viewModel.OpenAiModel == "model-b" && Box().Text == "model-b", $"Changing the service left '{viewModel.OpenAiModel}'");
    Assert(others == (viewModel.GeminiModel, viewModel.OpenRouterModel, viewModel.OllamaModel), "Changing the service changed another model");

    viewModel.OpenAiEndpoint = address + "/other";
    Box().IsDropDownOpen = true;
    Wait(() => viewModel.AiStatus.Contains("404"));
    Assert(viewModel.AiStatus.Contains("404") && viewModel.OpenAiModel == "model-b", $"A failed list gave '{viewModel.AiStatus}'");
    window.Close();
}));

RunTest("MainViewModel tests the AI connection when it is saved", () => InTempDirectory(dir =>
{
    var port = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
    port.Start();
    var address = $"http://localhost:{((System.Net.IPEndPoint)port.LocalEndpoint).Port}";
    port.Stop();
    using var server = new System.Net.HttpListener();
    server.Prefixes.Add(address + "/");
    server.Start();
    using var release = new ManualResetEventSlim();
    _ = Task.Run(() =>
    {
        while (true)
        {
            System.Net.HttpListenerContext context;
            try { context = server.GetContext(); }
            catch { return; } // The test has ended.
            var key = context.Request.Headers["Authorization"];
            if (key == "Bearer SLOW")
                release.Wait();
            context.Response.StatusCode = key == "Bearer BAD" ? 401 : 200;
            context.Response.Close(System.Text.Encoding.UTF8.GetBytes("""{ "choices": [ { "message": { "content": "OK" } } ] }"""), willBlock: false);
        }
    });

    var viewModel = new MainViewModel(new SettingsService(dir, new LinuxSecretProtector(new FakeKeyring(), Path.Combine(dir, "secret.key"))), new SteamService(new EmptySteam()), new LinuxSteamLocator(dir, dir), new FakeDesktop())
    {
        AiProvider = AiGuideSummarizer.ProviderOpenAiCompatible, OpenAiEndpoint = address + "/v1", OpenAiModel = "m"
    };
    void Wait(Func<bool> until)
    {
        for (int i = 0; i < 1000 && !until(); i++)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }
    }
    void Save(string key)
    {
        viewModel.OpenAiApiKey = key;
        viewModel.SaveAiSettingsCommand.Execute(null);
    }
    void Finish() => Wait(() => viewModel.SaveAiSettingsCommand.CanExecute(null));

    Save("GOOD");
    Finish();
    Assert(viewModel.IsAiConnected && viewModel.AiStatus.Contains("Conexión correcta"), $"A good key gave '{viewModel.AiStatus}'");
    Save("BAD");
    Assert(!viewModel.IsAiConnected, "A change must remove the last result");
    Finish();
    Assert(!viewModel.IsAiConnected && viewModel.AiStatus.Contains("rechazó"), $"A bad key gave '{viewModel.AiStatus}'");

    Save("SLOW");
    Wait(() => viewModel.AiStatus.Contains("Probando"));
    viewModel.OpenAiApiKey = "OTHER";
    release.Set();
    Finish();
    Assert(!viewModel.IsAiConnected && viewModel.AiStatus.Length == 0, "The result of an old key must not be shown for the new one");
}));

RunTest("MainWindow keeps the open game and never mixes achievements", () => InTempDirectory(dir =>
{
    const string me = "76561198000000001";
    string Xml(string name, bool unlocked = false) => $"<playerstats><privacyState>public</privacyState><achievements><achievement closed=\"{(unlocked ? 1 : 0)}\"><name>{name}</name><apiname>{name}</apiname><description>d</description></achievement><achievement closed=\"0\"><name>{name}2</name><apiname>{name}2</apiname><description>d</description></achievement></achievements></playerstats>";
    var answers = new Dictionary<int, Func<CancellationToken, Task<string>>> { [1] = _ => Task.FromResult(Xml("UNO")), [2] = async ct => { await Task.Delay(Timeout.Infinite, ct); return ""; } };
    var steam = new SteamService(new FakeSteam((url, ct) => Regex.Match(url, @"/stats/(\d+)/") is { Success: true } m ? answers[int.Parse(m.Groups[1].Value)](ct) : Task.FromResult("")));
    var viewModel = new MainViewModel(new SettingsService(dir, new LinuxSecretProtector(new FakeKeyring(), Path.Combine(dir, "secret.key"))), steam, new LinuxSteamLocator(dir, dir), new FakeDesktop());
    var window = new MainWindow();
    window.Show();
    window.DataContext = viewModel;
    var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    typeof(MainViewModel).GetProperty("ResolvedSteamId64")!.SetValue(viewModel, me);
    typeof(MainViewModel).GetField("_userLibraryGames", flags)!.SetValue(viewModel, new List<SteamGame> { new() { AppId = 1, Name = "Portal" }, new() { AppId = 2, Name = "Balatro" } });
    void Wait(Func<bool> until)
    {
        for (int i = 0; i < 300 && !until(); i++)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }
        Dispatcher.UIThread.RunJobs();
    }
    void Search(string text)
    {
        viewModel.GameSearchQuery = text;
        Dispatcher.UIThread.RunJobs();
    }
    Task Refresh() => (Task)typeof(MainViewModel).GetMethod("LoadAchievementsForSelectedGameAsync", flags)!.Invoke(viewModel, [viewModel.SelectedGame, true])!;

    Search(" ");
    var list = window.GetVisualDescendants().OfType<ListBox>().First(l => l.ItemsSource == viewModel.DisplayedGames);
    var portal = viewModel.DisplayedGames.Single(g => g.AppId == 1);
    list.SelectedItem = portal;
    Wait(() => viewModel.TotalCount == 2 && !viewModel.IsBusyAchievements);
    Assert(viewModel.SelectedGame == portal && viewModel.TotalCount == 2, $"The game did not open: {viewModel.ErrorMessage}");

    var achievement = viewModel.SelectedAchievement;
    Search("port");
    Assert(viewModel.SelectedGame == portal && list.SelectedItem == portal && viewModel.SelectedAchievement == achievement, "A search closed the open game");
    Search("bala");
    Assert(viewModel.SelectedGame == portal && viewModel.TotalCount == 2 && viewModel.DisplayedGames.Count == 1, "A search without the open game closed it");
    Search("");
    Assert(viewModel.SelectedGame == portal && list.SelectedItem == portal, "The open game was not marked again");

    // Automatic refresh
    foreach (var item in viewModel.DisplayedAchievements)
        item.FriendUnlocked = true;
    answers[1] = _ => throw new HttpRequestException("offline");
    var failing = Refresh();
    Wait(() => failing.IsCompleted);
    Assert(viewModel.TotalCount == 2 && !viewModel.HasError && viewModel.StatusMessage.Contains("Se intentará de nuevo"), "A failed refresh removed the achievements");
    answers[1] = _ => Task.FromResult(Xml("UNO", unlocked: true));
    var working = Refresh();
    Wait(() => working.IsCompleted);
    Assert(viewModel.UnlockedCount == 1 && viewModel.DisplayedAchievements.All(a => a.FriendUnlocked == true) && viewModel.FriendComparisonSummary.Contains("2/2"), "The refresh lost the friend");

    // A slow game
    list.SelectedItem = viewModel.DisplayedGames.Single(g => g.AppId == 2);
    Dispatcher.UIThread.RunJobs();
    Assert(viewModel.IsBusyAchievements && viewModel.TotalCount == 0 && viewModel.DisplayedAchievements.Count == 0 && viewModel.SelectedAchievement is null, "The achievements of the last game are still there");
    answers[2] = _ => throw new TaskCanceledException("timeout");
    list.SelectedItem = portal;
    Wait(() => viewModel.TotalCount == 2 && !viewModel.IsBusyAchievements);
    Assert(viewModel.TotalCount == 2 && !viewModel.HasError, "Going back to the first game failed");
    list.SelectedItem = viewModel.DisplayedGames.Single(g => g.AppId == 2);
    Wait(() => viewModel.HasError);
    Assert(viewModel.ErrorMessage?.Contains("tardó demasiado") == true && !viewModel.IsBusyAchievements, $"A timeout gave '{viewModel.ErrorMessage}'");

    viewModel.SelectGameCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    Assert(viewModel.SelectedGame is null && list.SelectedItem is null, "The user must be able to close the game");
    window.Close();
}));

RunTest("MainWindow opens a game from the home shelf and goes back", () => InTempDirectory(dir =>
{
    var viewModel = new MainViewModel(new SettingsService(dir, new LinuxSecretProtector(new FakeKeyring(), Path.Combine(dir, "secret.key"))), new SteamService(), new LinuxSteamLocator(dir, dir), new FakeDesktop());
    var window = new MainWindow();
    window.Show();
    for (int i = 0; i < 30; i++)
        viewModel.DisplayedGames.Add(new SteamGame { AppId = -1 - i, Name = $"Juego {i}" });
    window.DataContext = viewModel;
    viewModel.ToggleCompactModeCommand.Execute(null); // The shelf is the only way to pick a game in Mini mode.
    window.Width = viewModel.WindowMinWidth;
    window.UpdateLayout();
    Dispatcher.UIThread.RunJobs();

    Button? Cover(int i) => window.GetVisualDescendants().OfType<Button>()
        .FirstOrDefault(b => b.IsEffectivelyVisible && b.CommandParameter == viewModel.DisplayedGames[i]);
    Assert(viewModel.ShelfGames.Count() == 24, "The shelf must stay limited");
    Assert(Cover(1) is not null && ControlAutomationPeer.CreatePeerForElement(Cover(1)!).GetName() == "Juego 1", "The cover is missing or has no name");

    var chosen = viewModel.DisplayedGames[1];
    Cover(1)!.Command!.Execute(chosen);
    Dispatcher.UIThread.RunJobs();
    Assert(viewModel.SelectedGame == chosen && Cover(1) is null, "The cover must open its game");

    viewModel.ShowHomeCommand.Execute(null);
    Assert(!viewModel.HasSelectedGame, "Biblioteca must go back to the shelf");
    window.Close();
}));

RunTest("MainWindow hides the game list and gives it back its width", () => InTempDirectory(dir =>
{
    var viewModel = new MainViewModel(new SettingsService(dir, new LinuxSecretProtector(new FakeKeyring(), Path.Combine(dir, "secret.key"))), new SteamService(), new LinuxSteamLocator(dir, dir), new FakeDesktop());
    var window = new MainWindow();
    window.Show();
    window.DataContext = viewModel;
    Dispatcher.UIThread.RunJobs();

    var panel = window.FindControl<Border>("GamesPanel")!;
    var column = window.FindControl<Grid>("Workspace")!.ColumnDefinitions[0];
    var width = column.ActualWidth;
    var toggle = window.GetVisualDescendants().OfType<Button>()
        .First(b => ControlAutomationPeer.CreatePeerForElement(b).GetName() == "Mostrar u ocultar la lista de juegos");

    toggle.Command!.Execute(null);
    Dispatcher.UIThread.RunJobs();
    Assert(!panel.IsVisible && column.ActualWidth == 0, "The hidden list must leave no gap");

    // Going through Mini mode must neither open the list nor lose its width.
    viewModel.IsCompactMode = true;
    viewModel.IsCompactMode = false;
    Dispatcher.UIThread.RunJobs();
    Assert(!panel.IsVisible, "Mini mode must not open the list");

    toggle.Command!.Execute(null);
    Dispatcher.UIThread.RunJobs();
    Assert(panel.IsVisible && width > 0 && column.ActualWidth == width, "The list must come back with its width");
    window.Close();
}));

RunTest("MainWindow shows games, achievements and the guide", () => InTempDirectory(dir =>
{
    var desktop = new FakeDesktop();
    var viewModel = new MainViewModel(
        new SettingsService(dir, new LinuxSecretProtector(new FakeKeyring(), Path.Combine(dir, "secret.key"))),
        new SteamService(),
        new LinuxSteamLocator(dir, dir),
        desktop);
    var window = new MainWindow();
    window.Show();
    window.DataContext = viewModel; // After Loaded, so the test never calls InitializeAsync or the network.

    var game = new SteamGame { AppId = 620, Name = "Portal 2" };
    viewModel.DisplayedGames.Add(game);
    viewModel.SelectedGame = game;
    var achievement = new AchievementItem
    {
        ApiName = "ACH_1",
        DisplayName = "Logro de prueba",
        Guide = new AchievementGuide
        {
            SummaryText = "Texto de la **guía**",
            Sources = { new GuideSourceLink { Title = "Fuente de prueba", Url = "https://example.com/guide", SourceName = "Web" } }
        }
    };
    viewModel.DisplayedAchievements.Add(achievement);
    viewModel.SelectedAchievement = achievement;
    Dispatcher.UIThread.RunJobs();

    var texts = window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();
    foreach (var expected in new[] { "Portal 2", "Logro de prueba", "Fuente de prueba", "https://example.com/guide", "Faltantes (0)" })
        Assert(texts.Contains(expected), $"'{expected}' is not visible");

    var keyBox = window.GetVisualDescendants().OfType<TextBox>().First(t => t.PasswordChar != '\0');
    keyBox.Text = "KEY";
    Assert(viewModel.SteamApiKey == "KEY" && !keyBox.RevealPassword, "The API key field must be bound and masked");
    viewModel.ShowApiKeys = true;
    Assert(keyBox.RevealPassword, "ShowApiKeys must reveal the key");

    viewModel.LaunchGameCommand.Execute(null);
    viewModel.OpenUrlCommand.Execute("https://example.com/guide");
    viewModel.OpenUrlCommand.Execute("file:///etc/passwd");
    Assert(desktop.Opened.SequenceEqual(new[] { "steam://run/620", "https://example.com/guide" }), "Unexpected links opened");
    viewModel.CopyUrlCommand.Execute("https://example.com/guide");
    Assert(desktop.Copied == "https://example.com/guide", "Copy failed");

    desktop.Fail = true;
    viewModel.OpenUrlCommand.Execute("https://example.com/guide");
    Assert(viewModel.HasError, "A system without a browser must show an error, not crash");
    window.Close();
}));

Console.WriteLine();
RunTest("AppSettings overlay fields round-trip through SettingsService", () => InTempDirectory(dir =>
{
    var defaults = new AppSettings();
    Assert(defaults is { OverlayX: null, OverlayY: null, OverlayWidth: 340, OverlayHeight: 420, OverlayMode: "Guía", OverlayClickThrough: false, FollowActiveGame: true, ToggleOverlayHotkey: "Ctrl+Alt+O", ClickThroughHotkey: "Ctrl+Alt+P" } && defaults.OverlayOpacity == 0.85, "Wrong overlay defaults");

    var service = new SettingsService(dir);
    service.SaveSettingsAsync(new AppSettings
    {
        OverlayX = 12, OverlayY = -30, OverlayWidth = 500, OverlayHeight = 300, OverlayOpacity = 0.5, OverlayMode = "Pendientes",
        OverlayClickThrough = true, FollowActiveGame = false, ToggleOverlayHotkey = "Ctrl+Shift+H", ClickThroughHotkey = "Ctrl+Shift+J"
    }).GetAwaiter().GetResult();
    var loaded = new SettingsService(dir).LoadSettingsAsync().GetAwaiter().GetResult();
    Assert(loaded is { OverlayX: 12, OverlayY: -30, OverlayWidth: 500, OverlayHeight: 300, OverlayMode: "Pendientes", OverlayClickThrough: true, FollowActiveGame: false, ToggleOverlayHotkey: "Ctrl+Shift+H", ClickThroughHotkey: "Ctrl+Shift+J" } && loaded.OverlayOpacity == 0.5, "Overlay settings were not kept");
}));

RunTest("OverlayLayout keeps a visible window unchanged", () =>
{
    var screens = new[] { (0, 0, 1920, 1080) };
    Assert(OverlayLayout.Clamp(100, 100, 340, 420, screens) == (100, 100, 340, 420), "A visible window moved");
});

RunTest("OverlayLayout moves a window off every screen back onto the first screen", () =>
{
    var screens = new[] { (0, 0, 1920, 1080) };
    foreach (var (x, y) in new[] { (5000, 100), (100, -4000), (1900, 100), (-330, 100) })
    {
        var r = OverlayLayout.Clamp(x, y, 340, 420, screens);
        Assert(r.X >= 0 && r.Y >= 0 && r.X + r.Width <= 1920 && r.Y + r.Height <= 1080, $"({x},{y}) stayed off screen: {r}");
    }
});

RunTest("OverlayLayout enforces minimum size 280x240 and maximum of the screen", () =>
{
    var screens = new[] { (0, 0, 1920, 1080) };
    Assert(OverlayLayout.Clamp(0, 0, 100, 50, screens) is (_, _, 280, 240), "Minimum size not enforced");
    Assert(OverlayLayout.Clamp(0, 0, 5000, 5000, screens) is (0, 0, 1920, 1080), "Maximum size not enforced");
});

RunTest("OverlayLayout with null position centers on the first screen", () =>
{
    Assert(OverlayLayout.Clamp(null, null, 340, 420, new[] { (0, 0, 1920, 1080) }) == (790, 330, 340, 420), "Not centered");
    Assert(OverlayLayout.Clamp(null, null, 340, 420, Array.Empty<(int, int, int, int)>()) == (790, 330, 340, 420), "No screens must use 1920x1080");
});

RunTest("OverlayLayout accepts a window on a second monitor", () =>
{
    var screens = new[] { (0, 0, 1920, 1080), (1920, 0, 1920, 1080) };
    Assert(OverlayLayout.Clamp(2500, 200, 340, 420, screens) == (2500, 200, 340, 420), "A window on the second monitor moved");
});

RunTest("OverlayLayout opacity is clamped to 0.3..1.0", () =>
{
    Assert(OverlayLayout.ClampOpacity(0.1) == 0.3 && OverlayLayout.ClampOpacity(2) == 1.0 && OverlayLayout.ClampOpacity(0.5) == 0.5 && OverlayLayout.ClampOpacity(double.NaN) == 0.85, "Wrong opacity clamp");
});

RunTest("LocalSteamLibraryService.ParseInstallDir reads installdir from an appmanifest", () =>
{
    Assert(LocalSteamLibraryService.ParseInstallDir("\"AppState\"\n{\n\t\"appid\"\t\t\"1145360\"\n\t\"installdir\"\t\t\"Hades\"\n}") == "Hades", "installdir not read");
    Assert(LocalSteamLibraryService.ParseInstallDir("\"AppState\"\n{\n\t\"appid\"\t\t\"1\"\n}") is null && LocalSteamLibraryService.ParseInstallDir("") is null, "Missing installdir must give null");
});

RunTest("LocalSteamLibraryService.GetInstalledGameFolders joins each library with steamapps/common/installdir", () => InTempDirectory(root =>
{
    var steamapps = Directory.CreateDirectory(Path.Combine(root, "steamapps")).FullName;
    File.WriteAllText(Path.Combine(steamapps, "appmanifest_7.acf"), "\"AppState\"\n{\n\t\"appid\"\t\t\"7\"\n\t\"name\"\t\t\"Seven\"\n\t\"installdir\"\t\t\"Seven Game\"\n}\n");
    File.WriteAllText(Path.Combine(steamapps, "appmanifest_8.acf"), "\"AppState\"\n{\n\t\"appid\"\t\t\"8\"\n}\n");
    var folders = LocalSteamLibraryService.GetInstalledGameFolders(new FixedSteamLocator(root));
    Assert(folders.Count == 1 && folders[0] == (7, Path.Combine(steamapps, "common", "Seven Game")), $"Unexpected folders: {string.Join(";", folders)}");
}));

var installedFolders = new List<(int AppId, string FolderPath)>
{
    (1, @"C:\Steam\steamapps\common\Hades"),
    (2, @"C:\Steam\steamapps\common\Hades II"),
    (3, @"C:\Steam\steamapps\common\Hades\Mods\Sub")
};

RunTest("ActiveGameTracker picks the game whose folder contains the foreground exe", () =>
{
    var tracker = new ActiveGameTracker(installedFolders, StringComparison.OrdinalIgnoreCase);
    Assert(tracker.Update(@"C:\Steam\steamapps\common\Hades\x64\Hades.exe", false) == 1 && tracker.ActiveAppId == 1, "Hades not detected");
});

RunTest("ActiveGameTracker keeps the last game when a browser or its own window is in front", () =>
{
    var tracker = new ActiveGameTracker(installedFolders, StringComparison.OrdinalIgnoreCase);
    tracker.Update(@"C:\Steam\steamapps\common\Hades\Hades.exe", false);
    Assert(tracker.Update(@"C:\Program Files\Browser\browser.exe", false) == 1, "A browser cleared the active game");
    Assert(tracker.Update(@"C:\Steam\steamapps\common\Hades II\Hades2.exe", true) == 1, "Its own window changed the game");
    Assert(tracker.Update(null, false) == 1, "No window cleared the active game");
});

RunTest("ActiveGameTracker switches when another installed game takes the foreground", () =>
{
    var tracker = new ActiveGameTracker(installedFolders, StringComparison.OrdinalIgnoreCase);
    tracker.Update(@"C:\Steam\steamapps\common\Hades\Hades.exe", false);
    Assert(tracker.Update(@"C:\Steam\steamapps\common\Hades II\Hades2.exe", false) == 2, "Did not switch to the second game");
});

RunTest("ActiveGameTracker prefers the longest matching folder and ignores sibling prefixes", () =>
{
    var tracker = new ActiveGameTracker(installedFolders, StringComparison.OrdinalIgnoreCase);
    Assert(tracker.Update(@"C:\Steam\steamapps\common\Hades\Mods\Sub\tool.exe", false) == 3, "Longest folder must win");
    var other = new ActiveGameTracker(new List<(int, string)> { (1, @"C:\Steam\steamapps\common\Hades") }, StringComparison.OrdinalIgnoreCase);
    Assert(other.Update(@"C:\Steam\steamapps\common\Hades II\Hades2.exe", false) is null, "Hades must not match Hades II");
});

RunTest("ActiveGameTracker honors the path comparison and accepts both separators", () =>
{
    var insensitive = new ActiveGameTracker(installedFolders, StringComparison.OrdinalIgnoreCase);
    Assert(insensitive.Update(@"c:\steam\STEAMAPPS\common\hades\Hades.exe", false) == 1, "Case must be ignored on Windows");
    var sensitive = new ActiveGameTracker(installedFolders, StringComparison.Ordinal);
    Assert(sensitive.Update(@"c:\steam\steamapps\common\hades\Hades.exe", false) is null, "Case must matter on Linux");
    var linux = new ActiveGameTracker(new List<(int, string)> { (5, "/home/u/.steam/steamapps/common/Game") }, StringComparison.Ordinal);
    Assert(linux.Update("/home/u/.steam/steamapps/common/Game/bin/game.x86_64", false) == 5, "Linux paths failed");
});

RunTest("OverlayHotkey parses Ctrl+Alt+O and function keys", () =>
{
    Assert(OverlayHotkey.TryParse("Ctrl+Alt+O", out var a) && a == (OverlayHotkey.Alt | OverlayHotkey.Ctrl, (uint)'O'), "Ctrl+Alt+O failed");
    Assert(OverlayHotkey.TryParse(" shift + ctrl + f9 ", out var b) && b == (OverlayHotkey.Ctrl | OverlayHotkey.Shift, 0x78u), "Shift+Ctrl+F9 failed");
    Assert(OverlayHotkey.TryParse("Ctrl+7", out var c) && c.Key == (uint)'7', "Digit failed");
});

RunTest("OverlayHotkey rejects an empty gesture and a gesture without modifiers", () =>
{
    foreach (var bad in new[] { "", "   ", "O", "Ctrl+", "Ctrl+Alt", "Ctrl+O+P", "Ctrl+Banana", "Hyper+O" })
        Assert(!OverlayHotkey.TryParse(bad, out _), $"'{bad}' must be rejected");
    Assert(!OverlayHotkey.TryParse(null, out _), "null must be rejected");
});

RunTest("PlatformServices exposes overlay adapters for Windows and Linux", () =>
{
    var windows = PlatformServices.For(OSPlatform.Windows);
    Assert(windows.Overlay.SupportsGlobalHotkeys && windows.Foreground.PathComparison == StringComparison.OrdinalIgnoreCase, "Windows overlay adapters failed");
    var linux = PlatformServices.For(OSPlatform.Linux);
    Assert(linux.Foreground.PathComparison == StringComparison.Ordinal, "Linux compares paths with case");
});

RunTest("Linux overlay interop reports no global hotkeys and no click-through", () =>
{
    var interop = new LinuxOverlayInterop();
    Assert(!interop.SupportsGlobalHotkeys && !interop.SetClickThrough(IntPtr.Zero, true) && !interop.TryRegisterHotkey(IntPtr.Zero, 1, "Ctrl+Alt+O", () => { }), "Linux must not claim support");
});

RunTest("XpropParser reads the active window id and the pid", () =>
{
    Assert(XpropParser.ParseWindowId("_NET_ACTIVE_WINDOW(WINDOW): window id # 0x4a00007") == "0x4a00007", "Window id failed");
    Assert(XpropParser.ParseWindowId("_NET_ACTIVE_WINDOW(WINDOW): window id # 0x0") is null && XpropParser.ParseWindowId("garbage") is null, "Empty window must give null");
    Assert(XpropParser.ParsePid("_NET_WM_PID(CARDINAL) = 4242") == 4242 && XpropParser.ParsePid("_NET_WM_PID:  not found.") is null, "Pid failed");
});

RunTest("XpropParser finds the game program of a Proton process in its command line", () =>
{
    var proton = new[] { "Z:\\home\\u\\.steam\\steamapps\\common\\Hades\\Hades.exe", "-flag" };
    Assert(XpropParser.GamePathFromCommandLine(proton) == "/home/u/.steam/steamapps/common/Hades/Hades.exe", "Proton path failed");
    Assert(XpropParser.GamePathFromCommandLine(new[] { "/usr/bin/firefox" }) is null, "A normal program has no game path");
});

RunTest("OverlayWindow opens with saved size and clamps an off-screen position", () => InTempDirectory(dir =>
{
    var settingsService = new SettingsService(dir, new LinuxSecretProtector(new FakeKeyring(), Path.Combine(dir, "secret.key")));
    settingsService.SaveSettingsAsync(new AppSettings
    {
        OverlayX = 9000,
        OverlayY = 9000,
        OverlayWidth = 410,
        OverlayHeight = 320,
        OverlayOpacity = 0.65
    }).GetAwaiter().GetResult();

    var viewModel = new MainViewModel(settingsService, new SteamService(), new LinuxSteamLocator(dir, dir), new FakeDesktop());
    var init = viewModel.InitializeAsync();
    while (!init.IsCompleted) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); }
    init.GetAwaiter().GetResult();
    var platform = new PlatformServices(
        new LinuxSecretProtector(new FakeKeyring(), Path.Combine(dir, "secret.key")),
        new LinuxSteamLocator(dir, dir),
        "test",
        new FakeOverlayInterop(),
        new FakeForegroundInspector());
    var overlay = new OverlayWindow(viewModel, platform);

    viewModel.IsOverlayVisible = true;
    Dispatcher.UIThread.RunJobs();

    Assert(overlay.IsVisible, "Overlay did not open");
    Assert(Math.Abs(overlay.Width - 410) < 1 && Math.Abs(overlay.Height - 320) < 1, $"Saved size not applied: {overlay.Width}x{overlay.Height}");
    Assert(overlay.Position.X < 1920 && overlay.Position.Y < 1080, $"Off-screen position was not clamped: {overlay.Position}");
    Assert(Math.Abs(overlay.Opacity - 0.65) < 0.01, $"Saved opacity not applied: {overlay.Opacity}");

    overlay.Shutdown();
}));

RunTest("OverlayWindow mode buttons switch the visible content", () => InTempDirectory(dir =>
{
    var settingsService = new SettingsService(dir, new LinuxSecretProtector(new FakeKeyring(), Path.Combine(dir, "secret.key")));
    var viewModel = new MainViewModel(settingsService, new SteamService(), new LinuxSteamLocator(dir, dir), new FakeDesktop());
    var platform = new PlatformServices(
        new LinuxSecretProtector(new FakeKeyring(), Path.Combine(dir, "secret.key")),
        new LinuxSteamLocator(dir, dir),
        "test",
        new FakeOverlayInterop(),
        new FakeForegroundInspector());
    var overlay = new OverlayWindow(viewModel, platform);
    viewModel.IsOverlayVisible = true;
    Dispatcher.UIThread.RunJobs();

    viewModel.SetOverlayModeCommand.Execute(MainViewModel.OverlayModeAnchored);
    Dispatcher.UIThread.RunJobs();
    Assert(viewModel.IsOverlayModeAnchored && !viewModel.IsOverlayModePending && !viewModel.IsOverlayModeGuide, "Anchored mode failed");

    viewModel.SetOverlayModeCommand.Execute(MainViewModel.OverlayModePending);
    Dispatcher.UIThread.RunJobs();
    Assert(viewModel.IsOverlayModePending && !viewModel.IsOverlayModeAnchored && !viewModel.IsOverlayModeGuide, "Pending mode failed");

    viewModel.SetOverlayModeCommand.Execute(MainViewModel.OverlayModeGuide);
    Dispatcher.UIThread.RunJobs();
    Assert(viewModel.IsOverlayModeGuide && !viewModel.IsOverlayModePending && !viewModel.IsOverlayModeAnchored, "Guide mode failed");

    overlay.Shutdown();
}));

RunTest("OverlayWindow opacity is applied and persisted", () => InTempDirectory(dir =>
{
    var settingsService = new SettingsService(dir, new LinuxSecretProtector(new FakeKeyring(), Path.Combine(dir, "secret.key")));
    var viewModel = new MainViewModel(settingsService, new SteamService(), new LinuxSteamLocator(dir, dir), new FakeDesktop());
    var init = viewModel.InitializeAsync();
    while (!init.IsCompleted) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); }
    init.GetAwaiter().GetResult();
    var platform = new PlatformServices(
        new LinuxSecretProtector(new FakeKeyring(), Path.Combine(dir, "secret.key")),
        new LinuxSteamLocator(dir, dir),
        "test",
        new FakeOverlayInterop(),
        new FakeForegroundInspector());
    var overlay = new OverlayWindow(viewModel, platform);
    viewModel.IsOverlayVisible = true;
    Dispatcher.UIThread.RunJobs();

    viewModel.OverlayOpacity = 0.55;
    Dispatcher.UIThread.RunJobs();
    Assert(Math.Abs(overlay.Opacity - 0.55) < 0.01, $"Opacity not bound: {overlay.Opacity}");

    // Wait briefly for fire-and-forget SaveSettingsAsync
    var deadline = DateTime.UtcNow.AddSeconds(2);
    double persisted = 0;
    while (DateTime.UtcNow < deadline)
    {
        Dispatcher.UIThread.RunJobs();
        persisted = new SettingsService(dir, new LinuxSecretProtector(new FakeKeyring(), Path.Combine(dir, "secret.key")))
            .LoadSettingsAsync().GetAwaiter().GetResult().OverlayOpacity;
        if (Math.Abs(persisted - 0.55) < 0.01)
            break;
        Thread.Sleep(25);
    }

    Assert(Math.Abs(persisted - 0.55) < 0.01, $"Opacity not persisted: {persisted}");
    overlay.Shutdown();
}));

RunTest("MainViewModel.OnActiveGameChanged selects the game only when FollowActiveGame is on", () => InTempDirectory(dir =>
{
    var settingsService = new SettingsService(dir, new LinuxSecretProtector(new FakeKeyring(), Path.Combine(dir, "secret.key")));
    var viewModel = new MainViewModel(settingsService, new SteamService(), new LinuxSteamLocator(dir, dir), new FakeDesktop());
    var g1 = new SteamGame { AppId = 10, Name = "Game One" };
    var g2 = new SteamGame { AppId = 20, Name = "Game Two" };
    viewModel.DisplayedGames.Add(g1);
    viewModel.DisplayedGames.Add(g2);

    viewModel.FollowActiveGame = false;
    viewModel.OnActiveGameChanged(10);
    Assert(viewModel.SelectedGame is null, "Selected game when FollowActiveGame is off");

    viewModel.FollowActiveGame = true;
    viewModel.OnActiveGameChanged(10);
    Assert(viewModel.SelectedGame?.AppId == 10, "Did not select first active game");

    viewModel.OnActiveGameChanged(20);
    Assert(viewModel.SelectedGame?.AppId == 20, "Did not switch to second active game");
}));

RunTest("OverlayWindow icon-only controls have AutomationProperties.Name", () => InTempDirectory(dir =>
{
    var settingsService = new SettingsService(dir, new LinuxSecretProtector(new FakeKeyring(), Path.Combine(dir, "secret.key")));
    var viewModel = new MainViewModel(settingsService, new SteamService(), new LinuxSteamLocator(dir, dir), new FakeDesktop());
    var platform = new PlatformServices(
        new LinuxSecretProtector(new FakeKeyring(), Path.Combine(dir, "secret.key")),
        new LinuxSteamLocator(dir, dir),
        "test",
        new FakeOverlayInterop(),
        new FakeForegroundInspector());
    var overlay = new OverlayWindow(viewModel, platform);
    viewModel.IsOverlayVisible = true;
    Dispatcher.UIThread.RunJobs();

    var buttons = overlay.GetVisualDescendants().OfType<Button>().Where(b => b.TemplatedParent is null).ToList();
    Assert(buttons.Count > 0, "Overlay has no buttons");
    foreach (var button in buttons)
    {
        var name = ControlAutomationPeer.CreatePeerForElement(button).GetName();
        Assert(!string.IsNullOrWhiteSpace(name), $"Button without AutomationProperties.Name: {button.Name ?? button.GetType().Name}");
    }

    var slider = overlay.GetVisualDescendants().OfType<Slider>().First();
    Assert(!string.IsNullOrWhiteSpace(ControlAutomationPeer.CreatePeerForElement(slider).GetName()), "Slider without AutomationProperties.Name");

    overlay.Shutdown();
}));

RunTest("OverlayWindow shows a notice and blocks click-through when a hotkey is taken", () => InTempDirectory(dir =>
{
    var settingsService = new SettingsService(dir, new LinuxSecretProtector(new FakeKeyring(), Path.Combine(dir, "secret.key")));
    var viewModel = new MainViewModel(settingsService, new SteamService(), new LinuxSteamLocator(dir, dir), new FakeDesktop());
    var interop = new FakeOverlayInterop { RejectHotkey = "Ctrl+Alt+P" };
    var platform = new PlatformServices(
        new LinuxSecretProtector(new FakeKeyring(), Path.Combine(dir, "secret.key")),
        new LinuxSteamLocator(dir, dir),
        "test",
        interop,
        new FakeForegroundInspector());
    var overlay = new OverlayWindow(viewModel, platform);

    // By default global hotkeys are opt-in (off), so nothing is registered at startup.
    Assert(interop.Registered.Count == 0 && !viewModel.HasOverlayNotice, "Hotkeys must not be registered while opt-in is off");

    viewModel.EnableOverlayHotkeys = true;
    Assert(viewModel.HasOverlayNotice && viewModel.OverlayNotice!.Contains("Ctrl+Alt+P"), $"Expected notice for taken hotkey, got: {viewModel.OverlayNotice}");
    viewModel.IsOverlayClickThrough = true;
    Assert(!viewModel.IsOverlayClickThrough, "Click-through must stay off when its shortcut is unavailable");

    overlay.Shutdown();
}));

RunTest("Checklists persist per game and achievement and keep Done flags", () => InTempDirectory(dir =>
{
    var service = new SettingsService(dir);
    var list = new CollectibleChecklist
    {
        AppId = 1145360,
        AchievementApiName = "ALL_JOURNALS",
        GeneratedAt = new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.Zero),
        SteamCounter = 1,
        SteamCounterTarget = 2,
        Items =
        [
            new ChecklistItem { Name = "Diario 1", Hint = "En la entrada", SourceUrl = "https://steamcommunity.com/sharedfiles/filedetails/?id=1", Done = true },
            new ChecklistItem { Name = "Diario 2", Hint = "En el sótano", SourceUrl = "https://steamcommunity.com/sharedfiles/filedetails/?id=1", Done = false }
        ]
    };

    Assert(list.DoneCount == 1, $"Expected DoneCount 1, got {list.DoneCount}");
    service.SaveChecklistAsync(list).GetAwaiter().GetResult();

    var loaded = new SettingsService(dir).LoadChecklistsAsync().GetAwaiter().GetResult();
    var key = SettingsService.BuildCacheKey(1145360, "ALL_JOURNALS");
    Assert(loaded.TryGetValue(key, out var saved), "Checklist was not persisted");
    Assert(saved.Items.Count == 2 && saved.Items[0].Done && !saved.Items[1].Done && saved.DoneCount == 1, "Checklist items or Done flags were lost");
    Assert(saved.SteamCounter == 1 && saved.SteamCounterTarget == 2, "Steam counter fields were lost");
}));

RunTest("ChecklistParser reads plain JSON", () =>
{
    var allowed = new[] { "https://steamcommunity.com/sharedfiles/filedetails/?id=100" };
    var json = """{"items":[{"name":"Diario 1","hint":"Cerca de la puerta","sourceUrl":"https://steamcommunity.com/sharedfiles/filedetails/?id=100"}]}""";
    var items = ChecklistParser.Parse(json, allowed);
    Assert(items is { Count: 1 } && items[0].Name == "Diario 1" && items[0].Hint == "Cerca de la puerta" && items[0].SourceUrl == allowed[0], "Plain JSON parse failed");
});

RunTest("ChecklistParser reads JSON inside a code fence", () =>
{
    var allowed = new[] { "https://example.com/guide" };
    var fenced = "Aquí tienes:\n```json\n{\"items\":[{\"name\":\"Reliquia A\",\"hint\":\"Nivel 2\",\"sourceUrl\":\"https://example.com/guide\"}]}\n```\n";
    var items = ChecklistParser.Parse(fenced, allowed);
    Assert(items is { Count: 1 } && items[0].Name == "Reliquia A", "Fenced JSON parse failed");
});

RunTest("ChecklistParser returns null for malformed or empty JSON", () =>
{
    var allowed = new[] { "https://example.com/guide" };
    Assert(ChecklistParser.Parse("not json at all", allowed) is null, "Malformed JSON must return null");
    Assert(ChecklistParser.Parse("{\"items\":[]}", allowed) is null, "Empty items must return null");
    Assert(ChecklistParser.Parse("", allowed) is null, "Empty string must return null");
});

RunTest("ChecklistParser drops items whose source is not in the guide", () =>
{
    var allowed = new[] { "https://example.com/good" };
    var json = """
    {"items":[
      {"name":"Bueno","hint":"Aquí","sourceUrl":"https://example.com/good"},
      {"name":"Inventado","hint":"Allá","sourceUrl":"https://evil.example/fake"}
    ]}
    """;
    var items = ChecklistParser.Parse(json, allowed);
    Assert(items is { Count: 1 } && items[0].Name == "Bueno", "Invented source was not dropped");

    var onlyBad = """{"items":[{"name":"Inventado","hint":"Allá","sourceUrl":"https://evil.example/fake"}]}""";
    Assert(ChecklistParser.Parse(onlyBad, allowed) is null, "All-invalid items must return null");
});

RunTest("ChecklistGenerator returns null and does not call the AI when the guide has no sources", () =>
{
    var calls = 0;
    var generator = new ChecklistGenerator((_, _, _) => { calls++; return Task.FromResult<string?>("{}"); });
    var achievement = new AchievementItem { ApiName = "ALL_20", DisplayName = "Find all 20 journals" };
    var guide = new AchievementGuide { AchievementApiName = "ALL_20", SummaryText = "Some text", Sources = [] };
    var result = generator.GenerateAsync(42, achievement, guide, new AppSettings()).GetAwaiter().GetResult();
    Assert(result is null && calls == 0, "Generator must not call AI without sources");
});

RunTest("ChecklistGenerator retries once on a malformed response", () =>
{
    var calls = 0;
    var sourceUrl = "https://steamcommunity.com/sharedfiles/filedetails/?id=999";
    var generator = new ChecklistGenerator((_, _, _) =>
    {
        calls++;
        return Task.FromResult<string?>(calls == 1
            ? "Lo siento, no es JSON"
            : $$"""{"items":[{"name":"Diario 1","hint":"Bosque","sourceUrl":"{{sourceUrl}}"}]}""");
    });
    var achievement = new AchievementItem { ApiName = "ALL_20", DisplayName = "Find all 20 journals", ProgressCurrent = 7, ProgressMax = 20 };
    var guide = new AchievementGuide
    {
        AchievementApiName = "ALL_20",
        SummaryText = "Diario 1 está en el bosque.",
        Sources = [new GuideSourceLink { Title = "Guía", Url = sourceUrl, SourceName = "Steam" }]
    };

    var result = generator.GenerateAsync(42, achievement, guide, new AppSettings()).GetAwaiter().GetResult();
    Assert(calls == 2, $"Expected 2 calls (1 retry), got {calls}");
    Assert(result is { AppId: 42, Items.Count: 1, SteamCounter: 7, SteamCounterTarget: 20 }, "Retry result mismatch");
});

RunTest("LooksCollectible detects collectible achievements and ignores simple ones", () =>
{
    Assert(ChecklistGenerator.LooksCollectible(new AchievementItem { DisplayName = "Archivist", Description = "Find all 20 journals" }), "English journals not detected");
    Assert(ChecklistGenerator.LooksCollectible(new AchievementItem { DisplayName = "Coleccionista", Description = "Encuentra todos los diarios" }), "Spanish collectibles not detected");
    Assert(ChecklistGenerator.LooksCollectible(new AchievementItem { DisplayName = "Hunter", ProgressCurrent = 3, ProgressMax = 10 }), "Progress counter not detected");
    Assert(!ChecklistGenerator.LooksCollectible(new AchievementItem { DisplayName = "First Blood", Description = "Defeat the first boss" }), "Simple boss achievement flagged as collectible");
});

RunTest("Checklist toggle updates DoneCount and persists", () => InTempDirectory(dir =>
{
    var settingsService = new SettingsService(dir, new LinuxSecretProtector(new FakeKeyring(), Path.Combine(dir, "secret.key")));
    var sourceUrl = "https://steamcommunity.com/sharedfiles/filedetails/?id=55";
    var generator = new ChecklistGenerator((_, _, _) =>
        Task.FromResult<string?>($$"""{"items":[{"name":"Diario 1","hint":"Entrada","sourceUrl":"{{sourceUrl}}"},{"name":"Diario 2","hint":"Sótano","sourceUrl":"{{sourceUrl}}"}]}"""));
    var viewModel = new MainViewModel(settingsService, new SteamService(), new LinuxSteamLocator(dir, dir), new FakeDesktop(), checklistGenerator: generator);
    viewModel.AiProvider = AiGuideSummarizer.ProviderOpenAiCompatible;

    var game = new SteamGame { AppId = 77, Name = "Test Game" };
    var achievement = new AchievementItem
    {
        ApiName = "ALL_DIARIES",
        DisplayName = "Find all 2 journals",
        Guide = new AchievementGuide
        {
            AchievementApiName = "ALL_DIARIES",
            SummaryText = "Diario 1 entrada, Diario 2 sótano.",
            Sources = [new GuideSourceLink { Title = "Guía", Url = sourceUrl, SourceName = "Steam" }]
        }
    };
    viewModel.DisplayedGames.Add(game);
    viewModel.SelectedGame = game;
    viewModel.SelectedAchievement = achievement;
    Assert(viewModel.CanGenerateChecklist, "CanGenerateChecklist should be true");

    viewModel.GenerateChecklistCommand.Execute(null);
    var genDeadline = DateTime.UtcNow.AddSeconds(2);
    while (DateTime.UtcNow < genDeadline && (viewModel.IsGeneratingChecklist || viewModel.CurrentChecklist is null))
    {
        Dispatcher.UIThread.RunJobs();
        Thread.Sleep(10);
    }

    Assert(viewModel.CurrentChecklist is { Items.Count: 2 } && viewModel.ChecklistProgressText == "0/2", $"Expected 0/2, got {viewModel.ChecklistProgressText}");

    viewModel.ToggleChecklistItemCommand.Execute(viewModel.CurrentChecklist!.Items[0]);
    Assert(viewModel.CurrentChecklist.DoneCount == 1 && viewModel.ChecklistProgressText == "1/2", $"Expected 1/2, got {viewModel.ChecklistProgressText}");

    var deadline = DateTime.UtcNow.AddSeconds(2);
    CollectibleChecklist? persisted = null;
    while (DateTime.UtcNow < deadline)
    {
        var all = new SettingsService(dir, new LinuxSecretProtector(new FakeKeyring(), Path.Combine(dir, "secret.key")))
            .LoadChecklistsAsync().GetAwaiter().GetResult();
        if (all.TryGetValue(SettingsService.BuildCacheKey(77, "ALL_DIARIES"), out persisted) && persisted.DoneCount == 1)
            break;
        Thread.Sleep(25);
    }
    Assert(persisted is { DoneCount: 1 }, "Checklist Done state did not persist");
}));

RunTest("Checklist shows full when the achievement is unlocked", () => InTempDirectory(dir =>
{
    var settingsService = new SettingsService(dir, new LinuxSecretProtector(new FakeKeyring(), Path.Combine(dir, "secret.key")));
    settingsService.SaveChecklistAsync(new CollectibleChecklist
    {
        AppId = 88,
        AchievementApiName = "ALL_KEYS",
        Items =
        [
            new ChecklistItem { Name = "Llave 1", Hint = "A", SourceUrl = "https://example.com/g", Done = true },
            new ChecklistItem { Name = "Llave 2", Hint = "B", SourceUrl = "https://example.com/g", Done = false }
        ]
    }).GetAwaiter().GetResult();

    var viewModel = new MainViewModel(settingsService, new SteamService(), new LinuxSteamLocator(dir, dir), new FakeDesktop());
    var init = viewModel.InitializeAsync();
    while (!init.IsCompleted) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); }
    init.GetAwaiter().GetResult();

    var game = new SteamGame { AppId = 88, Name = "Keys Game" };
    viewModel.DisplayedGames.Add(game);
    viewModel.SelectedGame = game;
    viewModel.SelectedAchievement = new AchievementItem { ApiName = "ALL_KEYS", DisplayName = "All keys", IsUnlocked = true };

    Assert(viewModel.CurrentChecklist is { DoneCount: 2 } && viewModel.ChecklistProgressText == "2/2", $"Unlocked checklist must show 2/2, got {viewModel.ChecklistProgressText}");
}));

RunTest("Generate button is hidden without sources", () => InTempDirectory(dir =>
{
    var settingsService = new SettingsService(dir, new LinuxSecretProtector(new FakeKeyring(), Path.Combine(dir, "secret.key")));
    var viewModel = new MainViewModel(settingsService, new SteamService(), new LinuxSteamLocator(dir, dir), new FakeDesktop());
    var game = new SteamGame { AppId = 99, Name = "No Source Game" };
    viewModel.DisplayedGames.Add(game);
    viewModel.SelectedGame = game;
    viewModel.SelectedAchievement = new AchievementItem
    {
        ApiName = "ALL_20",
        DisplayName = "Find all 20 journals",
        Guide = new AchievementGuide { AchievementApiName = "ALL_20", SummaryText = "Sin fuentes", Sources = [] }
    };

    Assert(!viewModel.CanGenerateChecklist, "CanGenerateChecklist must be false without sources");
}));

RunTest("Steam hint appears only when a counter exists", () => InTempDirectory(dir =>
{
    var settingsService = new SettingsService(dir, new LinuxSecretProtector(new FakeKeyring(), Path.Combine(dir, "secret.key")));
    var viewModel = new MainViewModel(settingsService, new SteamService(), new LinuxSteamLocator(dir, dir), new FakeDesktop());
    var game = new SteamGame { AppId = 101, Name = "Counter Game" };
    viewModel.DisplayedGames.Add(game);
    viewModel.SelectedGame = game;

    viewModel.SelectedAchievement = new AchievementItem { ApiName = "NO_COUNTER", DisplayName = "Find all 5 relics" };
    Assert(viewModel.ChecklistSteamHint is null, "Steam hint must be null without counter");

    viewModel.SelectedAchievement = new AchievementItem { ApiName = "WITH_COUNTER", DisplayName = "Find all 20 journals", ProgressCurrent = 7, ProgressMax = 20 };
    Assert(viewModel.ChecklistSteamHint == "Steam indica 7/20", $"Expected 'Steam indica 7/20', got '{viewModel.ChecklistSteamHint}'");
}));

RunTest("OverlayLayout clamps partially off-screen windows so the top bar stays reachable", () =>
{
    var screens = new[] { (0, 0, 1920, 1080) };
    var topOff = OverlayLayout.Clamp(100, -350, 340, 420, screens);
    Assert(topOff.Y >= 0 && topOff.Y + topOff.Height <= 1080, $"Top bar stayed off-screen: {topOff}");
    var rightOff = OverlayLayout.Clamp(1800, 100, 340, 420, screens);
    Assert(rightOff.X >= 0 && rightOff.X + rightOff.Width <= 1920, $"Right side stayed off-screen: {rightOff}");
});

RunTest("XpropParser.IsWineOrProtonExecutable distinguishes Wine/Proton from regular Linux apps", () =>
{
    Assert(XpropParser.IsWineOrProtonExecutable("/usr/bin/wine64-preloader"), "wine64 not detected");
    Assert(XpropParser.IsWineOrProtonExecutable("/home/u/.steam/steamapps/common/Proton 9.0/files/bin/wine64"), "Proton wine not detected");
    Assert(!XpropParser.IsWineOrProtonExecutable("/usr/bin/code"), "VS Code falsely flagged as Wine");
    Assert(!XpropParser.IsWineOrProtonExecutable(null), "null falsely flagged as Wine");
});

RunTest("GenerateChecklistAsync cancels and does not corrupt state when switching games mid-request", () => InTempDirectory(dir =>
{
    var settingsService = new SettingsService(dir, new LinuxSecretProtector(new FakeKeyring(), Path.Combine(dir, "secret.key")));
    var tcs = new TaskCompletionSource<string?>();
    var sourceUrl = "https://steamcommunity.com/sharedfiles/filedetails/?id=777";
    var generator = new ChecklistGenerator((_, _, ct) =>
    {
        ct.Register(() => tcs.TrySetCanceled(ct));
        return tcs.Task;
    });
    var viewModel = new MainViewModel(settingsService, new SteamService(), new LinuxSteamLocator(dir, dir), new FakeDesktop(), checklistGenerator: generator);
    viewModel.AiProvider = AiGuideSummarizer.ProviderOpenAiCompatible;

    var game1 = new SteamGame { AppId = 111, Name = "Game 1" };
    var game2 = new SteamGame { AppId = 222, Name = "Game 2" };
    var ach1 = new AchievementItem
    {
        ApiName = "G1_ALL",
        DisplayName = "Find all 5 journals",
        Guide = new AchievementGuide
        {
            AchievementApiName = "G1_ALL",
            SummaryText = "Journal 1",
            Sources = [new GuideSourceLink { Title = "G", Url = sourceUrl, SourceName = "Steam" }]
        }
    };
    viewModel.DisplayedGames.Add(game1);
    viewModel.DisplayedGames.Add(game2);
    viewModel.SelectedGame = game1;
    viewModel.SelectedAchievement = ach1;

    viewModel.GenerateChecklistCommand.Execute(null);
    // Switch game before AI responds
    viewModel.SelectedGame = game2;
    tcs.TrySetResult($$"""{"items":[{"name":"J1","hint":"H1","sourceUrl":"{{sourceUrl}}"}]}""");
    Dispatcher.UIThread.RunJobs();
    Thread.Sleep(50);
    Dispatcher.UIThread.RunJobs();

    Assert(viewModel.CurrentChecklist is null, "Stale checklist leaked onto Game 2");
    var saved = new SettingsService(dir, new LinuxSecretProtector(new FakeKeyring(), Path.Combine(dir, "secret.key")))
        .LoadChecklistsAsync().GetAwaiter().GetResult();
    Assert(!saved.ContainsKey(SettingsService.BuildCacheKey(222, "G1_ALL")), "Checklist saved under wrong game AppId");
}));

RunTest("ClearAllDataAsync clears checklists from memory", () => InTempDirectory(dir =>
{
    var settingsService = new SettingsService(dir, new LinuxSecretProtector(new FakeKeyring(), Path.Combine(dir, "secret.key")));
    settingsService.SaveChecklistAsync(new CollectibleChecklist
    {
        AppId = 500,
        AchievementApiName = "ALL_5",
        Items = [new ChecklistItem { Name = "Item 1", Hint = "Here", SourceUrl = "https://example.com/g" }]
    }).GetAwaiter().GetResult();

    var viewModel = new MainViewModel(settingsService, new SteamService(), new LinuxSteamLocator(dir, dir), new FakeDesktop());
    var init = viewModel.InitializeAsync();
    while (!init.IsCompleted) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); }
    init.GetAwaiter().GetResult();

    var game = new SteamGame { AppId = 500, Name = "Five" };
    var ach = new AchievementItem { ApiName = "ALL_5", DisplayName = "All 5" };
    viewModel.DisplayedGames.Add(game);
    viewModel.SelectedGame = game;
    viewModel.SelectedAchievement = ach;
    Assert(viewModel.HasChecklist, "Checklist should be loaded before clear");

    viewModel.ClearAllDataCommand.Execute(null);
    var deadline = DateTime.UtcNow.AddSeconds(2);
    while (DateTime.UtcNow < deadline && viewModel.HasChecklist)
    {
        Dispatcher.UIThread.RunJobs();
        Thread.Sleep(10);
    }

    viewModel.DisplayedGames.Add(game);
    viewModel.SelectedGame = game;
    viewModel.SelectedAchievement = ach;
    Assert(!viewModel.HasChecklist, "Checklist survived ClearAllDataAsync in memory");
}));

RunTest("OverlayWindow shows both hotkey failures, clears notice on success, and renders checklist disclaimer and source", () => InTempDirectory(dir =>
{
    var settingsService = new SettingsService(dir, new LinuxSecretProtector(new FakeKeyring(), Path.Combine(dir, "secret.key")));
    settingsService.SaveSettingsAsync(new AppSettings { EnableOverlayHotkeys = true }).GetAwaiter().GetResult();
    var interop = new FakeOverlayInterop { RejectAllHotkeys = true };
    var viewModel = new MainViewModel(settingsService, new SteamService(), new LinuxSteamLocator(dir, dir), new FakeDesktop());
    var platform = new PlatformServices(
        new LinuxSecretProtector(new FakeKeyring(), Path.Combine(dir, "secret.key")),
        new LinuxSteamLocator(dir, dir),
        "test",
        interop,
        new FakeForegroundInspector());
    var overlay = new OverlayWindow(viewModel, platform);

    viewModel.EnableOverlayHotkeys = true;
    Assert(viewModel.HasOverlayNotice && viewModel.OverlayNotice!.Contains("Ctrl+Alt+O") && viewModel.OverlayNotice.Contains("Ctrl+Alt+P"),
        $"Expected both hotkeys in notice, got: {viewModel.OverlayNotice}");

    interop.RejectAllHotkeys = false;
    var init = viewModel.InitializeAsync();
    while (!init.IsCompleted) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); }
    init.GetAwaiter().GetResult();
    Dispatcher.UIThread.RunJobs();
    Assert(!viewModel.HasOverlayNotice, $"Notice was not cleared after successful registration: {viewModel.OverlayNotice}");

    overlay.Shutdown();
}));

RunTest("Borderless hint pop-up shows on overlay open and respects OK vs Don't remind me", () => InTempDirectory(dir =>
{
    var settingsService = new SettingsService(dir, new LinuxSecretProtector(new FakeKeyring(), Path.Combine(dir, "secret.key")));
    var viewModel = new MainViewModel(settingsService, new SteamService(), new LinuxSteamLocator(dir, dir), new FakeDesktop());
    var init = viewModel.InitializeAsync();
    while (!init.IsCompleted) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); }
    init.GetAwaiter().GetResult();

    viewModel.IsOverlayVisible = true;
    Assert(viewModel.IsBorderlessHintOpen, "Borderless hint pop-up should open on first show");

    viewModel.DismissBorderlessHintCommand.Execute(null);
    Assert(!viewModel.IsBorderlessHintOpen && viewModel.ShowBorderlessOverlayHint, "OK should dismiss pop-up but keep reminder enabled");

    viewModel.IsOverlayVisible = false;
    viewModel.IsOverlayVisible = true;
    Assert(viewModel.IsBorderlessHintOpen, "Pop-up should appear again after OK");

    viewModel.NeverShowBorderlessHintCommand.Execute(null);
    Assert(!viewModel.IsBorderlessHintOpen && !viewModel.ShowBorderlessOverlayHint, "Don't remind me should disable reminder");

    viewModel.IsOverlayVisible = false;
    viewModel.IsOverlayVisible = true;
    Assert(!viewModel.IsBorderlessHintOpen, "Pop-up must not reappear after Don't remind me");
}));

RunTest("Overlay eye toggles opacity bar, lock disables resize, fold collapses and unfolds keeping saved height", () => InTempDirectory(dir =>
{
    var settingsService = new SettingsService(dir, new LinuxSecretProtector(new FakeKeyring(), Path.Combine(dir, "secret.key")));
    var viewModel = new MainViewModel(settingsService, new SteamService(), new LinuxSteamLocator(dir, dir), new FakeDesktop());
    var platform = new PlatformServices(
        new LinuxSecretProtector(new FakeKeyring(), Path.Combine(dir, "secret.key")),
        new LinuxSteamLocator(dir, dir),
        "test",
        new FakeOverlayInterop(),
        new FakeForegroundInspector());
    var overlay = new OverlayWindow(viewModel, platform);
    viewModel.IsOverlayVisible = true;
    Dispatcher.UIThread.RunJobs();

    Assert(!viewModel.IsOverlayOpacityOpen, "Opacity bar should start collapsed");
    viewModel.ToggleOverlayOpacityCommand.Execute(null);
    Assert(viewModel.IsOverlayOpacityOpen, "Eye button should open opacity bar");

    viewModel.ToggleOverlayLockCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    Assert(viewModel.IsOverlayLocked && !overlay.CanResize, "Lock must disable resizing");

    viewModel.ToggleOverlayLockCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    Assert(!viewModel.IsOverlayLocked && overlay.CanResize, "Unlock must re-enable resizing");

    var expandedHeight = overlay.Height;
    viewModel.ToggleOverlayFoldCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    Assert(viewModel.IsOverlayFolded && Math.Abs(overlay.Height - OverlayLayout.FoldedHeight) < 1 && !overlay.CanResize, $"Folded height mismatch: {overlay.Height}");

    viewModel.ToggleOverlayFoldCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    Assert(!viewModel.IsOverlayFolded && Math.Abs(overlay.Height - expandedHeight) < 1, $"Unfolded height not restored: {overlay.Height} vs {expandedHeight}");

    overlay.Shutdown();
}));

RunTest("ResetOverlayLayoutCommand and ClearAllDataAsync restore overlay defaults", () => InTempDirectory(dir =>
{
    var settingsService = new SettingsService(dir, new LinuxSecretProtector(new FakeKeyring(), Path.Combine(dir, "secret.key")));
    var viewModel = new MainViewModel(settingsService, new SteamService(), new LinuxSteamLocator(dir, dir), new FakeDesktop());
    var init = viewModel.InitializeAsync();
    while (!init.IsCompleted) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); }
    init.GetAwaiter().GetResult();

    viewModel.SaveOverlayGeometry(50, 60, 500, 600);
    viewModel.OverlayOpacity = 0.4;
    viewModel.IsOverlayLocked = true;
    viewModel.IsOverlayFolded = true;
    viewModel.ShowBorderlessOverlayHint = false;
    viewModel.SeparateChecklistOverlay = true;

    viewModel.ResetOverlayLayoutCommand.Execute(null);
    Assert(viewModel.OverlayGeometry is (null, null, OverlayLayout.DefaultWidth, OverlayLayout.DefaultHeight), "ResetOverlayLayout did not restore geometry");
    Assert(!viewModel.IsOverlayLocked && !viewModel.IsOverlayFolded && Math.Abs(viewModel.OverlayOpacity - AppSettings.DefaultOverlayOpacity) < 0.01, "ResetOverlayLayout did not restore state");

    viewModel.ClearAllDataCommand.Execute(null);
    var deadline = DateTime.UtcNow.AddSeconds(2);
    while (DateTime.UtcNow < deadline && !viewModel.ShowBorderlessOverlayHint)
    {
        Dispatcher.UIThread.RunJobs();
        Thread.Sleep(10);
    }
    Assert(viewModel.ShowBorderlessOverlayHint && !viewModel.SeparateChecklistOverlay, "ClearAllDataAsync did not reset overlay preferences");
}));

RunTest("SeparateChecklistOverlay opens ChecklistOverlayWindow and hides embedded checklist", () => InTempDirectory(dir =>
{
    var settingsService = new SettingsService(dir, new LinuxSecretProtector(new FakeKeyring(), Path.Combine(dir, "secret.key")));
    settingsService.SaveChecklistAsync(new CollectibleChecklist
    {
        AppId = 321,
        AchievementApiName = "ALL_LOGS",
        Items = [new ChecklistItem { Name = "Log 1", Hint = "Room 1", SourceUrl = "https://example.com/g" }]
    }).GetAwaiter().GetResult();

    var viewModel = new MainViewModel(settingsService, new SteamService(), new LinuxSteamLocator(dir, dir), new FakeDesktop());
    var init = viewModel.InitializeAsync();
    while (!init.IsCompleted) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); }
    init.GetAwaiter().GetResult();

    var game = new SteamGame { AppId = 321, Name = "SciFi" };
    viewModel.DisplayedGames.Add(game);
    viewModel.SelectedGame = game;
    viewModel.SelectedAchievement = new AchievementItem { ApiName = "ALL_LOGS", DisplayName = "All Logs" };

    var platform = new PlatformServices(
        new LinuxSecretProtector(new FakeKeyring(), Path.Combine(dir, "secret.key")),
        new LinuxSteamLocator(dir, dir),
        "test",
        new FakeOverlayInterop(),
        new FakeForegroundInspector());
    var overlay = new OverlayWindow(viewModel, platform);
    var checklistOverlay = new ChecklistOverlayWindow(viewModel, platform);

    viewModel.IsOverlayVisible = true;
    Dispatcher.UIThread.RunJobs();
    Assert(viewModel.ShowEmbeddedChecklistInOverlay && !checklistOverlay.IsVisible, "Checklist should start embedded");

    viewModel.ToggleSeparateChecklistOverlayCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    Assert(!viewModel.ShowEmbeddedChecklistInOverlay && checklistOverlay.IsVisible, "Separate checklist overlay did not open");

    viewModel.ToggleChecklistOverlayFoldCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    Assert(Math.Abs(checklistOverlay.Height - OverlayLayout.FoldedHeight) < 1, "Checklist overlay did not fold");

    viewModel.ToggleSeparateChecklistOverlayCommand.Execute(null);
    Dispatcher.UIThread.RunJobs();
    Assert(viewModel.ShowEmbeddedChecklistInOverlay && !checklistOverlay.IsVisible, "Reattaching checklist did not close separate overlay");

    checklistOverlay.Shutdown();
    overlay.Shutdown();
}));

RunTest("ActiveGameTracker.UpdateFromRunningGames selects single running game and disambiguates multiple by window title", () =>
{
    var tracker = new ActiveGameTracker([], StringComparison.OrdinalIgnoreCase);

    // Single running game is selected directly without needing a title match
    Assert(tracker.UpdateFromRunningGames([(268500, "XCOM 2")], "Unrelated Title", false) == 268500, "Single running game not selected");

    // Two running games: foreground window title picks the active one (longest/exact match wins)
    var two = new List<(int, string)> { (1145360, "Hades"), (1145350, "Hades II") };
    Assert(tracker.UpdateFromRunningGames(two, "Hades II™ - DirectX 12", false) == 1145350, "Hades II not matched over Hades");
    Assert(tracker.UpdateFromRunningGames(two, "Hades", false) == 1145360, "Exact Hades title not matched");

    // Browser or own window keeps the last active game
    Assert(tracker.UpdateFromRunningGames(two, "Google Chrome", false) == 1145360, "Browser changed active game");
    Assert(tracker.UpdateFromRunningGames(two, "Hades II", true) == 1145360, "Own window changed active game");
});

RunTest("OverlayWindow never calls SetClickThrough while click-through stays off", () => InTempDirectory(dir =>
{
    var settingsService = new SettingsService(dir, new LinuxSecretProtector(new FakeKeyring(), Path.Combine(dir, "secret.key")));
    var viewModel = new MainViewModel(settingsService, new SteamService(), new LinuxSteamLocator(dir, dir), new FakeDesktop());
    var interop = new FakeOverlayInterop();
    var platform = new PlatformServices(
        new LinuxSecretProtector(new FakeKeyring(), Path.Combine(dir, "secret.key")),
        new LinuxSteamLocator(dir, dir),
        "test",
        interop,
        new FakeForegroundInspector());
    var overlay = new OverlayWindow(viewModel, platform);

    viewModel.IsOverlayVisible = true;
    Dispatcher.UIThread.RunJobs();
    Assert(interop.SetClickThroughCalls == 0, $"SetClickThrough should not be called when off, got {interop.SetClickThroughCalls}");

    viewModel.EnableOverlayHotkeys = true;
    viewModel.IsOverlayClickThrough = true;
    Dispatcher.UIThread.RunJobs();
    Assert(interop.SetClickThroughCalls == 1 && interop.LastClickThrough, "SetClickThrough(true) not called");

    viewModel.IsOverlayClickThrough = false;
    Dispatcher.UIThread.RunJobs();
    Assert(interop.SetClickThroughCalls == 2 && !interop.LastClickThrough, "SetClickThrough(false) not called");

    overlay.Shutdown();
}));

RunTest("StructuredChecklistExtractor extracts all 72 collectibles across sections with direct section links and no AI", () =>
{
    var sections = new List<ChecklistSourceSection>();
    for (int zone = 1; zone <= 3; zone++)
    {
        var sb = new System.Text.StringBuilder();
        for (int n = 1; n <= 24; n++)
        {
            var idx = (zone - 1) * 24 + n;
            sb.AppendLine($"#{idx} - Trinador {idx}: En la sala {n} de la zona {zone}");
        }

        sections.Add(new ChecklistSourceSection(
            "Atomic Heart - Todos los 72 trinadores",
            $"Zona {zone}",
            $"https://steamcommunity.com/sharedfiles/filedetails/?id=12345#sec{zone}",
            sb.ToString()));
    }

    var aiCalls = 0;
    var generator = new ChecklistGenerator((_, _, _) => { aiCalls++; return Task.FromResult<string?>("{}"); });
    var ach = new AchievementItem { ApiName = "BURNING_EARS", DisplayName = "Oídos ardientes", Description = "Encuentra todos los trinadores", ProgressCurrent = 12, ProgressMax = 72 };
    var refs = new List<GuideSourceLink>
    {
        new() { Title = "Guía completa de 72 trinadores", Url = "https://steamcommunity.com/sharedfiles/filedetails/?id=12345", SourceName = "Steam" },
        new() { Title = "Mapa interactivo", Url = "https://mapgenie.io/atomic-heart", SourceName = "MapGenie" }
    };

    // Works even with AI turned off!
    var result = generator.GenerateFromBundleAsync(668580, ach, new ChecklistSourceBundle(sections, refs), new AppSettings { AiProvider = AiGuideSummarizer.ProviderNone }).GetAwaiter().GetResult();
    Assert(aiCalls == 0, "Structured 72-item guide should not need AI calls");
    Assert(result is { Items.Count: 72, UsedAi: false, ReferenceLinks.Count: 2 }, $"Expected 72 items & 2 refs, got {result?.Items.Count} / {result?.ReferenceLinks.Count}");
    Assert(result!.Items[0].Area == "Zona 1" && result.Items[0].SourceUrl.EndsWith("#sec1"), $"First item mismatch: {result.Items[0].Area} | {result.Items[0].SourceUrl}");
    Assert(result.Items[71].Area == "Zona 3" && result.Items[71].SourceUrl.EndsWith("#sec3"), $"Last item mismatch: {result.Items[71].Area} | {result.Items[71].SourceUrl}");
});

RunTest("ChecklistParser recovers complete items when an AI JSON response is truncated mid-array", () =>
{
    var url = "https://example.com/guide";
    var truncated = """{"items":[{"name":"Diario 1","area":"Inicio","hint":"Mesa","sourceUrl":"https://example.com/guide"},{"name":"Diario 2","area":"Torre","hint":"Piso 2","sourceUrl":"https://example.com/guide"},{"name":"Diario 3","hint":"Cortado a mitad...""";
    var items = ChecklistParser.Parse(truncated, [url]);
    Assert(items is { Count: 2 } && items[0].Area == "Inicio" && items[1].Name == "Diario 2", $"Truncated recovery failed: {items?.Count}");
});

RunTest("ChecklistGenerator.ExtractSubjectKeywords extracts collectible subjects from descriptions", () =>
{
    var es = ChecklistGenerator.ExtractSubjectKeywords(new AchievementItem { DisplayName = "Oídos ardientes", Description = "Encuentra todos los trinadores en la Instalación 3826" });
    Assert(es.Contains("trinadores", StringComparer.OrdinalIgnoreCase), $"Expected 'trinadores', got: {string.Join(", ", es)}");

    var en = ChecklistGenerator.ExtractSubjectKeywords(new AchievementItem { DisplayName = "Burning Ears", Description = "Find all 72 Chirpers" });
    Assert(en.Contains("Chirpers", StringComparer.OrdinalIgnoreCase), $"Expected 'Chirpers', got: {string.Join(", ", en)}");
});

RunTest("MainViewModel allows checklists on multi-step story achievements and filters items by area/pending", () => InTempDirectory(dir =>
{
    var settingsService = new SettingsService(dir, new LinuxSecretProtector(new FakeKeyring(), Path.Combine(dir, "secret.key")));
    var url = "https://steamcommunity.com/sharedfiles/filedetails/?id=888";
    var generator = new ChecklistGenerator((_, _, _) =>
        Task.FromResult<string?>($$"""{"items":[{"name":"Paso 1: Salvar a la doctora","area":"Acto 1","hint":"Elige ayudar","sourceUrl":"{{url}}"},{"name":"Paso 2: Abrir la bóveda","area":"Acto 2","hint":"Usa el código 451","sourceUrl":"{{url}}"}]}"""));
    var viewModel = new MainViewModel(settingsService, new SteamService(), new LinuxSteamLocator(dir, dir), new FakeDesktop(), checklistGenerator: generator);
    viewModel.AiProvider = AiGuideSummarizer.ProviderOpenAiCompatible;

    var game = new SteamGame { AppId = 777, Name = "Story Game" };
    // Non-collectible story/decision achievement!
    var storyAch = new AchievementItem
    {
        ApiName = "GOOD_ENDING",
        DisplayName = "El buen final",
        Description = "Toma las decisiones correctas para el final verdadero",
        Guide = new AchievementGuide
        {
            AchievementApiName = "GOOD_ENDING",
            SummaryText = "En el Acto 1 salva a la doctora y en el Acto 2 abre la bóveda con 451.",
            Sources = [new GuideSourceLink { Title = "Guía de finales", Url = url, SourceName = "Steam" }]
        }
    };
    viewModel.DisplayedGames.Add(game);
    viewModel.SelectedGame = game;
    viewModel.SelectedAchievement = storyAch;
    Assert(viewModel.CanGenerateChecklist, "CanGenerateChecklist should be true for story/decision achievements too");

    viewModel.GenerateChecklistCommand.Execute(null);
    var deadline = DateTime.UtcNow.AddSeconds(2);
    while (DateTime.UtcNow < deadline && (viewModel.IsGeneratingChecklist || viewModel.CurrentChecklist is null))
    {
        Dispatcher.UIThread.RunJobs();
        Thread.Sleep(10);
    }

    Assert(viewModel.CurrentChecklist is { Items.Count: 2 }, "Story steps checklist was not generated");
    viewModel.ChecklistFilterText = "Acto 2";
    Assert(viewModel.FilteredChecklistItems.Count == 1 && viewModel.FilteredChecklistItems[0].Name.Contains("Paso 2"), "Area filter failed");

    viewModel.ChecklistFilterText = string.Empty;
    viewModel.ToggleChecklistItemCommand.Execute(viewModel.CurrentChecklist!.Items[0]);
    viewModel.ShowOnlyPendingChecklistItems = true;
    Assert(viewModel.FilteredChecklistItems.Count == 1 && !viewModel.FilteredChecklistItems[0].Done, "Pending-only filter failed");

    // Wait for the background SaveChecklistAsync write to finish before InTempDirectory deletes the folder on Linux.
    var saveDeadline = DateTime.UtcNow.AddSeconds(2);
    while (DateTime.UtcNow < saveDeadline)
    {
        var saved = settingsService.LoadChecklistsAsync().GetAwaiter().GetResult();
        if (saved.TryGetValue(SettingsService.BuildCacheKey(777, "GOOD_ENDING"), out var c) && c.DoneCount == 1)
            break;
        Thread.Sleep(20);
    }
}));

RunTest("StructuredChecklistExtractor rejects mixed 100% guide TOC summaries and filters strictly to target collectible", () =>
{
    // Exact structure from Atomic Heart's 100% guide screenshot
    var mixedSections = new List<ChecklistSourceSection>
    {
        new("100% Achievement Guide", "Introduction:", "https://steamcommunity.com/sharedfiles/filedetails/?id=1#intro",
            "1. Story Related\n(19)\n2. Collectable\n(15)\n3. Kill\n(5)\n4. Miscellaneous\n(3)"),
        new("100% Achievement Guide", "Part 01: Welcome to Facility 3826", "https://steamcommunity.com/sharedfiles/filedetails/?id=1#p1",
            "1. NG\nChelomey City - Prologue, Vavilov\n2. Burning Ears\n7/72\n3. Necromancers\n2/53\n4. Weapons\n3/12\n5. Blueprints\n5/63\n6. Scanners\n3/38\n7. Achievements\n3/69")
    };

    var ach = new AchievementItem { ApiName = "BURNING_EARS", DisplayName = "Burning Ears", Description = "Find all Chirpers", ProgressMax = 72 };
    var context = ChecklistGenerator.BuildExtractionContext(ach, ["The Necromancer", "Gold Rush"]);
    var extracted = StructuredChecklistExtractor.Extract(mixedSections, context);
    Assert(extracted.Count == 0, $"Mixed TOC summary lines should be rejected, got {extracted.Count}: {string.Join(", ", extracted.Select(i => i.Name))}");
});

RunTest("StructuredChecklistExtractor isolates target sub-section items in mixed guides and enriches generic names with area", () =>
{
    var mixedSection = new List<ChecklistSourceSection>
    {
        new("Walkthrough Guide", "Laboratorio de energía:", "https://steamcommunity.com/sharedfiles/filedetails/?id=2#lab",
            "Trinadores:\n1. Bienvenido al laboratorio - Sobre el escritorio principal\n2. Trinador - Detrás del generador izquierdo\nNecromancers:\n1. Cadáver del pasillo - Habla con el cuerpo junto a la puerta\n2. Cadáver de la oficina - En el segundo piso\nWeapons:\n1. Kalash - En el cofre azul")
    };

    var ach = new AchievementItem { ApiName = "BURNING_EARS", DisplayName = "Oídos ardientes", DisplayNameEnglish = "Burning Ears", Description = "Encuentra todos los trinadores" };
    var context = ChecklistGenerator.BuildExtractionContext(ach, ["The Necromancer", "Weapons"]);
    var extracted = StructuredChecklistExtractor.Extract(mixedSection, context);

    Assert(extracted.Count == 2, $"Expected only the 2 Trinadores, got {extracted.Count}: {string.Join(" | ", extracted.Select(i => i.Name))}");
    Assert(extracted[0].Area == "Laboratorio de energía" && extracted[0].Name.Contains("Bienvenido al laboratorio"), $"First item mismatch: {extracted[0].Name}");
    Assert(extracted[1].Name.Contains("Laboratorio de energía", StringComparison.OrdinalIgnoreCase), $"Generic name should be enriched with zone: {extracted[1].Name}");
});

RunTest("AchievementGuideService.IsDedicatedGuideForTarget distinguishes dedicated collectible guides from 100% omnibus guides", () =>
{
    var terms = new[] { "Burning Ears", "Chirpers", "trinadores" };
    Assert(AchievementGuideService.IsDedicatedGuideForTarget("Atomic Heart - All 72 Chirpers Locations", terms), "Dedicated Chirpers guide not recognized");
    Assert(AchievementGuideService.IsDedicatedGuideForTarget("Todos los trinadores (Burning Ears)", terms), "Spanish dedicated guide not recognized");
    Assert(!AchievementGuideService.IsDedicatedGuideForTarget("100% Achievement Guide (All 82 Achievements)", terms), "100% omnibus guide falsely marked dedicated");
    Assert(!AchievementGuideService.IsDedicatedGuideForTarget("100% Guide + Burning Ears + Necromancer + Weapons", terms), "Mixed 100% guide falsely marked dedicated");
});

RunTest("ChecklistGenerator.DetectExpectedCount reads total from guide summary or description", () =>
{
    var ach = new AchievementItem { DisplayName = "Burning Ears", Description = "Find all Chirpers" };
    var guide = new AchievementGuide { SummaryText = "• Encuentra todos los Chirpers.\n• El logro requiere localizar un total de 72 Chirpers." };
    Assert(ChecklistGenerator.DetectExpectedCount(ach, guide) == 72, $"Expected 72, got {ChecklistGenerator.DetectExpectedCount(ach, guide)}");
    Assert(ChecklistGenerator.DetectExpectedCount(new AchievementItem { Description = "Collect 76 gold coins" }) == 76, "Expected 76");
});

RunTest("WebGuideHtmlParser extracts all 72 PowerPyx/Wiki Chirpers and StructuredChecklistExtractor prefers it over an 8-item DLC guide", () =>
{
    var sb = new System.Text.StringBuilder();
    sb.Append("<html><head><title>Atomic Heart All 72 Chirper Locations</title></head><body><article>");
    sb.Append("<h2>Vavilov Complex</h2>");
    for (int i = 1; i <= 72; i++)
        sb.Append($"<h3>Chirper #{i}/72 - Audio Log {i}</h3><p>Found on desk {i} inside room {i}.</p>");
    sb.Append("</article></body></html>");

    var webSections = WebGuideHtmlParser.ExtractSections(sb.ToString(), "https://www.powerpyx.com/atomic-heart-all-chirper-locations/");
    var dlcSection = new ChecklistSourceSection("Trapped in Limbo", "Chirpers", "https://steamcommunity.com/sharedfiles/filedetails/?id=999#c",
        "1. Training Course\nOn island\n2. Storms\nUnder palm\n3. Wellspring\nNear pushers", IsDedicatedGuide: false);

    var combined = new List<ChecklistSourceSection> { dlcSection };
    combined.AddRange(webSections);

    var ach = new AchievementItem { ApiName = "BURNING_EARS", DisplayName = "Burning Ears", Description = "Find all Chirpers" };
    var ctx = ChecklistGenerator.BuildExtractionContext(ach);
    var items = StructuredChecklistExtractor.Extract(combined, ctx);

    Assert(items.Count == 72, $"Expected 72 Chirpers from web guide (beating 3-item DLC guide), got {items.Count}");
    Assert(items[0].Name.Contains("Audio Log 1") && items[0].Hint.Contains("desk 1"), $"First web item mismatch: {items[0].Name} | {items[0].Hint}");
    Assert(items[71].Name.Contains("Audio Log 72"), $"Last web item mismatch: {items[71].Name}");
});

RunTest("WebGuideHtmlParser extracts collectible rows from HTML wiki tables cleanly", () =>
{
    var html = """
    <html><head><title>BioShock Audio Diaries</title></head><body><main>
      <h2>Medical Pavilion</h2>
      <table>
        <tr><td>1</td><td>New Year's Eve Alone</td><td>Kashmir Restaurant, upstairs table</td></tr>
        <tr><td>2</td><td>Hole in the Bathroom Wall</td><td>Ladies restroom, near the sink</td></tr>
      </table>
    </main></body></html>
    """;
    var sections = WebGuideHtmlParser.ExtractSections(html, "https://bioshock.fandom.com/wiki/Audio_Diaries");
    var items = StructuredChecklistExtractor.Extract(sections);
    Assert(items.Count == 2, $"Expected 2 table items, got {items.Count}");
    Assert(items[0].Area == "Medical Pavilion" && items[0].Name == "#1 — New Year's Eve Alone" && items[0].Hint.Contains("Kashmir"), $"Row 1 mismatch: {items[0].Area} | {items[0].Name} | {items[0].Hint}");
    Assert(items[1].Name == "#2 — Hole in the Bathroom Wall" && items[1].Hint.Contains("sink"), $"Row 2 mismatch: {items[1].Name} | {items[1].Hint}");
});

RunTest("StructuredChecklistExtractor sorts sequential items numerically and avoids repeating long lines in Hint", () =>
{
    var sec = new List<ChecklistSourceSection>
    {
        new("Guide", "Lab", "https://example.com/g#1",
            "45. Corner after the elevator. Look behind the red crate next to the door to pick it up before leaving the room.\n" +
            "2. Desk by the window\n" +
            "1. Entrance table", IsDedicatedGuide: true)
    };
    var items = StructuredChecklistExtractor.Extract(sec);
    Assert(items.Count == 3 && items[0].Name.StartsWith("#1 ") && items[1].Name.StartsWith("#2 ") && items[2].Name.StartsWith("#45 "),
        $"Items not sorted numerically: {string.Join(" | ", items.Select(i => i.Name))}");
    Assert(!items[2].Hint.StartsWith("Corner after the elevator", StringComparison.OrdinalIgnoreCase),
        $"Hint duplicated Name prefix: Name='{items[2].Name}' Hint='{items[2].Hint}'");
});

RunTest("StructuredChecklistExtractor fuses complementary guides into a complete 72-item checklist", () =>
{
    var sb1 = new System.Text.StringBuilder();
    for (int i = 1; i <= 40; i++)
        sb1.AppendLine($"#{i} - Chirper {i}: In area A room {i}");

    var sb2 = new System.Text.StringBuilder();
    for (int i = 35; i <= 72; i++)
        sb2.AppendLine($"#{i} - Chirper {i}: Detailed location in area B room {i} behind the desk");

    var sections = new List<ChecklistSourceSection>
    {
        new("Guide Part 1", "Vavilov", "https://steamcommunity.com/sharedfiles/filedetails/?id=101#s1", sb1.ToString(), IsDedicatedGuide: true),
        new("Guide Part 2", "VDNH", "https://www.ign.com/wikis/atomic-heart/Chirpers_-_VDNH", sb2.ToString(), IsDedicatedGuide: true)
    };

    var ach = new AchievementItem { ApiName = "BURNING_EARS", DisplayName = "Burning Ears", Description = "Find all 72 Chirpers", ProgressMax = 72 };
    var ctx = ChecklistGenerator.BuildExtractionContext(ach);
    var items = StructuredChecklistExtractor.Extract(sections, ctx);

    Assert(items.Count == 72, $"Expected fused 72 items, got {items.Count}");
    Assert(items[0].Name.StartsWith("#1 ") && items[0].SourceUrl.Contains("id=101"), "Item #1 should come from Guide 1");
    Assert(items[71].Name.StartsWith("#72 ") && items[71].SourceUrl.Contains("ign.com"), "Item #72 should come from Guide 2");
});

RunTest("WebGuideHtmlParser.ExtractSubGuideLinks discovers JSON-escaped IGN zone sub-pages", () =>
{
    var ignSnippet = """
    <script>{"html":"\u003ca href=\"https://www.ign.com/wikis/atomic-heart/Chirpers_-_Vavilov_Complex\"\u003eChirpers: Vavilov Complex\u003c/a\u003e \u003ca href=\"https://www.ign.com/wikis/atomic-heart/Chirpers_-_VDNH\"\u003eChirpers: VDNH\u003c/a\u003e \u003ca href=\"https://other.example/Chirpers\"\u003eExternal\u003c/a\u003e"}</script>
    """;
    var links = WebGuideHtmlParser.ExtractSubGuideLinks(ignSnippet, "https://www.ign.com/wikis/atomic-heart/Chirpers", ["Chirpers"]);
    Assert(links.Count == 2 && links[0].EndsWith("Chirpers_-_Vavilov_Complex") && links[1].EndsWith("Chirpers_-_VDNH"),
        $"Sub-guide extraction failed: {string.Join(" | ", links)}");
});

RunTest("ChecklistGenerator.MergePreservingProgress keeps Done flags when regenerating or importing", () =>
{
    var existing = new CollectibleChecklist
    {
        AppId = 668580,
        AchievementApiName = "BURNING_EARS",
        Items = [new ChecklistItem { Name = "#1 — Chirper 1", Hint = "Old", SourceUrl = "https://a.com", Done = true }]
    };
    var incoming = new CollectibleChecklist
    {
        AppId = 668580,
        AchievementApiName = "BURNING_EARS",
        Items =
        [
            new ChecklistItem { Name = "#1 — Chirper 1 (Updated)", Hint = "New", SourceUrl = "https://b.com", Done = false },
            new ChecklistItem { Name = "#2 — Chirper 2", Hint = "Room 2", SourceUrl = "https://b.com", Done = false }
        ]
    };
    var merged = ChecklistGenerator.MergePreservingProgress(existing, incoming, appendOnly: false);
    Assert(merged.Items.Count == 2 && merged.Items[0].Done && !merged.Items[1].Done, "Done flag was not preserved across merge");
});

RunTest("MainViewModel.AddManualChecklistItemCommand adds custom items and persists", () => InTempDirectory(dir =>
{
    var settingsService = new SettingsService(dir, new LinuxSecretProtector(new FakeKeyring(), Path.Combine(dir, "secret.key")));
    var viewModel = new MainViewModel(settingsService, new SteamService(), new LinuxSteamLocator(dir, dir), new FakeDesktop());
    var game = new SteamGame { AppId = 900, Name = "Custom Game" };
    viewModel.DisplayedGames.Add(game);
    viewModel.SelectedGame = game;
    viewModel.SelectedAchievement = new AchievementItem { ApiName = "CUSTOM", DisplayName = "Custom Steps" };

    viewModel.NewChecklistItemText = "Hablar con el mercader antes del capítulo 3";
    viewModel.AddManualChecklistItemCommand.Execute(null);
    Assert(viewModel.HasChecklist && viewModel.CurrentChecklist!.Items.Count == 1 && viewModel.NewChecklistItemText.Length == 0, "Manual item was not added");

    var saveDeadline = DateTime.UtcNow.AddSeconds(2);
    while (DateTime.UtcNow < saveDeadline)
    {
        var saved = settingsService.LoadChecklistsAsync().GetAwaiter().GetResult();
        if (saved.TryGetValue(SettingsService.BuildCacheKey(900, "CUSTOM"), out var c) && c.Items.Count == 1)
            break;
        Thread.Sleep(20);
    }
}));

RunTest("WebGuideHtmlParser builds Fandom MediaWiki API URLs and parses clean JSON HTML", () =>
{
    var apiUrl = WebGuideHtmlParser.TryBuildFandomApiUrl("https://outlast.fandom.com/wiki/Documents");
    Assert(apiUrl == "https://outlast.fandom.com/api.php?action=parse&page=Documents&prop=text&format=json", $"Unexpected Fandom API URL: {apiUrl}");
    Assert(WebGuideHtmlParser.TryBuildFandomApiUrl("https://www.ign.com/wikis/atomic-heart/Chirpers") is null, "Non-Fandom URL must return null");

    var json = """{"parse":{"text":{"*":"<h2>Hospital</h2><ul><li>Patient File - Reception desk</li></ul>"}}}""";
    var html = WebGuideHtmlParser.ExtractMediaWikiParsedHtml(json);
    Assert(html is not null && html.Contains("Patient File"), "MediaWiki JSON parse failed");
});

RunTest("StructuredChecklistExtractor extracts bulleted lists from dedicated guides", () =>
{
    var sections = new List<ChecklistSourceSection>
    {
        new("Outlast Documents", "Hospital", "https://outlast.fandom.com/wiki/Documents",
            "• Patient File — On the reception desk\n• Security Log — Inside the guard office\n• Doctor Note — Next to the operating table",
            IsDedicatedGuide: true)
    };
    var items = StructuredChecklistExtractor.Extract(sections);
    Assert(items.Count == 3 && items[0].Area == "Hospital" && items[0].Name.Contains("Patient File") && items[0].Hint.Contains("reception"),
        $"Bulleted extraction failed: {items.Count}");
});

RunTest("GameLaunchWatcher triggers once per newly launched game and ignores already running ones", () =>
{
    var watcher = new GameLaunchWatcher();
    Assert(watcher.Update([]) is null, "Empty list must return null");
    Assert(watcher.Update([668580]) == 668580, "First launch must return AppId");
    Assert(watcher.Update([668580]) is null, "Still running game must not re-trigger");
    Assert(watcher.Update([668580, 1123770]) == 1123770, "Second newly launched game must trigger");
    Assert(watcher.Update([]) is null, "Closing all games must return null");
    Assert(watcher.Update([668580]) == 668580, "Relaunching after closing must trigger again");
});

RunTest("MainViewModel.OnGameLaunched selects game and opens overlay only when AutoOpenOverlayOnGameStart is enabled", () => InTempDirectory(dir =>
{
    var settingsService = new SettingsService(dir, new LinuxSecretProtector(new FakeKeyring(), Path.Combine(dir, "secret.key")));
    var viewModel = new MainViewModel(settingsService, new SteamService(), new LinuxSteamLocator(dir, dir), new FakeDesktop());
    viewModel.DisplayedGames.Add(new SteamGame { AppId = 1123770, Name = "Curse of the Dead Gods" });

    viewModel.AutoOpenOverlayOnGameStart = false;
    viewModel.OnGameLaunched(1123770);
    Assert(!viewModel.IsOverlayVisible && viewModel.SelectedGame is null, "Must not auto-open when disabled");

    viewModel.AutoOpenOverlayOnGameStart = true;
    viewModel.OnGameLaunched(1123770);
    Assert(viewModel.IsOverlayVisible && viewModel.SelectedGame?.AppId == 1123770, "Did not auto-open overlay and select game");
}));

RunTest("Per-game notepad formats bullets/numbering, syncs with overlay, and persists per game", () => InTempDirectory(dir =>
{
    var settingsService = new SettingsService(dir, new LinuxSecretProtector(new FakeKeyring(), Path.Combine(dir, "secret.key")));
    var viewModel = new MainViewModel(settingsService, new SteamService(), new LinuxSteamLocator(dir, dir), new FakeDesktop());
    var game1 = new SteamGame { AppId = 668580, Name = "Atomic Heart" };
    var game2 = new SteamGame { AppId = 1123770, Name = "Curse of the Dead Gods" };
    viewModel.DisplayedGames.Add(game1);
    viewModel.DisplayedGames.Add(game2);
    viewModel.SelectedGame = game1;

    viewModel.InsertNoteFormatCommand.Execute("heading");
    viewModel.CurrentGameNote += "Códigos";
    viewModel.InsertNoteFormatCommand.Execute("number");
    viewModel.CurrentGameNote += "Puerta 451";
    viewModel.InsertNoteFormatCommand.Execute("number");
    viewModel.CurrentGameNote += "Bóveda 0451";
    viewModel.InsertNoteFormatCommand.Execute("checkbox");
    viewModel.CurrentGameNote += "Hablar con el cadáver";

    Assert(viewModel.CurrentGameNote.Contains("## Códigos") && viewModel.CurrentGameNote.Contains("1. Puerta 451") && viewModel.CurrentGameNote.Contains("2. Bóveda 0451") && viewModel.CurrentGameNote.Contains("- [ ] Hablar"),
        $"Unexpected note text: {viewModel.CurrentGameNote}");

    // Wait for debounced save to finish
    var deadline = DateTime.UtcNow.AddSeconds(2);
    while (DateTime.UtcNow < deadline)
    {
        var saved = settingsService.LoadGameNotesAsync().GetAwaiter().GetResult();
        if (saved.TryGetValue("668580", out var text) && text.Contains("2. Bóveda 0451"))
            break;
        Thread.Sleep(25);
    }

    // Switching to another game shows its own empty note, switching back restores game1's note
    viewModel.SelectedGame = game2;
    Assert(string.IsNullOrEmpty(viewModel.CurrentGameNote), "Game 2 should have its own empty note");
    viewModel.SelectedGame = game1;
    Assert(viewModel.CurrentGameNote.Contains("2. Bóveda 0451"), "Game 1 note was not restored");

    // Overlay mode "Notas" works cleanly
    viewModel.SetOverlayModeCommand.Execute(MainViewModel.OverlayModeNotes);
    Assert(viewModel.IsOverlayModeNotes, "Overlay Notes mode did not activate");
}));

RunTest("LocalSteamLibraryService.ParseAppTicketIds reads owned game and DLC AppIDs from apptickets", () =>
{
    const string vdf = """
    "UserLocalConfigStore"
    {
        "apptickets"
        {
            "668580"    "5000000004"
            "2214821"   "3200000004"
            "2214822"   "3200000004"
        }
        "Software"
        {
            "Valve"
            {
                "Steam"
                {
                    "apps"
                    {
                        "999999"
                        {
                            "Playtime" "120"
                        }
                    }
                }
            }
        }
    }
    """;
    var ids = LocalSteamLibraryService.ParseAppTicketIds(vdf);
    Assert(ids.Contains(668580) && ids.Contains(2214821) && ids.Contains(2214822), "Expected base game and DLC tickets");
    Assert(!ids.Contains(999999), "Non-apptickets AppIDs must not be treated as ownership tickets");
});

RunTest("SteamApiParser.ParseAppDetailsDlcIds parses DLC AppIDs from Store appdetails JSON", () =>
{
    const string json = """
    {
      "668580": {
        "success": true,
        "data": {
          "name": "Atomic Heart",
          "dlc": [2214821, 2214822, 2214821, 2303120]
        }
      }
    }
    """;
    var dlcs = SteamApiParser.ParseAppDetailsDlcIds(json, 668580);
    Assert(dlcs.Count == 3 && dlcs[0] == 2214821 && dlcs[1] == 2214822 && dlcs[2] == 2303120,
        $"Unexpected DLC list: {string.Join(",", dlcs)}");
    Assert(SteamApiParser.ParseAppDetailsDlcIds("{}", 668580).Count == 0, "Missing app should return empty");
    Assert(SteamApiParser.ParseAppDetailsDlcIds("not json", 668580).Count == 0, "Invalid JSON should return empty");
});

RunTest("SteamApiParser.ParseSteamHuntersDlcGroupsJson maps exact DLC ApiNames and ignores free updates", () =>
{
    const string json = """
    {
      "groupBy": "dlcandupdate",
      "groups": [
        {
          "dlcAppId": 2879370,
          "dlcAppName": "Blasphemous 2 - Mea Culpa",
          "achievementApiNames": ["AC101", "AC104", "AC105", "AC109"]
        },
        {
          "name": "The Third Sin",
          "achievementApiNames": ["AC201", "AC205"]
        }
      ]
    }
    """;
    var groups = SteamApiParser.ParseSteamHuntersDlcGroupsJson(json);
    Assert(groups.Count == 1 && groups[0].AppId == 2879370 && groups[0].Name == "Blasphemous 2 - Mea Culpa",
        $"Expected only paid DLC group, got {groups.Count}");
    Assert(groups[0].AchievementApiNames is { Count: 4 } names && names.Contains("AC105"),
        "Expected exact DLC achievement API names");

    // Authoritative map tags opaque achievements like AC104 ("Post-Mortem") and leaves free update AC205 untouched.
    var resolved = DlcAchievementDetector.ResolveOwnership(2114740, groups, new HashSet<int> { 2114740, 2879370 });
    var achs = new List<AchievementItem>
    {
        new() { ApiName = "AC104", DisplayName = "Post-Mortem", Description = "Unlock Ending C.", IsUnlocked = true },
        new() { ApiName = "AC105", DisplayName = "Dedicated Explorer", Description = "Reveal the entire map.", IsUnlocked = true },
        new() { ApiName = "AC205", DisplayName = "Unbreakable Bond", Description = "Unleash the full power of a servant.", IsUnlocked = true }
    };
    bool hasDlc = DlcAchievementDetector.ApplyDlcMetadata("Blasphemous 2", resolved, achs);
    Assert(hasDlc, "Blasphemous 2 with Mea Culpa achievements should report hasDlc = true");
    Assert(achs[0].IsDlc && achs[0].DlcName == "Mea Culpa", "AC104 must be detected as Mea Culpa DLC");
    Assert(achs[1].IsDlc && achs[1].DlcName == "Mea Culpa", "AC105 must be detected as Mea Culpa DLC");
    Assert(!achs[2].IsDlc, "Free update AC205 must not be marked as DLC");
});

RunTest("DlcAchievementDetector resolves ownership and tags DLC achievements accurately", () =>
{
    var storeDlcs = new List<SteamDlcInfo>
    {
        new(2214820, "Atomic Heart - Midas Glove Skin"),
        new(2214821, "Atomic Heart - Annihilation Instinct"),
        new(2214822, "Atomic Heart - Trapped in Limbo"),
        new(2214823, "Atomic Heart - Enchantment Under the Sea"),
        new(2303120, "Atomic Heart - Original Soundtrack")
    };

    // Base game ticket present + only DLC1 & DLC2 owned -> DLC3 verified unowned.
    var resolved = DlcAchievementDetector.ResolveOwnership(668580, storeDlcs, new HashSet<int> { 668580, 2214821, 2214822 });
    Assert(resolved.First(d => d.AppId == 2214821).IsOwned == true, "DLC1 should be owned");
    Assert(resolved.First(d => d.AppId == 2214822).IsOwned == true, "DLC2 should be owned");
    Assert(resolved.First(d => d.AppId == 2214823).IsOwned == false, "DLC3 should be verified unowned");

    // Without base game ticket, uncached DLC ownership stays unknown (null).
    var unknown = DlcAchievementDetector.ResolveOwnership(668580, storeDlcs, new HashSet<int>());
    Assert(unknown.All(d => d.IsOwned is null), "Without base ticket, ownership must be unknown");

    var achievements = new List<AchievementItem>
    {
        new() { ApiName = "baseStory", DisplayName = "Base Story", Description = "Finish main campaign", IsUnlocked = false },
        new() { ApiName = "easyWalk", DisplayName = "Don't Mess With the Major", Description = "Complete the Trapped in Limbo DLC without dying", IsUnlocked = false },
        new() { ApiName = "FirstTalkDLC3", DisplayName = "First Talk", Description = "Talk to the NPC", IsUnlocked = false },
        new() { ApiName = "EndOfDLC3", DisplayName = "Sea End", Description = "Beat the boss", IsUnlocked = true }
    };

    bool hasDlc = DlcAchievementDetector.ApplyDlcMetadata("Atomic Heart", resolved, achievements);
    Assert(hasDlc, "Game with DLCs should report hasDlc = true");
    Assert(!achievements[0].IsDlc && !achievements[0].IsUnownedDlc, "Base achievement must not be marked DLC");
    Assert(achievements[1].IsDlc && achievements[1].IsDlcOwned == true && !achievements[1].IsUnownedDlc, "Owned Trapped in Limbo DLC achievement");
    Assert(achievements[2].IsDlc && achievements[2].IsDlcOwned == false && achievements[2].IsUnownedDlc, "Unowned DLC3 locked achievement must be hidden");
    Assert(achievements[3].IsDlc && !achievements[3].IsUnownedDlc, "Already-unlocked DLC achievement must never be hidden");
});

RunTest("MainViewModel hides unowned DLC achievements and toggles owned DLC achievements via ShowDlcAchievements", () => InTempDirectory(dir =>
{
    var steamRoot = Path.Combine(dir, "steam");
    var configDir = Path.Combine(steamRoot, "userdata", "1", "config");
    Directory.CreateDirectory(configDir);
    // Base game 668580 + owned DLC 2214822 in apptickets; DLC 2214823 is NOT owned.
    File.WriteAllText(Path.Combine(configDir, "localconfig.vdf"), """
    "UserLocalConfigStore"
    {
        "apptickets"
        {
            "668580"    "5000000004"
            "2214822"   "3200000004"
        }
    }
    """);

    var steam = new SteamService(new FakeSteam((url, _) =>
    {
        if (url.Contains("appdetails?appids=668580"))
            return Task.FromResult("""{"668580":{"success":true,"data":{"name":"Atomic Heart","dlc":[2214822,2214823]}}}""");
        if (url.Contains("appdetails?appids=409710"))
            return Task.FromResult("""{"409710":{"success":true,"data":{"name":"BioShock Remastered"}}}""");
        if (url.Contains("IStoreBrowseService/GetItems"))
            return Task.FromResult("""{"response":{"store_items":[{"appid":2214822,"name":"Atomic Heart - Trapped in Limbo"},{"appid":2214823,"name":"Atomic Heart - Enchantment Under the Sea"}]}}""");
        if (url.Contains("/stats/668580/"))
            return Task.FromResult("""
            <playerstats>
              <achievements>
                <achievement closed="0"><apiname>base_ach</apiname><name>Main Story</name><description>Finish the story</description></achievement>
                <achievement closed="0"><apiname>limbo_ach</apiname><name>Limbo Runner</name><description>Complete Trapped in Limbo without dying</description></achievement>
                <achievement closed="0"><apiname>sea_ach</apiname><name>Deep Dive</name><description>Complete Enchantment Under the Sea</description></achievement>
              </achievements>
            </playerstats>
            """);
        if (url.Contains("/stats/409710/"))
            return Task.FromResult("""
            <playerstats>
              <achievements>
                <achievement closed="0"><apiname>bio_1</apiname><name>Rapture</name><description>Arrive in Rapture</description></achievement>
              </achievements>
            </playerstats>
            """);
        return Task.FromResult("{}");
    }));

    var vm = new MainViewModel(
        new SettingsService(dir, new BrokenProtector()),
        steam,
        new FixedSteamLocator(steamRoot),
        new FakeDesktop());
    vm.ResolvedSteamId64 = "76561197960265729"; // accountId = 1

    var atomicHeart = new SteamGame { AppId = 668580, Name = "Atomic Heart" };
    vm.SelectedGame = atomicHeart;
    var deadline = DateTime.UtcNow.AddSeconds(5);
    while ((vm.IsBusyAchievements || vm.TotalCount == 0) && DateTime.UtcNow < deadline)
    {
        Dispatcher.UIThread.RunJobs();
        Thread.Sleep(15);
    }
    Dispatcher.UIThread.RunJobs();

    Assert(vm.SelectedGameHasDlc, "Atomic Heart should show the DLC filter checkbox");
    Assert(vm.TotalCount == 2 && vm.MissingCount == 2, $"Unowned DLC3 should be excluded from counts, got total={vm.TotalCount}");
    Assert(vm.DisplayedAchievements.Select(a => a.ApiName).SequenceEqual(["base_ach", "limbo_ach"]) ||
           vm.DisplayedAchievements.Select(a => a.ApiName).SequenceEqual(["limbo_ach", "base_ach"]),
        $"Expected base + owned DLC only, got: {string.Join(",", vm.DisplayedAchievements.Select(a => a.ApiName))}");
    Assert(vm.OverlayPendingAchievements.Count == 2, "Overlay pending must also exclude unowned DLC");

    // Unchecking DLC hides owned DLC achievements AND updates Missing/Unlocked/All counts.
    vm.ShowDlcAchievements = false;
    Assert(vm.HasActiveFilters, "Hiding DLCs should count as an active filter");
    Assert(vm.TotalCount == 1 && vm.MissingCount == 1 && vm.UnlockedCount == 0,
        $"Counts must exclude DLC when unchecked, got total={vm.TotalCount}, missing={vm.MissingCount}");
    Assert(vm.DisplayedAchievements.Count == 1 && vm.DisplayedAchievements[0].ApiName == "base_ach",
        "Unchecking DLC must hide owned DLC achievements");
    Assert(vm.OverlayPendingAchievements.Count == 1 && vm.OverlayPendingAchievements[0].ApiName == "base_ach",
        "Unchecking DLC must hide owned DLC achievements in overlay too");

    // Clear filters restores ShowDlcAchievements = true and restores counts.
    vm.ClearAchievementFiltersCommand.Execute(null);
    Assert(vm.ShowDlcAchievements && vm.TotalCount == 2 && vm.MissingCount == 2 && vm.DisplayedAchievements.Count == 2,
        "Clear filters must restore DLC achievements and counts");

    // Switching to a game without DLC hides the DLC checkbox.
    vm.SelectedGame = new SteamGame { AppId = 409710, Name = "BioShock Remastered" };
    deadline = DateTime.UtcNow.AddSeconds(5);
    while ((vm.IsBusyAchievements || vm.TotalCount == 0) && DateTime.UtcNow < deadline)
    {
        Dispatcher.UIThread.RunJobs();
        Thread.Sleep(15);
    }
    Dispatcher.UIThread.RunJobs();
    Assert(!vm.SelectedGameHasDlc, "Game without DLC must hide the DLC filter checkbox");
}));

Console.WriteLine($"Resumen: {passed} pruebas pasaron, {failed} fallaron.");
return failed == 0 ? 0 : 1;

static string SourcePath([CallerFilePath] string path = "") => path;

static void InTempDirectory(Action<string> test)
{
    var dir = Directory.CreateTempSubdirectory("achievement-helper-tests-").FullName;
    try { test(dir); }
    finally { Directory.Delete(dir, recursive: true); }
}

/// <summary>Small copies of the binary files that the Steam client writes in appcache/stats.</summary>
static class SteamFiles
{
    private static byte[] Entry(byte type, string key, params byte[][] value) =>
        [type, .. System.Text.Encoding.UTF8.GetBytes(key), 0, .. value.SelectMany(v => v)];
    private static byte[] Node(string key, params byte[][] children) => Entry(0, key, [.. children, [8]]);
    private static byte[] Text(string key, string value) => Entry(1, key, System.Text.Encoding.UTF8.GetBytes(value + "\0"));
    private static byte[] Number(string key, int value) => Entry(2, key, BitConverter.GetBytes(value));

    public static byte[] Schema() =>
    [
        .. Node("620",
            Text("gamename", "Portal 2"),
            Node("stats",
                Node("1", Text("type", "INT"), Text("name", "kills")),
                Node("2", Text("type", "ACHIEVEMENTS"), Node("bits",
                    Node("0", Text("name", "ACH_0"), Node("display",
                        Node("name", Text("english", "First"), Text("spanish", "Primero")),
                        Node("desc", Text("english", "Do it"), Text("spanish", "Haz algo")),
                        Number("hidden", 0), Text("icon", "a.jpg"), Text("icon_gray", "b.jpg"))),
                    Node("1", Text("name", "ACH_1"), Node("display",
                        Node("name", Text("english", "Secret")), Node("desc", Text("english", "Spoiler")), Text("hidden", "1"))),
                    Node("31", Text("name", "ACH_31"), Node("display", Text("name", "Plain"), Text("desc", "Text"))))))),
        8
    ];

    public static byte[] UserStats() =>
        [.. Node("cache", Number("crc", 1), Node("2", Number("data", int.MinValue), Node("AchievementTimes", Number("31", 1700000000)))), 8];
}

/// <summary>Steam's answer without a key: a page instead of the library.</summary>
sealed class FakeSteam(Func<string, CancellationToken, Task<string>> answer) : HttpMessageHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
        new() { Content = new StringContent(await answer(request.RequestUri!.AbsoluteUri, ct)) };
}

sealed class BrokenProtector : ISecretProtector
{
    public string Protect(string? plaintext) => throw new CryptographicException();
    public string Unprotect(string? stored) => string.Empty;
}

sealed class EmptySteam : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
        Task.FromResult(new HttpResponseMessage { Content = new StringContent("<!DOCTYPE html><html></html>") });
}

sealed class RecordingHandler : HttpMessageHandler
{
    public string Body { get; set; } = "{}";
    public int Status { get; set; } = 200;
    public string? Url { get; set; }
    public string? Key { get; private set; }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Url = request.RequestUri!.AbsoluteUri;
        Key = request.Headers.Authorization?.Parameter;
        return Task.FromResult(new HttpResponseMessage((System.Net.HttpStatusCode)Status) { Content = new StringContent(Body) });
    }
}

sealed class FixedAnswer(byte[] content) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
        Task.FromResult(new HttpResponseMessage { Content = new ByteArrayContent(content) });
}

sealed class FakeOverlayInterop : IOverlayInterop
{
    public bool SupportsGlobalHotkeys { get; set; } = true;
    public bool AllowClickThrough { get; set; } = true;
    public string? RejectHotkey { get; set; }
    public bool RejectAllHotkeys { get; set; }
    public bool LastClickThrough { get; private set; }
    public int SetClickThroughCalls { get; private set; }
    public Dictionary<int, (string Gesture, Action Callback)> Registered { get; } = new();

    public bool SetClickThrough(IntPtr windowHandle, bool enabled)
    {
        SetClickThroughCalls++;
        if (!AllowClickThrough)
            return false;
        LastClickThrough = enabled;
        return true;
    }

    public bool TryRegisterHotkey(IntPtr windowHandle, int id, string gesture, Action onPressed)
    {
        if (!SupportsGlobalHotkeys || RejectAllHotkeys || !OverlayHotkey.TryParse(gesture, out _) || string.Equals(gesture, RejectHotkey, StringComparison.OrdinalIgnoreCase))
            return false;
        Registered[id] = (gesture, onPressed);
        return true;
    }

    public void UnregisterAll(IntPtr windowHandle) => Registered.Clear();
}

sealed class FakeForegroundInspector : IForegroundWindowInspector
{
    public StringComparison PathComparison => StringComparison.OrdinalIgnoreCase;
    public string? CurrentPath { get; set; }
    public string? GetForegroundExecutablePath() => CurrentPath;
    public bool IsCurrentProcess(string? exePath) => false;
}

sealed class FixedSteamLocator(string root) : ISteamLocator
{
    public StringComparer PathComparer => StringComparer.Ordinal;
    public IReadOnlyList<string> FindSteamRoots() => [root];
}

sealed class FakeKeyring : IKeyring
{
    private byte[]? _key;
    public bool Available { get; set; } = true;

    public byte[]? GetKey(bool create)
    {
        if (!Available)
            return null;
        if (create)
            _key ??= System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
        return _key;
    }
}

sealed class FakeDesktop : IDesktopInteraction
{
    public List<string> Opened { get; } = new();
    public string? Copied { get; private set; }
    public bool Closed { get; private set; }
    public bool Fail { get; set; }

    public void OpenUri(string uri)
    {
        if (Fail)
            throw new System.ComponentModel.Win32Exception("no browser");
        Opened.Add(uri);
    }

    public void Close() => Closed = true;

    public Task CopyTextAsync(string text)
    {
        Copied = text;
        return Task.CompletedTask;
    }

    public Task<string?> SaveTextAsync(string title, string suggestedFileName, string content) => Task.FromResult<string?>(null);
}
