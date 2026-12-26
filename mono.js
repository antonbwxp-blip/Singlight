const find = selector => document.querySelector(selector);
const menu = find('#menu');
const closeMenu = () => menu.setAttribute('aria-expanded','false');
menu.onclick = () => menu.setAttribute('aria-expanded',menu.getAttribute('aria-expanded') !== 'true');
document.addEventListener('click', e => { if (!menu.contains(e.target)) closeMenu() });
document.addEventListener('keydown', e => {
  if (e.key === 'Escape' && menu.getAttribute('aria-expanded') === 'true') {
    closeMenu();
    menu.focus();
  }
});
const art = find('.art'), spin = find('#spin');
function setRotation(on) {
  art.classList.toggle('paused',!on);
  art.classList.toggle('playing',on);
  spin.title = on ? 'Pause record animation' : 'Spin record';
  spin.setAttribute('aria-label',spin.title);
}
const motion = matchMedia('(prefers-reduced-motion: reduce)');
setRotation(!motion.matches);
motion.addEventListener('change', () => setRotation(!motion.matches));
spin.onclick = () => setRotation(art.classList.contains('paused'));
const captions = {
  record: [find('figure img').alt,find('figcaption').textContent],
  lyrics: ['A live lyric sheet in Mono White with controls for the two singers','Drag across the words you want to sing. Assign the replies to the second singer and adjust the text size for practice.'],
  create: ['Create karaoke with an audio drop area and vocal separation settings','Choose a song, set the language, and separate the vocals to make a backing track.']
};
document.querySelectorAll('.switch button').forEach(button => {
  button.onclick = () => {
    const page = button.dataset.page;
    find('.switch [aria-pressed="true"]').setAttribute('aria-pressed','false');
    button.setAttribute('aria-pressed','true');
    find('figure a').href = find('figure img').src = 'mono-' + page + '.png';
    find('figure img').alt = captions[page][0];
    find('figcaption').textContent = captions[page][1];
  };
});
const demo = find('#demo');
function openDemo() {
  demo.showModal();
  demo.scrollTop = 0;
}
document.querySelectorAll('a[href="#learn"]').forEach(link => {
  link.onclick = e => { e.preventDefault(); openDemo() };
});
demo.querySelector('.close').onclick = () => demo.close();
demo.addEventListener('close', () => demo.querySelectorAll('video').forEach(v => v.pause()));
demo.addEventListener('click', e => { if (e.target === demo) demo.close() });
function goToSection() {
  if (location.hash === '#learn') openDemo();
  if (location.hash === '#colors') find('#colors').open = true;
}
goToSection();
window.addEventListener('hashchange',goToSection);
const copy = find('#copy');
copy.onclick = async () => {
  const link = find('.primary').href;
  try {
    await navigator.clipboard.writeText(link);
    copy.textContent = 'Download link copied';
    setTimeout(() => copy.textContent = 'Copy download link for your PC',3000);
  } catch { window.prompt('Copy the Windows download link',link) }
};

const film = find('#film');
const reel = film.querySelector('video');
find('.watch').onclick = event => {
  if (!film.showModal || event.ctrlKey || event.metaKey || event.shiftKey) return;
  event.preventDefault();
  film.showModal();
  reel.currentTime = 0;
  reel.play().catch(() => {});
};
film.querySelector('.close').onclick = () => film.close();
film.addEventListener('click', event => { if (event.target === film) film.close() });
film.addEventListener('close', () => reel.pause());
