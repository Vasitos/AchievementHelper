// Spanish is the source text in index.html and app.js. Each entry is: Spanish: [English, Japanese].
const TEXT = {
  // Page and head
  'Achievement Helper: tus logros de Steam pendientes, con guía': ['Achievement Helper: your missing Steam achievements, with a guide', 'Achievement Helper：Steamの未解除実績をガイド付きで'],
  'App gratuita para Windows y Linux que separa los logros de Steam que te faltan y busca una guía para cada uno, con enlaces a sus fuentes.': ['Free Windows and Linux app that separates the Steam achievements you are missing and finds a guide for each one, with links to its sources.', 'Steamの未解除実績を整理し、出典リンク付きのガイドを探す無料のWindows・Linuxアプリ。'],
  'Saltar al contenido': ['Skip to content', '本文へ移動'],
  'Proyecto': ['Project', 'プロジェクト'],
  'Versiones': ['Releases', 'リリース'],
  'Informar de un fallo': ['Report a bug', '不具合を報告'],
  'Idioma de la página': ['Page language', 'ページの言語'],

  // List
  'Biblioteca': ['Library', 'ライブラリ'],
  'Buscar en esta página': ['Search this page', 'ページ内を検索'],
  'Funciones': ['Features', '機能'],
  'Guías con fuentes': ['Guides with sources', '出典付きガイド'],
  'Logros faltantes': ['Missing achievements', '未解除の実績'],
  'Modo Mini': ['Mini mode', 'ミニモード'],
  'Comparar con un amigo': ['Compare with a friend', 'フレンドと比較'],
  'Exportar a Markdown': ['Export to Markdown', 'Markdownに書き出し'],
  'Resumen con IA': ['AI summary', 'AI要約'],
  'Ayuda': ['Help', 'ヘルプ'],
  'Primeros pasos': ['Getting started', 'はじめに'],
  'Instalador o portable': ['Installer or portable', 'インストーラー版とポータブル版'],
  'El aviso de Windows': ['The Windows warning', 'Windowsの警告について'],
  'Dónde quedan tus claves': ['Where your keys are kept', 'キーの保存場所'],
  'Nada coincide con la búsqueda.': ['Nothing matches your search.', '一致する項目がありません。'],

  // Cover and install bar
  'Los logros que te faltan, con su guía al lado': ['The achievements you are missing, with the guide beside them', '足りない実績を、ガイドと並べて'],
  'Lee tu perfil de Steam, separa los logros pendientes y busca cómo conseguir cada uno.': ['It reads your Steam profile, separates what is left to unlock and finds out how to get each one.', 'Steamプロフィールを読み込み、未解除の実績を整理して、それぞれの取り方を探します。'],
  'Instalar': ['Install', 'インストール'],
  'Descargar portable': ['Download portable', 'ポータブル版'],
  'Descargar': ['Download', 'ダウンロード'],
  'Precio': ['Price', '価格'],
  'Gratis': ['Free', '無料'],
  'API key': ['API key', 'APIキー'],
  'Opcional': ['Optional', '任意'],
  'Idioma de la app': ['App language', 'アプリの言語'],
  'Español, inglés y japonés': ['Spanish, English and Japanese', 'スペイン語、英語、日本語'],
  'Sistema': ['System', 'OS'],
  'Windows 10 y 11': ['Windows 10 and 11', 'Windows 10 / 11'],
  'Móvil': ['Mobile', 'モバイル'],
  'Próximamente para macOS': ['Coming soon to macOS', 'macOS版は近日公開'],
  'Por ahora hay versiones para Windows y Linux.': ['Windows and Linux versions are available for now.', '現在はWindows版とLinux版があります。'],
  'Ábrela en tu PC': ['Open it on your PC', 'PCで開いてください'],
  'Achievement Helper es una app para Windows y Linux.': ['Achievement Helper is a Windows and Linux app.', 'Achievement HelperはWindows・Linux用アプリです。'],

  // Guides
  'Cada logro, con sus pasos y sus fuentes': ['Every achievement, with its steps and sources', '実績ごとに手順と出典を表示'],
  'La app busca en las guías de Steam Community, en tu idioma y en inglés, y en webs públicas. Te muestra los pasos y el enlace de donde salieron.': ['The app searches Steam Community guides, in your language and in English, and public websites. It shows you the steps and a link to where they came from.', 'Steamコミュニティのガイド（選んだ言語と英語）と公開サイトを検索し、手順と元のリンクを表示します。'],
  'Si no basta, abre búsquedas ya preparadas en YouTube y SteamHunters.': ['If that is not enough, open ready-made searches on YouTube and SteamHunters.', '足りないときは、YouTubeやSteamHuntersの検索をすぐに開けます。'],
  'Leyenda oculta': ['Hidden legend', '隠された伝説'],
  '4.2% de los jugadores': ['4.2% of players', 'プレイヤーの4.2%'],
  'Cómo conseguirlo': ['How to get it', '取り方'],
  'Ve al templo norte.': ['Go to the northern temple.', '北の神殿へ行く。'],
  'Derrota al jefe sin usar pociones.': ['Beat the boss without using potions.', 'ポーションを使わずにボスを倒す。'],
  'Fuentes': ['Sources', '出典'],
  'Guía de logros': ['Achievement guide', '実績ガイド'],
  'Wiki pública': ['Public wiki', '公開Wiki'],

  // Missing achievements
  'Primero lo que te falta': ['What you are missing comes first', '足りないものから先に'],
  'Los logros se separan en faltantes, desbloqueados y todos. Ordénalos por rareza para empezar por los fáciles o ir directo a los raros.': ['Achievements are split into missing, unlocked and all. Sort them by rarity to start with the easy ones or go straight for the rare ones.', '実績は「未解除」「解除済み」「すべて」に分かれます。レア度で並べ替えて、簡単なものからでも、レアなものからでも始められます。'],
  'Fija los importantes y márcalos como perdibles, multijugador o DLC.': ['Pin the important ones and tag them as missable, multiplayer or DLC.', '大事な実績は固定し、「取り逃し注意」「マルチプレイ」「DLC」のタグを付けられます。'],
  'Faltantes (11)': ['Missing (11)', '未解除 (11)'],
  'Desbloqueados (31)': ['Unlocked (31)', '解除済み (31)'],
  'Todos (42)': ['All (42)', 'すべて (42)'],
  'Coleccionista': ['Collector', 'コレクター'],
  'Reúne todas las reliquias': ['Gather every relic', 'すべての遺物を集める'],
  'Sin dejar rastro': ['Without a trace', '痕跡を残さず'],
  'Perdible': ['Missable', '取り逃し注意'],
  'Raro, oculto': ['Rare, hidden', 'レア、隠し'],

  // Mini mode
  'Una ventana pequeña mientras juegas': ['A small window while you play', 'プレイ中は小さなウィンドウで'],
  'El modo Mini oculta la lista de juegos. Con Flotante, la ventana se queda siempre encima.': ['Mini mode hides the game list. With On top enabled, the window always stays on top.', 'ミニモードではゲーム一覧を隠します。「最前面」をオンにすると、常に手前に表示されます。'],
  'Con Auto 60s, los logros se actualizan solos cada minuto.': ['With Auto 60s, achievements refresh by themselves every minute.', '「自動60秒」をオンにすると、実績が1分ごとに自動で更新されます。'],
  'Compatible con OpenAI': ['OpenAI-compatible', 'OpenAI互換'],
  'Viene con Pollinations. Puedes poner otro': ['Comes with Pollinations. You can use another', '初期設定はPollinations。変更できます'],
  'Mini': ['Mini', 'ミニ'],
  'Auto 60s': ['Auto 60s', '自動60秒'],
  'Con tu clave. Tiene modelos gratis': ['With your key. It has free models', '自分のキーを使用。無料モデルあり'],
  'Cuenta de Steam': ['Steam account', 'Steamアカウント'],
  'Steam Web API Key (Opcional)': ['Steam Web API key (optional)', 'Steam Web APIキー（任意）'],
  'Conectar y cargar juegos': ['Connect and load games', '接続してゲームを読み込む'],
  'La app se actualiza sola: descarga la versión nueva, la comprueba y la instala al cerrarla. Puedes desactivarlo en los ajustes, que se abren al pulsar tu perfil.': ['The app updates itself: it downloads the new version, checks it and installs it when you close the app. You can turn this off in the settings, which open when you press your profile.', 'アプリは自動で更新されます。新しいバージョンをダウンロードして検証し、アプリを閉じるときにインストールします。プロフィールを押すと開く設定でオフにできます。'],
  'Flotante': ['On top', '最前面'],
  'Primer paso': ['First step', '最初の一歩'],
  'Desbloqueado': ['Unlocked', '解除済み'],
  'Faltante': ['Missing', '未解除'],

  // Friends
  'Mira qué les falta a los dos': ['See what you are both missing', '二人とも未解除の実績を確認'],
  'Pega el perfil de un amigo y compara el mismo juego logro por logro.': ['Paste a friend’s profile and compare the same game, achievement by achievement.', 'フレンドのプロフィールを貼り付けて、同じゲームの実績を一つずつ比べられます。'],
  'La app cuenta cuántos les faltan a ambos, para que los busquen juntos.': ['The app counts how many you both lack, so you can hunt them together.', '二人とも未解除の数を表示するので、一緒に狙えます。'],
  'Faltan a ambos: 1': ['Missing for both: 1', '二人とも未解除：1'],
  'Logro': ['Achievement', '実績'],
  'Tú': ['You', 'あなた'],
  'Amigo': ['Friend', 'フレンド'],
  'Sí': ['Yes', '済'],
  'No': ['No', '未'],

  // Export
  'Tu lista pendiente, en un archivo': ['Your to-do list, in one file', '未解除リストを1つのファイルに'],
  'Exporta los logros que te faltan a Markdown, con su rareza, su guía y sus fuentes.': ['Export the achievements you are missing to Markdown, with their rarity, guide and sources.', '未解除の実績を、レア度、ガイド、出典と一緒にMarkdownで書き出します。'],
  'Ábrelo en Obsidian, GitHub o cualquier editor de texto.': ['Open it in Obsidian, GitHub or any text editor.', 'Obsidian、GitHub、または好きなテキストエディターで開けます。'],
  'Ejemplo de archivo exportado': ['Example of an exported file', '書き出したファイルの例'],

  // AI
  'La IA viene lista y la quitas cuando quieras': ['AI is ready to use, and you can turn it off', 'AIはすぐ使えて、いつでもオフにできる'],
  'Las guías se resumen con Pollinations, gratis y sin clave, con una respuesta cada 45 segundos. Recibe el juego, el logro y los textos de la guía.': ['Guides are summarised with Pollinations, free and without a key, one answer every 45 seconds. It receives the game, the achievement and the text of the guide.', 'ガイドはPollinationsで要約します。無料でキー不要、回答は45秒に1回です。ゲーム、実績、ガイドの本文が送信されます。'],
  'Puedes cambiarlo por OpenRouter, Google Gemini, Ollama en tu PC o cualquier servicio compatible con OpenAI.': ['You can switch to OpenRouter, Google Gemini, Ollama on your PC or any OpenAI-compatible service.', 'OpenRouter、Google Gemini、PC上のOllama、またはOpenAI互換のサービスに変更できます。'],
  'El resumen conserva los enlaces a las fuentes. Sin IA, la app funciona igual.': ['The summary keeps the source links. The app works just as well without AI.', '要約にも出典リンクが残ります。AIなしでもアプリは同じように使えます。'],
  'Sin IA': ['No AI', 'AIなし'],
  'Los pasos tal como están en la guía': ['The steps as written in the guide', 'ガイドの手順をそのまま表示'],
  'Con tu clave de Google AI Studio': ['With your Google AI Studio key', 'Google AI Studioのキーを使用'],
  'El modelo se ejecuta en tu equipo': ['The model runs on your computer', 'モデルは自分のPCで動作'],

  // Help
  'Abre la app y elige tu cuenta de Steam. Si no aparece, pulsa «Conectar cuenta», arriba a la derecha, y pega la URL de tu perfil.': ['Open the app and choose your Steam account. If it is not listed, press “Connect account” at the top right and paste your profile URL.', 'アプリを開いてSteamアカウントを選びます。表示されない場合は、右上の「アカウントを接続」を押してプロフィールのURLを貼り付けます。'],
  'Si tus juegos no cargan, añade una': ['If your games do not load, add a', 'ゲームが読み込まれない場合は、次を追加します：'],
  'API key de Steam': ['Steam API key', 'Steam APIキー'],
  'Elige un juego y selecciona un logro para ver su guía.': ['Choose a game and select an achievement to see its guide.', 'ゲームを選び、実績を選択するとガイドが表示されます。'],
  'Todas las descargas incluyen la misma app y no necesitan que instales .NET.': ['Every download contains the same app, and none needs you to install .NET.', 'どのダウンロードも中身は同じアプリで、.NETのインストールは不要です。'],
  'El instalador crea accesos en el menú Inicio y no pide permisos de administrador. El portable es un solo archivo que ejecutas donde quieras.': ['The installer adds a Start menu shortcut and does not ask for administrator rights. The portable version is a single file you can run from anywhere.', 'インストーラー版はスタートメニューに追加され、管理者権限は不要です。ポータブル版は1つのファイルで、どこからでも実行できます。'],
  'En Linux, extrae el archivo .tar.gz y abre AchievementHelper. Necesita un PC de 64 bits con escritorio.': ['On Linux, extract the .tar.gz file and open AchievementHelper. It needs a 64-bit PC with a desktop.', 'Linuxでは、.tar.gzファイルを展開してAchievementHelperを開きます。デスクトップ環境のある64ビットPCが必要です。'],
  'El ejecutable aún no está firmado, así que SmartScreen puede avisarte la primera vez. Quién lo firmará y cómo:': ['The executable is not signed yet, so SmartScreen may warn you the first time. Who will sign it, and how:', '実行ファイルにはまだ署名がないため、初回にSmartScreenの警告が出ることがあります。署名の担当者と方法：'],
  'política de firma del código': ['code signing policy', 'コード署名ポリシー（Code signing policy）'],
  'Puedes comparar la descarga con el archivo SHA256SUMS.txt de': ['You can check your download against the SHA256SUMS.txt file in', 'ダウンロードしたファイルは、SHA256SUMS.txtと照合できます：'],
  'la última versión': ['the latest release', '最新リリース'],
  'En tu PC, cifradas. Windows usa su protección de datos y Linux, el llavero del escritorio o, si no hay, un archivo que solo tu usuario puede leer. Todas las claves son opcionales.': ['On your PC, encrypted. Windows uses its data protection. Linux uses the desktop keyring or, without one, a file that only your user can read. Every key is optional.', 'PC内に暗号化して保存されます。Windowsではデータ保護機能、Linuxではデスクトップのキーリングを使い、キーリングがない場合は自分のユーザーだけが読めるファイルを使います。キーはすべて任意です。'],

  // API key guide
  'Obtener la API key': ['Get the API key', 'APIキーの取得'],
  'Cómo obtener tu API key de Steam': ['How to get your Steam API key', 'Steam APIキーの取得方法'],
  'La necesitas si la app no puede cargar tus juegos. Es gratis y se saca una sola vez.': ['You need it if the app cannot load your games. It is free and you only do this once.', 'アプリがゲームを読み込めないときに必要です。無料で、取得は一度だけです。'],
  'Entra con tu cuenta': ['Sign in with your account', 'アカウントでサインイン'],
  'Abre la página de claves de Steam e inicia sesión. Comprueba que la dirección empieza por steamcommunity.com.': ['Open the Steam key page and sign in. Check that the address starts with steamcommunity.com.', 'Steamのキーのページを開いてサインインします。アドレスがsteamcommunity.comで始まることを確認してください。'],
  'Escribe un nombre de dominio': ['Type a domain name', 'ドメイン名を入力'],
  'Steam lo pide aunque no tengas web. Escribe localhost, acepta los términos y pulsa «Registrar».': ['Steam asks for one even if you have no website. Type localhost, accept the terms and press “Register”.', 'ウェブサイトがなくても入力が必要です。localhostと入力し、規約に同意して「登録」を押します。'],
  'Confirma en tu móvil': ['Confirm on your phone', 'スマートフォンで確認'],
  'Si usas la app de Steam en el móvil, puede pedirte que confirmes la clave ahí.': ['If you use the Steam mobile app, it may ask you to confirm the key there.', 'Steamモバイルアプリを使っている場合、アプリでキーの確認を求められることがあります。'],
  'Copia la clave y pégala en la app': ['Copy the key and paste it in the app', 'キーをコピーしてアプリに貼り付け'],
  'En la app, pulsa tu perfil, arriba a la derecha. Pega la clave y pulsa «Conectar y cargar juegos».': ['In the app, press your profile at the top right. Paste the key and press “Connect and load games”.', 'アプリで右上のプロフィールを押します。キーを貼り付けて「接続してゲームを読み込む」を押します。'],
  'Iniciar sesión': ['Sign in', 'サインイン'],
  'Nombre de cuenta': ['Account name', 'アカウント名'],
  'tu_cuenta': ['your_account', 'your_account'],
  'Contraseña': ['Password', 'パスワード'],
  'Registrar una clave de API web': ['Register a Web API key', 'Web APIキーを登録'],
  'Nombre de dominio': ['Domain name', 'ドメイン名'],
  'Acepto los términos de uso': ['I agree to the terms of use', '利用規約に同意する'],
  'Registrar': ['Register', '登録'],
  '¿Crear una clave de API?': ['Create an API key?', 'APIキーを作成しますか？'],
  'Confirma solo si la acabas de pedir tú.': ['Only confirm if you have just asked for it.', '自分で申請した場合だけ確認してください。'],
  'Confirmar': ['Confirm', '確認'],
  'Anterior': ['Back', '戻る'],
  'Siguiente': ['Next', '次へ'],
  'Paso {n} de 4': ['Step {n} of 4', 'ステップ {n} / 4'],
  'Abrir la página de claves de Steam': ['Open the Steam key page', 'Steamのキーのページを開く'],
  'Los dibujos son un ejemplo: la página de Steam puede verse distinta. Steam puede no dar claves a cuentas que aún no han gastado 5 USD en la tienda.': ['The drawings are an example: the Steam page may look different. Steam may not give keys to accounts that have not yet spent 5 USD in the store.', '図は一例で、実際のSteamのページとは異なる場合があります。ストアでの購入額が5米ドル未満のアカウントは、キーを取得できないことがあります。'],
  'No compartas la clave con nadie. La app la guarda cifrada en tu PC.': ['Do not share the key with anyone. The app keeps it encrypted on your PC.', 'キーは誰にも教えないでください。アプリはPC内に暗号化して保存します。'],

  // Page achievements
  'Logros de esta página': ['Achievements on this page', 'このページの実績'],
  'Abre las seis funciones para conseguirlos.': ['Open all six features to unlock them.', '6つの機能をすべて開くと解除されます。'],
  'Logros conseguidos': ['Achievements unlocked', '解除した実績'],
  'Conseguiste los seis.': ['You unlocked all six.', '6つすべて解除しました。'],
  '{n} de 6 conseguidos.': ['{n} of 6 unlocked.', '6つ中{n}つ解除。'],
  'Logro desbloqueado': ['Achievement unlocked', '実績を解除'],
  'Página completada': ['Page completed', 'ページをコンプリート'],
  'Proyecto independiente, sin relación con Valve. Steam es una marca de Valve Corporation.': ['Independent project, not affiliated with Valve. Steam is a trademark of Valve Corporation.', 'Valveとは無関係の個人プロジェクトです。SteamはValve Corporationの商標です。'],
  'Hecho con': ['Made with', 'Made with'],
  'por': ['by', 'by'],
};

