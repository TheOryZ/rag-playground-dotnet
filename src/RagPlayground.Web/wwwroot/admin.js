// Her metin textContent ile eklenir (dosya adları ve belge alıntıları güvenilmeyen veridir). Yazan her istek CSRF başlığını taşır.
const csrf = { 'X-Rag-Admin': '1' };
const el = (id) => document.getElementById(id);
const make = (tag, cls, text) => { const e = document.createElement(tag); if (cls) e.className = cls; if (text !== undefined) e.textContent = text; return e; };

function notice(message, kind) {
  const box = el('status');
  box.textContent = message || '';
  box.className = 'notice ' + (kind || 'error');
  box.hidden = !message;
}

async function call(url, options = {}) {
  const response = await fetch(url, { ...options, headers: { ...csrf, ...(options.headers || {}) } });
  const text = await response.text();
  let data = null;
  try { data = text ? JSON.parse(text) : null; } catch { data = null; }
  return { ok: response.ok, status: response.status, data };
}

function showState(state) {            // 'disabled' | 'login' | 'admin'
  el('disabled-box').hidden = state !== 'disabled';
  el('login-box').hidden = state !== 'login';
  el('admin-box').hidden = state !== 'admin';
  el('logout').hidden = state !== 'admin';
  const chip = el('session-chip');
  chip.textContent = state === 'admin' ? 'Signed in' : state === 'disabled' ? 'Admin off' : 'Signed out';
  chip.className = 'chip ' + (state === 'admin' ? 'ok' : state === 'disabled' ? 'bad' : '');
}

function describe(outcome) {
  switch (outcome.status) {
    case 'Stored': return `"${outcome.label}" stored (${outcome.chunks} chunks).`;
    case 'Pending': return `"${outcome.label}" looks sensitive. Decide on the right.`;
    case 'Rejected': return `"${outcome.label}" rejected, nothing stored.`;
    default: return `"${outcome.label}" was NOT stored: ${outcome.reason || 'unknown reason'}`;
  }
}

async function decide(id, decision) {
  const result = await call(`/api/admin/reviews/${id}/decision`, {
    method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ decision })
  });
  if (result.ok) notice(describe(result.data), result.data.status === 'Held' ? 'error' : 'ok');
  else notice((result.data && result.data.error) || 'The decision failed.', 'error');
  await loadPending();
}

function button(text, cls, onClick) {
  const b = make('button', cls, text);
  b.type = 'button';
  b.addEventListener('click', onClick);
  return b;
}

async function loadPending() {
  const result = await call('/api/admin/reviews');
  if (result.status === 401) { showState('login'); return; }
  const list = el('pending');
  list.replaceChildren();
  el('pending-empty').hidden = result.data.length > 0;
  for (const review of result.data) {
    const card = make('div', 'review');
    const head = make('header');
    head.append(make('b', '', review.label), make('span', 'chip warn', 'Needs review'));
    const signals = make('ul', 'signals');
    for (const signal of review.signals) {
      const li = make('li');
      li.append(make('span', 'chip', signal.name), make('code', '', signal.excerpt));
      signals.appendChild(li);
    }
    const actions = make('div', 'actions');
    actions.append(
      button('Mark confidential and store', '', () => decide(review.id, 'confidential')),
      button('Store as is', 'secondary', () => decide(review.id, 'asIs')),
      button('Reject', 'danger', () => decide(review.id, 'reject')));
    card.append(head, signals, actions);
    list.appendChild(card);
  }
}

el('login-form').addEventListener('submit', async (event) => {
  event.preventDefault();
  const result = await call('/api/admin/login', {
    method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ password: el('password').value })
  });
  el('password').value = '';
  if (result.status === 503) { showState('disabled'); return; }
  if (!result.ok) { notice((result.data && result.data.error) || 'Sign in failed.', 'error'); return; }
  notice('', 'ok');
  showState('admin');
  await loadPending();
});

const fileInput = el('file');
const drop = el('drop');
function updatePicked() {
  const f = fileInput.files[0];
  el('picked').textContent = f ? `${f.name} (${(f.size / 1024).toFixed(0)} KB)` : 'No file chosen.';
}
fileInput.addEventListener('change', updatePicked);
for (const name of ['dragenter', 'dragover']) drop.addEventListener(name, (e) => { e.preventDefault(); drop.classList.add('over'); });
for (const name of ['dragleave', 'drop']) drop.addEventListener(name, (e) => { e.preventDefault(); drop.classList.remove('over'); });
drop.addEventListener('drop', (e) => { if (e.dataTransfer.files.length) { fileInput.files = e.dataTransfer.files; updatePicked(); } });

el('upload-form').addEventListener('submit', async (event) => {
  event.preventDefault();
  const file = fileInput.files[0];
  if (!file) return;
  const body = new FormData();
  body.append('file', file);
  el('upload-button').disabled = true;
  el('upload-button').textContent = 'Scanning...';
  try {
    const result = await call('/api/admin/documents', { method: 'POST', body });
    if (!result.ok) { notice((result.data && result.data.error) || 'The upload failed.', 'error'); return; }
    el('upload-result').textContent = describe(result.data);
    notice('', 'ok');
    fileInput.value = '';
    updatePicked();
    await loadPending();
  } finally {
    el('upload-button').disabled = false;
    el('upload-button').textContent = 'Upload and review';
  }
});

el('logout').addEventListener('click', async () => {
  await call('/api/admin/logout', { method: 'POST' });
  showState('login');
});

(async () => {
  const session = await call('/api/admin/session');
  if (session.status === 503) { showState('disabled'); return; }
  showState(session.ok ? 'admin' : 'login');
  if (session.ok) await loadPending();
})();
