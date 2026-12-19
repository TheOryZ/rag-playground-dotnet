// Model cevabı güvenilmeyen metindir: her şey textContent ile eklenir, innerHTML kullanılmaz.
// Cevap sunucuda bütünüyle doğrulandıktan (dayanak kontrolü) sonra gelir; burada yalnızca harf harf gösterilir.
const form = document.getElementById('ask-form');
const box = document.getElementById('question');
const send = document.getElementById('send');
const thread = document.getElementById('thread');
const hello = document.getElementById('hello');
const content = document.getElementById('content');

const BOT_ICON = '<svg viewBox="0 0 34 34" aria-hidden="true"><path d="M7 22 L17 8 L27 22 L21 22 L17 16 L13 22 Z" fill="#fff"/></svg>';
let busy = false;
let skipTyping = false;

function el(tag, className, text) {
  const e = document.createElement(tag);
  if (className) e.className = className;
  if (text !== undefined) e.textContent = text;
  return e;
}
const pill = (text, cls) => el('span', 'pill ' + cls, text);

function nearBottom() { return content.scrollHeight - content.scrollTop - content.clientHeight < 140; }
function toBottom() { content.scrollTop = content.scrollHeight; }

function addUser(text) {
  const turn = el('div', 'turn user');
  turn.appendChild(el('div', 'text', text));
  thread.appendChild(turn);
  toBottom();
}

function addBot() {
  const turn = el('div', 'turn bot');
  const avatar = el('div', 'avatar');
  avatar.innerHTML = BOT_ICON;           // sabit, kendi yazdığımız simge; kullanıcı verisi içermez
  const body = el('div', 'body');
  const thinking = el('div', 'thinking');
  thinking.append(el('i'), el('i'), el('i'));
  body.appendChild(thinking);
  turn.append(avatar, body);
  thread.appendChild(turn);
  toBottom();
  return body;
}

function buildMeta(data) {
  const meta = el('div', 'meta');
  const badges = el('div', 'row');
  badges.appendChild(data.grounded ? pill('Grounded in documents', 'ok') : pill('Not found in documents', 'warn'));
  if (data.route) {
    const [where, reason] = data.route.split(': ');
    const local = where === 'local';
    badges.appendChild(pill((local ? 'Local model' : 'Hosted model') + (reason ? ' · ' + reason : ''), local ? 'local' : 'hosted'));
  }
  meta.appendChild(badges);
  if (data.sources && data.sources.length) {
    const row = el('div', 'row');
    row.appendChild(el('span', 'label', 'Sources'));
    for (const s of data.sources) row.appendChild(pill(s, 'source'));
    meta.appendChild(row);
  }
  if (data.toolLines && data.toolLines.length) {
    const details = el('details');
    details.appendChild(el('summary', '', 'Tools used (' + data.toolLines.length + ')'));
    details.appendChild(el('pre', '', data.toolLines.join('\n')));
    meta.appendChild(details);
  }
  return meta;
}

// Harf harf yazar; uzun cevaplarda hız artar (en çok ~4 sn). Gönder düğmesi yazarken "durdur" gibi davranır: tıklayınca kalanı hemen gösterir.
async function typeInto(node, text) {
  node.classList.add('caret');
  const total = text.length;
  const perTick = Math.max(1, Math.ceil(total / 240));
  for (let i = 0; i < total && !skipTyping; i += perTick) {
    node.textContent = text.slice(0, i + perTick);
    if (nearBottom()) toBottom();
    await new Promise((r) => setTimeout(r, 16));
  }
  node.textContent = text;
  node.classList.remove('caret');
}

function setBusy(value) {
  busy = value;
  send.disabled = false;
  send.setAttribute('aria-label', value ? 'Show the full answer' : 'Send');
}

async function ask(question) {
  if (busy) return;
  hello.hidden = true;
  addUser(question);
  const body = addBot();
  setBusy(true);
  skipTyping = false;
  try {
    const response = await fetch('/api/ask', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ question })
    });
    const data = await response.json();
    if (!response.ok) throw new Error(data.error || 'Request failed.');
    const text = el('div', 'text');
    body.replaceChildren(text);
    await typeInto(text, data.answer);
    const meta = buildMeta(data);
    body.appendChild(meta);
    requestAnimationFrame(() => meta.classList.add('show'));
  } catch (error) {
    const text = el('div', 'text', error.message);
    body.replaceChildren(text);
    const meta = el('div', 'meta show');
    const row = el('div', 'row');
    row.appendChild(pill('Error', 'bad'));
    meta.appendChild(row);
    body.appendChild(meta);
  } finally {
    setBusy(false);
    toBottom();
    box.focus();
  }
}

function resize() {
  box.style.height = 'auto';
  box.style.height = Math.min(box.scrollHeight, 144) + 'px';
  box.style.overflowY = box.scrollHeight > 144 ? 'auto' : 'hidden';
}

form.addEventListener('submit', (event) => {
  event.preventDefault();
  if (busy) { skipTyping = true; return; }
  const question = box.value.trim();
  if (!question) return;
  box.value = '';
  resize();
  ask(question);
});

box.addEventListener('keydown', (event) => {
  if (event.key === 'Enter' && !event.shiftKey) { event.preventDefault(); form.requestSubmit(); }
});
box.addEventListener('input', resize);

document.getElementById('suggest').addEventListener('click', (event) => {
  const button = event.target.closest('button[data-q]');
  if (button) ask(button.dataset.q);
});

resize();
box.focus();
