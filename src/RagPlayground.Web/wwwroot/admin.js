// Her metin textContent ile eklenir (dosya adları ve belge alıntıları güvenilmeyen veridir). Yazan her istek CSRF başlığını taşır.
const csrf = { 'X-Rag-Admin': '1' };
const el = (id) => document.getElementById(id);

function show(message, isError) {
  const status = el('status');
  status.textContent = message;
  status.className = isError ? 'error' : 'ok';
  status.hidden = !message;
}

async function call(url, options = {}) {
  const response = await fetch(url, { ...options, headers: { ...csrf, ...(options.headers || {}) } });
  const text = await response.text();
  const data = text ? JSON.parse(text) : null;
  return { ok: response.ok, status: response.status, data };
}

function setSignedIn(signedIn) {
  el('login-box').hidden = signedIn;
  el('admin-box').hidden = !signedIn;
}

function describe(outcome) {
  switch (outcome.status) {
    case 'Stored': return `"${outcome.label}" stored (${outcome.chunks} chunks).`;
    case 'Pending': return `"${outcome.label}" looks sensitive. Decide below.`;
    case 'Rejected': return `"${outcome.label}" rejected, nothing stored.`;
    default: return `"${outcome.label}" was NOT stored: ${outcome.reason || 'unknown reason'}`;
  }
}

async function decide(id, decision) {
  const result = await call(`/api/admin/reviews/${id}/decision`, {
    method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ decision })
  });
  show(result.ok ? describe(result.data) : (result.data && result.data.error) || 'The decision failed.', !result.ok);
  await loadPending();
}

function button(text, cls, onClick) {
  const b = document.createElement('button');
  b.type = 'button';
  b.textContent = text;
  if (cls) b.className = cls;
  b.addEventListener('click', onClick);
  return b;
}

async function loadPending() {
  const result = await call('/api/admin/reviews');
  if (result.status === 401) { setSignedIn(false); return; }
  const box = el('pending');
  box.replaceChildren();
  el('pending-empty').hidden = result.data.length > 0;
  for (const review of result.data) {
    const card = document.createElement('div');
    card.className = 'card';
    const title = document.createElement('strong');
    title.textContent = review.label;
    const list = document.createElement('ul');
    for (const signal of review.signals) {
      const li = document.createElement('li');
      li.textContent = `${signal.name}: ${signal.excerpt}`;
      list.appendChild(li);
    }
    card.append(title, list,
      button('Mark confidential and store', '', () => decide(review.id, 'confidential')),
      document.createTextNode(' '),
      button('Store as is', 'secondary', () => decide(review.id, 'asIs')),
      document.createTextNode(' '),
      button('Reject', 'danger', () => decide(review.id, 'reject')));
    box.appendChild(card);
  }
}

el('login-form').addEventListener('submit', async (event) => {
  event.preventDefault();
  const result = await call('/api/admin/login', {
    method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ password: el('password').value })
  });
  el('password').value = '';
  if (!result.ok) { show((result.data && result.data.error) || 'Sign in failed.', true); return; }
  show('', false);
  setSignedIn(true);
  await loadPending();
});

el('upload-form').addEventListener('submit', async (event) => {
  event.preventDefault();
  const file = el('file').files[0];
  if (!file) return;
  const body = new FormData();
  body.append('file', file);
  el('upload-button').disabled = true;
  try {
    const result = await call('/api/admin/documents', { method: 'POST', body });
    if (!result.ok) { show((result.data && result.data.error) || 'The upload failed.', true); return; }
    el('upload-result').textContent = describe(result.data);
    show('', false);
    el('file').value = '';
    await loadPending();
  } finally {
    el('upload-button').disabled = false;
  }
});

el('logout').addEventListener('click', async () => {
  await call('/api/admin/logout', { method: 'POST' });
  setSignedIn(false);
});

(async () => {
  const session = await call('/api/admin/session');
  if (session.status === 503) { show('Admin is disabled: set the environment variable RAG_Admin__Password and restart the server.', true); el('login-box').hidden = true; return; }
  setSignedIn(session.ok);
  if (session.ok) await loadPending();
})();
