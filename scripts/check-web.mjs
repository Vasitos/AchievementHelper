// Fails if the website has a missing file, anchor, release download or translation.
import { existsSync, readFileSync } from 'node:fs';

const root = 'docs/web/';
const html = readFileSync(root + 'index.html', 'utf8');
const css = readFileSync(root + 'style.css', 'utf8');
const assets = JSON.parse(readFileSync('.releaserc.json', 'utf8'))
  .plugins.flatMap((p) => p[1]?.assets ?? []).map((a) => a.path.split('/').pop());
const packaging = readFileSync('scripts/package.ps1', 'utf8');
const site = 'https://vasitos.github.io/AchievementHelper/';
const errors = [];

const refs = [...html.matchAll(/(?:href|src|content)="([^"]+)"/g), ...css.matchAll(/url\(["']?([^"')]+)/g)]
  .map((m) => m[1].replace(site, './'));
for (const ref of refs) {
  if (/^#[a-z][\w-]*$/.test(ref) && !/^#[\da-f]{6}$/.test(ref)) {
    if (!html.includes(`id="${ref.slice(1)}"`)) errors.push(`missing anchor ${ref}`);
  } else if (ref.includes('/releases/latest/download/')) {
    if (!assets.includes(ref.split('/').pop())) errors.push(`no release asset for ${ref}`);
  } else if (/^\.?\/?[\w/-]+\.(css|js|png|webp|woff2|ico)$/.test(ref) && !existsSync(root + ref)) {
    errors.push(`missing file ${ref}`);
  }
}
for (const name of assets) if (!packaging.includes(name)) errors.push(`package.ps1 does not build ${name}`);
if (!refs.some((r) => r.includes('/releases/latest/download/'))) errors.push('no download links found');

// Every Spanish text on the page and in app.js needs its entry in i18n.js.
const i18n = readFileSync(root + 'i18n.js', 'utf8');
const app = readFileSync(root + 'app.js', 'utf8');
const body = html.replace(/<(script|pre|svg|select data-lang)[^>]*>[\s\S]*?<\/(script|pre|svg|select)>/g, '<x>');
const same = /^([\d.%/]+|\.|Achievement Helper|GitHub|Steam Community|Web|Google Gemini|Ollama|Mini|Auto 60s|macOS|Linux|Vasitos|•+|localhost|Steam|steamcommunity\.com\/dev\/apikey|Configurar Cuenta Steam|Steam Web API Key \(Opcional\)|Conectar y cargar juegos)$/;
const texts = [
  ...[...body.matchAll(/>([^<]+)</g)].map((m) => m[1].trim()),
  ...[...html.matchAll(/(?:aria-label|placeholder)="([^"]+)"/g)].map((m) => m[1]),
  ...[...app.matchAll(/'((?:Próximamente|Por ahora|Ábrela|Achievement Helper es|Página c|Logro d|Conseguiste|Paso|\{n\} de)[^']*)'/g)].map((m) => m[1]),
];
for (const text of new Set(texts)) if (text && !same.test(text) && !i18n.includes(`'${text}': [`)) errors.push(`no translation for "${text}"`);

if (errors.length) { console.error(errors.join('\n')); process.exit(1); }
console.log(`Website OK: ${refs.length} references checked.`);
