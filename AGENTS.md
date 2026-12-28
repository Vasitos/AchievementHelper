# AGENTS.md

Guide for AI coding agents and contributors. The app and the website are in Spanish, English and Japanese.

## Project

**Achievement Helper** is a Windows and Linux desktop app (Avalonia 12, .NET 11) that lists a player's missing Steam achievements and finds a guide with source links for each one.

- Repository: `Vasitos/AchievementHelper`
- Website: https://vasitos.github.io/AchievementHelper/

## Map

- `src/AchievementHelper/`
  - `ViewModels/MainViewModel.cs`: all UI state and commands. `MainWindow.axaml` binds to it. `SettingsView.axaml` is the settings dialog over it.
  - `Services/SteamService.cs`: Steam requests. Uses the Web API with a key, and public Community XML without one.
  - `Services/SteamApiParser.cs`, `SteamGuideHtmlParser.cs`, `WebSearchHtmlParser.cs`: pure parsers, no network.
  - `Services/SteamArtwork.cs`: address of the pictures of newer games, asked by `RemoteImage` when the usual one gives 404.
  - `Services/LocalSteamLibraryService.cs`, `SteamStatsFileParser.cs`: accounts, games and achievements from the Steam client files. Used when Steam gives nothing online (no key, private profile).
  - `Services/AchievementGuideService.cs`: builds a guide from Steam Community guides and web results.
  - `Services/AiGuideSummarizer.cs`: optional summary, only from the text of the sources, with OpenRouter, any OpenAI-compatible service, Gemini or Ollama.
  - `Services/SettingsService.cs`: settings, caches and notes, in the folder given by `AppPaths`.
  - `Services/Platform/`: everything that depends on the system. `PlatformServices` picks the Windows or Linux adapters.
    - `ISecretProtector`: DPAPI on Windows; AES-GCM on Linux, with its key in the libsecret keyring or a `0600` file.
    - `ISteamLocator`: registry on Windows; distribution, Flatpak and Snap folders on Linux.
    - `IDesktopInteraction`: links, clipboard and save dialog.
  - `Services/UpdateCheckerService.cs`: compares the built version with the latest GitHub release.
  - `Services/AppUpdater.cs`: downloads a release, checks its SHA-256 and replaces the program when the app closes. The new version does the copy, started with `--install-update`.
  - `Localization/`: `L` picks the language; `Translations.cs` has the English and Japanese texts.
  - `Controls/`: Markdown and remote picture attached properties, and the `Icon` control.
  - `Themes/`: `SteamDarkTheme.axaml` has colors, sizes and control themes; `SteamDarkStyles.axaml` has the text, surface and badge classes, and the rules for narrow windows; `Icons.axaml` has the line icons.
- `tests/AchievementHelper.Tests/Program.cs`: console test runner, with the views on `Avalonia.Headless`. No test framework.
- `scripts/package.ps1`, `packaging/windows/installer.iss`: portable `.exe`, Inno Setup installer and Linux `.tar.gz` (packed by `pack-linux.ps1`).
- `scripts/check-linux.sh`: publishes the Linux app and starts it under Xvfb.
- `docs/web/`: static website, no build step.
- `README.md` (English), `README.es.md` and `README.ja.md`: keep the three in step. Their demos are in `docs/media/`, outside the website, because they show artwork of real games.

## Rules

- The app must keep working **without any API key**.
- Every guide keeps the links to its sources, including AI summaries.
- Never store or log an API key in plain text. Go through `ISecretProtector`.
- Steam XML and HTML are untrusted and often malformed. Keep parsing in the parser classes and add a test for each new case.
- The updater accepts only downloads of this repository with a published hash. Each system has one program file: a release that needs more files breaks the update.
- Never change `AppId` in `installer.iss`. Windows uses it to recognise an existing install.
- Asset names in `.releaserc.json` carry no version, because the website and README link to `releases/latest/download/<name>`. Rename them in every place at once; `scripts/check-web.mjs` checks the website.

