// Fails if the website points at a missing file or anchor, or at a download no release ships.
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

if (errors.length) { console.error(errors.join('\n')); process.exit(1); }
console.log(`Website OK: ${refs.length} references checked.`);
