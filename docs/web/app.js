// The page works like a Steam library: the list on the left opens one entry at a time.
import { lang, setLang, t, translatePage } from './i18n.js';

const $ = (s) => document.querySelector(s);
const $$ = (s) => [...document.querySelectorAll(s)];

translatePage();
$('[data-lang]').value = lang;
$('[data-lang]').addEventListener('change', (e) => setLang(e.target.value));

/* Download bar */
const COMING = {
  macos: ['Próximamente para macOS', 'Por ahora hay versiones para Windows y Linux.'],
  mobile: ['Ábrela en tu PC', 'Achievement Helper es una app para Windows y Linux.'],
};

function detectOs({ userAgent, userAgentData, maxTouchPoints }) {
  const os = userAgentData?.platform || userAgent;
  if (userAgentData?.mobile || /Android|iPhone|iPad/i.test(os + userAgent)) return 'mobile';
  if (/Mac/i.test(os)) return maxTouchPoints > 1 ? 'mobile' : 'macos'; // iPadOS reports itself as a Mac
  if (/Linux|X11|CrOS|Chrome OS/i.test(os)) return 'linux';
  return 'windows';
}

function setOs(os) {
  $('[data-os]').value = os;
  $('[data-ready]').hidden = os !== 'windows';
  $('[data-ready-linux]').hidden = os !== 'linux';
  $('[data-soon]').hidden = !COMING[os];
  if (COMING[os]) $('[data-soon]').innerHTML = `<b>${t(COMING[os][0])}</b>${t(COMING[os][1])}`;
}
$('[data-os]').addEventListener('change', (e) => setOs(e.target.value));
setOs(detectOs(navigator));

/* Library */
const links = $$('.side li a');
const features = links.filter((a) => a.querySelector('svg'));
const iconOf = (a) => a.querySelector('use').getAttribute('href');
const tile = (icon, on) => `<i class="tile${on ? ' on' : ''}"><svg aria-hidden="true"><use href="${icon}"/></svg></i>`;
const seen = new Set();

function open(id, chosen) {
  const link = links.find((a) => a.hash === `#${id}`);
  if (!link) return;
  for (const a of links) a.toggleAttribute('aria-current', a === link);
  link.setAttribute('aria-current', 'true');
  for (const page of $$('article')) page.classList.toggle('open', page.id === id);
  if (!chosen) return;
  if (matchMedia('(max-width: 860px)').matches) $('.view').scrollIntoView();
  if (features.includes(link) && !seen.has(id)) {
    seen.add(id);
    link.classList.add('done');
    const complete = seen.size === features.length;
    toast(iconOf(link), t(complete ? 'Página completada' : 'Logro desbloqueado'), link.textContent);
    score();
    light(complete ? wall.length : 5);
  }
}

function score() {
  $('[data-count]').textContent = `${seen.size}/${features.length}`;
  $('[data-progress]').value = seen.size;
  if (seen.size) $('[data-summary]').textContent = t(seen.size === features.length ? 'Conseguiste los seis.' : '{n} de 6 conseguidos.').replace('{n}', seen.size);
  $('[data-tiles]').innerHTML = features.map((a) => tile(iconOf(a), seen.has(a.hash.slice(1)))).join('');
}

function toast(icon, label, text) {
  const el = document.createElement('div');
  el.className = 'toast';
  el.innerHTML = `${tile(icon, true)}<span><small>${label}</small><b>${text}</b></span>`;
  $('[data-toasts]').replaceChildren(el);
  setTimeout(() => el.remove(), 3800);
}

document.addEventListener('click', (e) => {
  const link = e.target.closest('.side li a, article a[href^="#"]');
  if (!link || e.ctrlKey || e.metaKey || e.shiftKey) return;
  e.preventDefault();
  if (location.hash !== link.hash) history.pushState(null, '', link.hash);
  open(link.hash.slice(1), true);
});
addEventListener('popstate', () => open(location.hash.slice(1) || 'guias'));

/* API key guide: one step at a time. Without JavaScript every step is shown. */
const steps = $$('[data-demo] > li');
let step = 0;
function showStep(n) {
  step = n;
  steps.forEach((el, i) => { el.hidden = i !== n; });
  $('[data-at]').textContent = t('Paso {n} de 4').replace('{n}', n + 1);
  $('[data-prev]').disabled = n === 0;
  $('[data-next]').disabled = n === steps.length - 1;
}
$('[data-prev]').addEventListener('click', () => showStep(step - 1));
$('[data-next]').addEventListener('click', () => showStep(step + 1));
$('[data-steps]').hidden = false;
showStep(0);

$('[data-search]').addEventListener('input', (e) => {
  const plain = (s) => s.normalize('NFD').replace(/\p{M}/gu, '').toLowerCase();
  const q = plain(e.target.value.trim());
  for (const a of links) a.parentElement.hidden = !plain(a.textContent + $(a.hash).textContent).includes(q);
  $('[data-none]').hidden = links.some((a) => !a.parentElement.hidden);
});

/* Cover art: tiles light up as the page achievements are earned */
const icons = ['cup', 'lock', 'book', 'list', 'users', 'mini', 'file', 'spark'];
$('[data-wall]').innerHTML = Array.from({ length: 80 }, (_, i) =>
  `<i><svg><use href="#i-${icons[(i * 5 + Math.floor(i / 10)) % icons.length]}"/></svg></i>`).join('');
const wall = $$('[data-wall] i');
for (const i of [13, 26, 34, 47, 52, 65]) wall[i].classList.add('lit');
function light(n) {
  wall.filter((t) => !t.classList.contains('lit')).sort(() => Math.random() - 0.5).slice(0, n)
    .forEach((t, i) => setTimeout(() => t.classList.add('lit'), i * 45));
}

score();
const linked = links.some((a) => a.hash === location.hash);
open(linked ? location.hash.slice(1) : 'guias');
document.documentElement.classList.add('js');
if (linked) $('.view').scrollIntoView(); // The app links straight to a guide, below the cover.