- Do not check the operating system in ViewModels, views or business services. Add an adapter in `Services/Platform/`.
- In the app's views, use the classes and resources in `Themes/` instead of font sizes, paddings or colors on each control. Use `ctrl:Icon.Data` for icons, never emoji. Give every control without visible text an `AutomationProperties.Name`.
- Write app texts in Spanish inside `L.T("...")` or `{l:T '...'}` and add them to `Translations.cs`; a test fails if one is missing. Options that the code compares or saves stay in Spanish and are translated only when shown.
- Avalonia is the only NuGet dependency. Do not add others without asking.

## Verify

| Command | Needs |
| --- | --- |
| `dotnet run --project tests/AchievementHelper.Tests` | Windows or Linux, .NET 11 SDK |
| `./scripts/check-linux.sh` | Linux, .NET 11 SDK, Xvfb |
| `./scripts/package.ps1 -Version 0.0.0` | Windows, Inno Setup 6 |
| `node scripts/check-web.mjs` | Node |

DPAPI, the registry, the installer and the Windows window only run on Windows. From Linux, open a pull request: `ci.yml` tests both systems, builds every download, installs the Windows app and starts both apps. Say so instead of claiming a local check.

## Commits and releases

semantic-release owns versions, tags and GitHub releases. Never create a tag or release by hand, and never edit `<Version>` in the `.csproj`: `package.ps1` sets it at build time.

| Commit | Release |
| --- | --- |
| `fix:`, `perf:` | Patch |
| `feat:` | Minor |
| `feat!:`, `fix!:` or footer `BREAKING CHANGE: ...` | Major |
| `docs:`, `chore:`, `ci:`, `test:`, `refactor:`, `style:` | None |

- Any other message publishes nothing.
- Use `docs(web):` for the website. A `feat:` there would release the app.
- When squash-merging, the pull request title becomes the commit, so it must follow this format.
- The subject line appears in the release notes. Write it for users.

## Workflows

- `ci.yml`: pull requests, except website-only and docs-only ones. Tests on both systems, every download, a Windows install-and-start check and a Linux start check.
- `release.yml`: pushes to `main`, except those that only touch the website, docs or workflows. Tests on both systems and a Linux start check, then semantic-release. The tag is pushed only after packaging succeeds.
- `winget.yml`: `release.yml` starts it after a release. Sends the manifests of `packaging/winget/` to `microsoft/winget-pkgs`, only if the `WINGET_TOKEN` secret exists. `scripts/winget.ps1` fills their version and hash; keep `0.0.0` in the files.
- `virustotal.yml`: `release.yml` starts it after a release. Scans the release downloads on VirusTotal (`scripts/virustotal.ps1`) and writes the results table into the GitHub release notes, only if the `VIRUSTOTAL_API_KEY` secret exists.
- `pages.yml`: checks `docs/web/` on pull requests and deploys it from `main`.
- A website-only change must never build the app. Add any new website file outside `docs/` to the `paths-ignore` of `ci.yml` and `release.yml`, and to `paths` in `pages.yml`.

## Website

- Plain HTML, CSS and JavaScript. No frameworks, no external requests.
- One screen styled like the Steam library, not a page of stacked sections: the list on the left opens one `<article>` at a time. To add an entry, add its link and its article with the same id.
- Spanish in `index.html` and `app.js` is the source text. Add every new text to `docs/web/i18n.js` in English and Japanese; `scripts/check-web.mjs` fails if one is missing. The page follows the browser language.
- Colors come from the Steam client look. Never use Valve logos, artwork or fonts.
- Do not show features the app does not have. Example achievements are invented.
- Opening the six features unlocks the page achievements (`docs/web/app.js`).
- `detectOs` offers the Windows or Linux downloads, or "Próximamente" on macOS.
- Keep visible focus, reduced-motion support and layouts from 320 px up.
