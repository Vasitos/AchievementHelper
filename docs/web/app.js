// The page is its own demo game: six achievements, each unlocked by using the site.
const $ = (s) => document.querySelector(s);
const achievements = [
  { id: 'visit', icon: 'flag', name: 'Primer contacto', desc: 'Empieza a recorrer la página.', steps: ['Baja un poco. Ya está.'] },
  { id: 'tab', icon: 'check', name: 'Lo hecho, hecho está', desc: 'Revisa lo que ya conseguiste.', steps: ['Mira las pestañas sobre la lista.', 'Pulsa «Desbloqueados».'] },
  { id: 'pin', icon: 'pin', name: 'Prioridades', desc: 'Fija un logro en la lista.', steps: ['Elige cualquier logro.', 'Pulsa «Fijar» en su guía. Pasará al principio de la lista.'] },
  { id: 'mini', icon: 'mini', name: 'Ventana pequeña', desc: 'Activa el modo Mini.', steps: ['Busca el botón «Mini» en la barra de la ventana.', 'Púlsalo. En la app sirve para jugar con la guía al lado.'] },
  { id: 'end', icon: 'down', name: 'Hasta el fondo', desc: 'Llega a la zona de descarga.', steps: ['Baja hasta el final de la página.', 'Los botones de descarga te esperan ahí.'] },
  { id: 'secret', icon: 'lock', name: 'Tocar el trofeo', desc: 'Logro oculto. Consulta la guía.', hidden: true, steps: ['Baja hasta el pie de página.', 'Pulsa el trofeo.'] },
];
const COMING = {
  macos: ['Próximamente para macOS', 'Por ahora solo hay versión para Windows.'],
  linux: ['Próximamente para Linux', 'Por ahora solo hay versión para Windows.'],
  mobile: ['Ábrela en tu PC', 'Achievement Helper es una app para Windows.'],
};

function detectOs({ userAgent, userAgentData, maxTouchPoints }) {
  const os = userAgentData?.platform || userAgent;
  if (userAgentData?.mobile || /Android|iPhone|iPad/i.test(os + userAgent)) return 'mobile';
  if (/Mac/i.test(os)) return maxTouchPoints > 1 ? 'mobile' : 'macos'; // iPadOS reports itself as a Mac
  if (/Linux|X11|CrOS|Chrome OS/i.test(os)) return 'linux';
  return 'windows';
}

function setOs(os) {
  for (const dl of document.querySelectorAll('[data-dl]')) {
    dl.querySelector('[data-os]').value = os;
    dl.querySelector('[data-ready]').hidden = os !== 'windows';
    const soon = dl.querySelector('[data-soon]');
    soon.hidden = os === 'windows';
    if (os !== 'windows') soon.innerHTML = `<b>${COMING[os][0]}</b> ${COMING[os][1]}`;
  }
}

const unlocked = new Set();
const pinned = new Set();
let tab = 'missing';
let current = 'tab';

const icon = (name) => `<svg aria-hidden="true"><use href="#i-${name}"/></svg>`;
const inTab = (a) => tab === 'all' || unlocked.has(a.id) === (tab === 'unlocked');

function render() {
  const n = unlocked.size;
  const total = achievements.length;
  $('[data-count]').textContent = `${n}/${total}`;
  $('[data-summary]').textContent = n === total ? 'Los 6 conseguidos: 100 %' : `${n} de ${total} conseguidos`;
  $('[data-progress]').value = n;
  for (const b of document.querySelectorAll('[data-tab]')) {
    b.setAttribute('aria-pressed', b.dataset.tab === tab);
    b.querySelector('i').textContent = { missing: total - n, unlocked: n, all: total }[b.dataset.tab];
  }

  const focused = document.activeElement?.dataset?.id;
  const shown = achievements.filter(inTab).sort((a, b) => pinned.has(b.id) - pinned.has(a.id));
  $('[data-list]').innerHTML = shown.map((a) => `
    <li><button type="button" class="ach ${unlocked.has(a.id) ? 'is-done' : ''}" data-id="${a.id}" aria-current="${a.id === current}">
      <span class="ico">${icon(a.icon)}</span>
      <span><b>${a.name}</b><small>${pinned.has(a.id) ? 'Fijado. ' : ''}${a.desc}</small></span>
      <span class="state">${unlocked.has(a.id) ? 'CONSEGUIDO' : a.hidden ? 'OCULTO' : 'FALTANTE'}</span>
    </button></li>`).join('') || `<li class="empty">${tab === 'missing' ? 'No te falta ninguno.' : 'Aún no hay ninguno.'}</li>`;
  if (focused) $(`[data-id="${focused}"]`)?.focus({ preventScroll: true });
}

