<div align="center">

<img src="docs/web/assets/icon.png" width="96" alt="Achievement Helper icon">

# Achievement Helper

**The Steam achievements you're missing, with the guide right beside them.**

[![Version](https://img.shields.io/github/v/release/Vasitos/AchievementHelper?label=version&color=ffae1a)](https://github.com/Vasitos/AchievementHelper/releases/latest)
[![Release](https://github.com/Vasitos/AchievementHelper/actions/workflows/release.yml/badge.svg)](https://github.com/Vasitos/AchievementHelper/actions/workflows/release.yml)
[![License: MIT](https://img.shields.io/badge/license-MIT-66c0f4)](LICENSE)

**English** · [Español](README.es.md) · [日本語](README.ja.md)

[Website](https://vasitos.github.io/AchievementHelper/) · [Downloads](https://github.com/Vasitos/AchievementHelper/releases/latest) · [Report a bug](https://github.com/Vasitos/AchievementHelper/issues/new/choose)

</div>

Achievement Helper is a free app for Windows and Linux. It reads your Steam profile, separates the achievements you still need from the ones you have, and finds out how to get each one, always with links to the sources.

<div align="center">
<img src="docs/media/demo-en.webp" width="960" alt="The app opens Hollow Knight, lists the 14 missing achievements and shows the guide for one of them with its sources">
</div>

## Download

| File | Who it is for |
| --- | --- |
| [Windows installer](https://github.com/Vasitos/AchievementHelper/releases/latest/download/AchievementHelper-Setup-x64.exe) | Everyday use. Adds a Start menu shortcut and does not ask for administrator rights. |
| [Windows portable](https://github.com/Vasitos/AchievementHelper/releases/latest/download/AchievementHelper-Portable-x64.exe) | A single `.exe` that runs without installing. |
| [Linux](https://github.com/Vasitos/AchievementHelper/releases/latest/download/AchievementHelper-Linux-x64.tar.gz) | A `.tar.gz` with a single executable. |

You don't need to install .NET.

- **Windows:** 10 or 11, 64-bit. Data is stored in `%LOCALAPPDATA%\AchievementHelper`.
- **Linux:** x64 with glibc and an X11 or Wayland desktop (through XWayland). It needs `libx11`, `libice`, `libsm`, `fontconfig` and ICU, which almost every desktop already has. Data is stored in `~/.local/share/AchievementHelper`.

```bash
tar xzf AchievementHelper-Linux-x64.tar.gz
./AchievementHelper
```

> [!NOTE]
> The executables are not signed yet, so Windows SmartScreen may show a warning. Every release includes `SHA256SUMS.txt` to check your download. See the [code signing policy](#code-signing-policy).

## Features

- **No API key required.** If you play on this PC, the app reads your games and achievements from Steam's own files, even with a private profile. The Steam Web API key is optional and shows your full library: [how to get one](https://vasitos.github.io/AchievementHelper/#api-key).
- **Sorted achievements.** Tabs for missing, unlocked and all, with progress, global rarity, filters and sorting.
- **Guides with sources.** Searches Steam Community guides, in the app's language and in English, and public websites.
- **Mini mode.** A compact window that can stay on top and refresh every 60 seconds.
- **Game overlay.** A borderless, transparent, always-on-top window you can move, resize, adjust opacity on, and make click-through (`Ctrl+Alt+O` to toggle, `Ctrl+Alt+P` for click-through on Windows). It automatically follows the active game in the foreground when several games are open. The overlay does not appear over exclusive fullscreen games: use borderless windowed mode.
- **Collectible checklists (optional AI).** For collectible achievements, the AI builds a checklist strictly from the guide's sources (with a link per item) so you can mark what you found and see your progress in both the main window and the overlay. Uses Steam's progress counter as a hint when available.
- **Organization.** Pin achievements and tag them as missable, multiplayer or DLC.
- **Friend comparison.** See which achievements each of you has and which ones you both need.
- **Markdown export** of your missing achievements, with their guides and sources.
- **Optional AI summary.** Comes with Pollinations, free and without a key, which gives one answer every 45 seconds per network. You can turn it off or use OpenRouter (it has free models), any OpenAI-compatible service, Google Gemini or a local Ollama. It summarizes only what the sources say, and makes no summary without them. AI can be wrong: check the steps in the sources.
- **English, Spanish and Japanese.** The app follows your system language, and you can change it in the settings.
- **Automatic updates.** Downloads the new version, checks its SHA-256 and installs it when you close the app. You can turn this off in the settings.

<div align="center">
<img src="docs/media/mini-en.webp" width="720" alt="Mini mode, a small window with the guide, over a Hollow Knight picture">
</div>

## Getting started

1. Open the app and press **Use** next to your account, if Steam is installed on that PC. Otherwise, paste your profile URL. To open the settings, click your profile at the top right.
2. If your games don't load, add an API key. The website shows [how to get one step by step](https://vasitos.github.io/AchievementHelper/#api-key).
3. Pick a game and select an achievement to see its guide.

## Privacy

To offer you your account, the app reads only the SteamID, the display name and the last sign-in date from Steam's local files. If Steam doesn't return your data online, it also reads your games, play time and achievements there. The name and picture in the header are the public ones from your profile.

API keys are stored encrypted on your PC. Windows uses DPAPI. Linux uses the desktop keyring (GNOME Keyring or KWallet); without one, the encryption key is kept in a file only your user can read, which protects less.

The app contacts Steam, DuckDuckGo and GitHub (to find and download new versions). To summarize guides, it sends the game name, the achievement and the guide texts to the AI service chosen in the settings, which is Pollinations at first. It does not send your account or profile. With "None", it sends nothing to any AI.

Privacy policies of these services: [Steam](https://store.steampowered.com/privacy_agreement/), [DuckDuckGo](https://duckduckgo.com/privacy), [GitHub](https://docs.github.com/en/site-policy/privacy-policies/github-general-privacy-statement) and [Pollinations](https://pollinations.ai/privacy). If you choose another AI service, its own policy applies.

## Code signing policy

We are applying for free code signing from the SignPath Foundation. **Until the project is accepted, the downloads are not signed.** Signed releases will use:

> Free code signing provided by [SignPath.io](https://about.signpath.io/), certificate by [SignPath Foundation](https://signpath.org/)

- **Committers and reviewers:** the [contributors with write access](https://github.com/Vasitos/AchievementHelper/graphs/contributors). Every change reaches `main` through a reviewed pull request.
- **Approver:** [Daves2126](https://github.com/Daves2126), who approves each signing request by hand.
- **Origin:** only files built from this repository by GitHub Actions are signed.
- **Privacy:** see [Privacy](#privacy).

## Development

You need Windows or Linux and the .NET 11 SDK.

```bash
dotnet run --project src/AchievementHelper            # open the app
dotnet run --project tests/AchievementHelper.Tests    # tests
./scripts/check-linux.sh                              # Linux: publish and open the app (needs Xvfb)
./scripts/package.ps1 -Version 0.0.0                  # Windows: every download (needs Inno Setup 6)
node scripts/check-web.mjs                            # check the website
```

The website is in `docs/web` and needs no build. The full guide for contributors, with the commit format that decides each version, is in [AGENTS.md](AGENTS.md).

---

Released under the [MIT License](LICENSE). Independent project, not affiliated with Valve. Steam is a trademark of Valve Corporation. The demos use a sample account; game names and artwork belong to their owners and are not covered by the license.