const LANGS = ['es', 'en', 'ja'];
let saved = null;
try { saved = localStorage.getItem('lang'); } catch { /* storage blocked: detect every time */ }

/** The saved choice, then the first supported browser language, then English. */
export const lang = LANGS.includes(saved) ? saved
  : (navigator.languages ?? [navigator.language]).map((l) => l.slice(0, 2).toLowerCase()).find((l) => LANGS.includes(l)) ?? 'en';

export const t = (es) => (lang === 'es' ? es : TEXT[es]?.[LANGS.indexOf(lang) - 1] ?? es);

export function setLang(value) {
  try { localStorage.setItem('lang', value); } catch { /* the choice lasts until reload */ }
  location.reload();
}

export function translatePage() {
  document.documentElement.lang = lang;
  // The head is in English for search engines and link previews, which do not run this script.
  for (const el of document.head.querySelectorAll('[data-es]')) {
    if (el.tagName === 'TITLE') el.textContent = el.dataset.es;
    else el.setAttribute('content', el.dataset.es);
  }
  if (lang === 'es') return;
  const walker = document.createTreeWalker(document.documentElement, NodeFilter.SHOW_TEXT);
  while (walker.nextNode()) {
    const node = walker.currentNode;
    const text = node.data.trim();
    // The exported file is an example of the app in Spanish.
    if (text && !node.parentElement.closest('pre, script, [data-lang]')) node.data = node.data.replace(text, () => t(text));
  }
  for (const attr of ['placeholder', 'aria-label', 'content']) {
    for (const el of document.querySelectorAll(`[${attr}]`)) el.setAttribute(attr, t(el.getAttribute(attr)));
  }
}
