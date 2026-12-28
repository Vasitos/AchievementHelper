<div align="center">

<img src="docs/web/assets/icon.png" width="96" alt="Achievement Helperのアイコン">

# Achievement Helper

**足りないSteam実績を、ガイドと並べて。**

[![バージョン](https://img.shields.io/github/v/release/Vasitos/AchievementHelper?label=version&color=ffae1a)](https://github.com/Vasitos/AchievementHelper/releases/latest)
[![Release](https://github.com/Vasitos/AchievementHelper/actions/workflows/release.yml/badge.svg)](https://github.com/Vasitos/AchievementHelper/actions/workflows/release.yml)
[![ライセンス: MIT](https://img.shields.io/badge/license-MIT-66c0f4)](LICENSE)

[English](README.md) · [Español](README.es.md) · **日本語**

[ウェブサイト](https://vasitos.github.io/AchievementHelper/) · [ダウンロード](https://github.com/Vasitos/AchievementHelper/releases/latest) · [不具合を報告](https://github.com/Vasitos/AchievementHelper/issues/new/choose)

</div>

Achievement Helperは、Windows・Linux用の無料アプリです。Steamプロフィールを読み込み、未解除の実績と解除済みの実績を分けて、それぞれの取り方を探します。ガイドには必ず出典リンクが付きます。

<div align="center">
<img src="docs/media/demo-ja.webp" width="960" alt="アプリでHollow Knightを開き、未解除の実績14個の一覧と、そのうち1つのガイドと出典を表示する様子">
</div>

## ダウンロード

| ファイル | 用途 |
| --- | --- |
| [Windowsインストーラー版](https://github.com/Vasitos/AchievementHelper/releases/latest/download/AchievementHelper-Setup-x64.exe) | 普段使い向け。スタートメニューに追加され、管理者権限は不要です。 |
| [Windowsポータブル版](https://github.com/Vasitos/AchievementHelper/releases/latest/download/AchievementHelper-Portable-x64.exe) | インストールせずに使える、1つの`.exe`ファイルです。 |
| [Linux版](https://github.com/Vasitos/AchievementHelper/releases/latest/download/AchievementHelper-Linux-x64.tar.gz) | 実行ファイル1つが入った`.tar.gz`です。 |

.NETのインストールは不要です。

- **Windows：** 64ビット版のWindows 10または11。データは`%LOCALAPPDATA%\AchievementHelper`に保存されます。
- **Linux：** glibcを使うx64環境と、X11またはWayland（XWayland経由）のデスクトップ。`libx11`、`libice`、`libsm`、`fontconfig`、ICUが必要ですが、ほとんどのデスクトップ環境に入っています。データは`~/.local/share/AchievementHelper`に保存されます。

```bash
tar xzf AchievementHelper-Linux-x64.tar.gz
./AchievementHelper
```

> [!NOTE]
> 実行ファイルにはまだ署名がないため、WindowsのSmartScreenが警告を表示することがあります。各リリースの`SHA256SUMS.txt`でダウンロードしたファイルを確認できます。詳しくは[コード署名ポリシー](#コード署名ポリシー)をご覧ください。

## 機能

- **APIキーは必須ではありません。** このPCでSteamのゲームを遊んでいれば、プロフィールが非公開でも、Steam自体のファイルからゲームと実績を読み込みます。Steam Web APIキーは任意で、追加するとライブラリ全体を表示できます（[取得方法](https://vasitos.github.io/AchievementHelper/#api-key)）。
- **実績の整理。** 「未解除」「解除済み」「すべて」のタブに分かれ、進み具合、全体の取得率、絞り込み、並べ替えに対応しています。
- **出典付きガイド。** Steamコミュニティのガイド（アプリの言語と英語）と公開サイトを検索します。
- **ミニモード。** 小さなウィンドウを常に最前面に表示し、60秒ごとに更新できます。
- **ゲームオーバーレイ。** 枠なし・半透明・最前面のウィンドウを移動・サイズ変更・不透明度調整・クリック透過できます（Windowsでは`Ctrl+Alt+O`で表示切替、`Ctrl+Alt+P`でクリック透過）。複数のゲームを開いているときは、最前面にあるアクティブなゲームだけに追従します。排他的フルスクリーンでは表示されないため、ボーダーレスウィンドウを使ってください。
- **収集品チェックリスト（AI任意）。** 収集系実績では、ガイドの出典だけをもとに項目ごとのリンク付きチェックリストを作成し、メインウィンドウとオーバーレイで進み具合を確認できます。Steamに進捗カウンターがある場合はヒントとして表示します。
- **ピン留めとタグ。** 実績を固定し、「取り逃し注意」「マルチプレイ」「DLC」のタグを付けられます。
- **フレンドと比較。** それぞれが解除した実績と、二人とも未解除の実績がわかります。
- **Markdownに書き出し。** 未解除の実績を、ガイドと出典付きで保存します。
- **AI要約（任意）。** 初期設定は、無料でキー不要のPollinationsです。回答はネットワークごとに45秒に1回です。オフにすることも、OpenRouter（無料モデルあり）、OpenAI互換のサービス、Google Gemini、PC上のOllamaに変更することもできます。要約するのは出典に書かれている内容だけで、出典がなければ要約しません。AIは間違えることがあるため、手順は出典で確認してください。
- **日本語、英語、スペイン語。** OSの言語に合わせて表示され、設定で変更できます。
- **自動更新。** 新しいバージョンをダウンロードしてSHA-256を検証し、アプリを閉じるときにインストールします。設定でオフにできます。

<div align="center">
<img src="docs/media/mini-ja.webp" width="720" alt="Hollow Knightの画像の上に、ガイドを表示した小さなミニモードのウィンドウ">
</div>

## はじめに

1. アプリを開きます。PCにSteamが入っていれば、自分のアカウントの横の**使う**を押します。入っていなければ、プロフィールのURLを貼り付けます。設定は、右上のプロフィールを押すと開きます。
2. ゲームが読み込まれない場合は、APIキーを追加します。ウェブサイトで[取得方法を順番に説明しています](https://vasitos.github.io/AchievementHelper/#api-key)。
3. ゲームを選び、実績を選択するとガイドが表示されます。

## プライバシー

アカウントの候補を表示するため、Steamのローカルファイルから、SteamID、表示名、最終サインイン日だけを読み込みます。Steamからオンラインでデータを取得できない場合は、ゲーム、プレイ時間、実績も同じ場所から読み込みます。画面上部の名前と画像は、プロフィールで公開されているものです。

APIキーは暗号化してPC内に保存します。WindowsではDPAPIを使います。Linuxではデスクトップのキーリング（GNOME KeyringまたはKWallet）を使います。キーリングがない場合、暗号化用の鍵は自分のユーザーだけが読めるファイルに保存され、保護は弱くなります。

アプリは、Steam、DuckDuckGo、GitHub（新しいバージョンの確認とダウンロード）に接続します。ガイドを要約するときは、ゲーム名、実績、ガイドの本文を、設定で選んだAIサービス（初期設定はPollinations）に送信します。アカウントやプロフィールは送信しません。「なし」を選ぶと、AIには何も送信しません。

各サービスのプライバシーポリシー：[Steam](https://store.steampowered.com/privacy_agreement/)、[DuckDuckGo](https://duckduckgo.com/privacy)、[GitHub](https://docs.github.com/en/site-policy/privacy-policies/github-general-privacy-statement)、[Pollinations](https://pollinations.ai/privacy)。別のAIサービスを選んだ場合は、そのサービスのポリシーが適用されます。

## コード署名ポリシー

SignPath Foundationの無料コード署名を申請中です。**承認されるまで、ダウンロードファイルに署名はありません。** 署名付きのリリースでは、次のサービスを使います。

> Free code signing provided by [SignPath.io](https://about.signpath.io/), certificate by [SignPath Foundation](https://signpath.org/)

- **コミッターとレビュアー：** [書き込み権限を持つコントリビューター](https://github.com/Vasitos/AchievementHelper/graphs/contributors)。変更はすべて、レビュー済みのプルリクエストを通して`main`に入ります。
- **承認者：** [Daves2126](https://github.com/Daves2126)。署名の申請を1件ずつ手動で承認します。
- **ビルド元：** 署名するのは、このリポジトリからGitHub Actionsでビルドしたファイルだけです。
- **プライバシー：** [プライバシー](#プライバシー)をご覧ください。

## 開発

WindowsまたはLinuxと、.NET 11 SDKが必要です。

```bash
dotnet run --project src/AchievementHelper            # アプリを開く
dotnet run --project tests/AchievementHelper.Tests    # テスト
./scripts/check-linux.sh                              # Linux：発行してアプリを開く（Xvfbが必要）
./scripts/package.ps1 -Version 0.0.0                  # Windows：すべての配布ファイル（Inno Setup 6が必要）
node scripts/check-web.mjs                            # ウェブサイトの確認
```

ウェブサイトは`docs/web`にあり、ビルドは不要です。バージョンを決めるコミットの書式など、開発に参加するための詳しい説明は[AGENTS.md](AGENTS.md)（英語）にあります。

---

[MITライセンス](LICENSE)で公開しています。Valveとは無関係の個人プロジェクトです。SteamはValve Corporationの商標です。デモではサンプルのアカウントを使っています。ゲームの名前と画像の権利は各権利者にあり、このライセンスの対象外です。