function renderGuide() {
  const a = achievements.find((x) => x.id === current);
  $('[data-guide]').innerHTML = `
    <h3>${a.name}</h3><p>${a.desc}</p>
    <button type="button" class="pin" data-pin aria-pressed="${pinned.has(a.id)}">${icon('pin')}Fijar</button>
    <h4>Cómo conseguirlo</h4><ol>${a.steps.map((s) => `<li>${s}</li>`).join('')}</ol>
    <h4>Fuente</h4>
    <a class="link" href="https://github.com/Vasitos/AchievementHelper/blob/main/docs/web/app.js">El código de esta página${icon('out')}</a>`;
}

function unlock(id) {
  if (unlocked.has(id)) return;
  unlocked.add(id);
  const a = achievements.find((x) => x.id === id);
  toast(a.icon, 'Logro desbloqueado', a.name);
  render();
  if (unlocked.size === achievements.length) setTimeout(celebrate, 900);
}

function toast(iconName, label, text) {
  const el = document.createElement('div');
  el.className = 'toast';
  el.innerHTML = `<span class="ico">${icon(iconName)}</span><span><small>${label}</small><b>${text}</b></span>`;
  const box = $('[data-toasts]');
  if (box.children.length > 1) box.firstChild.remove();
  box.append(el);
  setTimeout(() => el.remove(), 4500);
}

function celebrate() {
  toast('flag', 'Juego completado', 'Esta página, al 100 %');
  if (matchMedia('(prefers-reduced-motion: reduce)').matches) return;
  for (let i = 0; i < 70; i++) {
    const bit = document.createElement('i');
    bit.className = 'bit';
    bit.style.cssText = `left:${Math.random() * 100}vw;top:-20px;background:${['#ffae1a', '#fff', '#66c0f4'][i % 3]}`;
    document.body.append(bit);
    bit.animate(
      [{ transform: 'none' }, { transform: `translate(${Math.random() * 200 - 100}px, 110vh) rotate(${Math.random() * 1080}deg)` }],
      { duration: 1800 + Math.random() * 1600, delay: Math.random() * 500, easing: 'cubic-bezier(.3,.1,.7,1)', fill: 'backwards' },
    ).onfinish = () => bit.remove();
  }
}

document.addEventListener('click', (e) => {
  const t = e.target.closest('[data-tab], [data-id], [data-pin], [data-mini], [data-trophy]');
  if (!t) return;
  if (t.dataset.tab) {
    tab = t.dataset.tab;
    render();
    if (tab === 'unlocked') unlock('tab');
  } else if (t.dataset.id) {
    current = t.dataset.id;
    render();
    renderGuide();
  } else if ('pin' in t.dataset) {
    const on = !pinned.has(current);
    pinned[on ? 'add' : 'delete'](current);
    t.setAttribute('aria-pressed', on);
    render();
    if (on) unlock('pin');
  } else if ('mini' in t.dataset) {
    const on = $('[data-win]').classList.toggle('is-mini');
    t.setAttribute('aria-pressed', on);
    if (on) unlock('mini');
  } else {
    unlock('secret');
  }
});

document.addEventListener('change', (e) => { if (e.target.matches('[data-os]')) setOs(e.target.value); });
setOs(detectOs(navigator));

new IntersectionObserver(([entry], io) => {
  if (entry.isIntersecting) { unlock('end'); io.disconnect(); }
}, { threshold: 0.4 }).observe($('#descargar'));

render();
renderGuide();
addEventListener('scroll', () => unlock('visit'), { once: true, passive: true });
