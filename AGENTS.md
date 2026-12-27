# AGENTS.md

Guide for AI coding agents and contributors. The app is in Spanish. The website is in Spanish, English and Japanese.

## Project

**Achievement Helper** is a Windows desktop app (WPF, .NET 11, no NuGet dependencies) that lists a player's missing Steam achievements and finds a guide with source links for each one.

- Repository: `Vasitos/AchievementHelper`
- Website: https://vasitos.github.io/AchievementHelper/

## Map

- `src/AchievementHelper/`
  - `ViewModels/MainViewModel.cs`: all UI state and commands. `MainWindow.xaml` binds to it.
  - `Services/SteamService.cs`: Steam requests. Uses the Web API with a key, and public Community XML without one.
  - `Services/SteamApiParser.cs`, `SteamGuideHtmlParser.cs`, `WebSearchHtmlParser.cs`: pure parsers, no network.
  - `Services/AchievementGuideService.cs`: builds a guide from Steam Community guides and web results.
  - `Services/AiGuideSummarizer.cs`: optional Gemini or Ollama summary.
  - `Services/SettingsService.cs`, `SecretProtector.cs`: files in `%LOCALAPPDATA%`; API keys encrypted with DPAPI.
  - `Services/UpdateCheckerService.cs`: compares the built version with the latest GitHub release.
  - `Themes/SteamDarkTheme.xaml`: colors and control styles.
- `tests/AchievementHelper.Tests/Program.cs`: console test runner. No test framework.
- `scripts/package.ps1`, `packaging/windows/installer.iss`: portable `.exe` and Inno Setup installer.
- `docs/web/`: static website, no build step.

## Rules

- The app must keep working **without any API key**.
- Every guide keeps the links to its sources, including AI summaries.
- Never store or log an API key in plain text. Go through `SecretProtector`.
- Steam XML and HTML are untrusted and often malformed. Keep parsing in the parser classes and add a test for each new case.
- Never change `AppId` in `installer.iss`. Windows uses it to recognise an existing install.
- Asset names in `.releaserc.json` carry no version, because the website and README link to `releases/latest/download/<name>`. Rename them in every place at once; `scripts/check-web.mjs` checks the website.

## Verify

| Command | Needs |
| --- | --- |
| `dotnet run --project tests/AchievementHelper.Tests` | Windows, .NET 11 SDK |
| `./scripts/package.ps1 -Version 0.0.0` | Windows, Inno Setup 6 |
| `node scripts/check-web.mjs` | Node |

WPF does not run on Linux or macOS. There, open a pull request: `ci.yml` runs the tests, builds both downloads, installs the app and starts it. Say so instead of claiming a local check.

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

- `ci.yml`: pull requests, except website-only and docs-only ones. Tests, both downloads, and an install-and-start check.
- `release.yml`: pushes to `main`, except those that only touch the website, docs or workflows. Tests, then semantic-release. The tag is pushed only after packaging succeeds.
- `pages.yml`: checks `docs/web/` on pull requests and deploys it from `main`.
- A website-only change must never build the app. Add any new website file outside `docs/` to the `paths-ignore` of `ci.yml` and `release.yml`, and to `paths` in `pages.yml`.

## Website

- Plain HTML, CSS and JavaScript. No frameworks, no external requests.
- One screen styled like the Steam library, not a page of stacked sections: the list on the left opens one `<article>` at a time. To add an entry, add its link and its article with the same id.
- Spanish in `index.html` and `app.js` is the source text. Add every new text to `docs/web/i18n.js` in English and Japanese; `scripts/check-web.mjs` fails if one is missing. The page follows the browser language.
- Colors come from the Steam client look. Never use Valve logos, artwork or fonts.
- Do not show features the app does not have. Example achievements are invented.
- Opening the six features unlocks the page achievements (`docs/web/app.js`).
- `detectOs` offers the Windows downloads, or "Próximamente" on macOS and Linux.
- Keep visible focus, reduced-motion support and layouts from 320 px up.
