// Model cevabı güvenilmeyen metindir: her şey textContent ile eklenir, innerHTML kullanılmaz.
const form = document.getElementById('ask-form');
const box = document.getElementById('question');
const send = document.getElementById('send');
const thread = document.getElementById('thread');
const empty = document.getElementById('empty');
const content = document.getElementById('content');
const count = document.getElementById('count');

function el(tag, className, text) {
  const e = document.createElement(tag);
  if (className) e.className = className;
  if (text !== undefined) e.textContent = text;
  return e;
}

function chip(text, cls) { return el('span', 'chip ' + cls, text); }

function addUser(text) {
  const bubble = el('div', 'bubble');
  bubble.appendChild(el('div', 'text', text));
  const msg = el('div', 'msg user');
  msg.appendChild(bubble);
  thread.appendChild(msg);
  scrollDown();
}

function addAssistant() {
  const bubble = el('div', 'bubble');
  const typing = el('div', 'typing');
  typing.append(el('i'), el('i'), el('i'));
  bubble.appendChild(typing);
  const msg = el('div', 'msg');
  msg.append(el('div', 'avatar', 'KH'), bubble);
  thread.appendChild(msg);
  scrollDown();
  return bubble;
}

function renderAnswer(bubble, data) {
  bubble.replaceChildren(el('div', 'text', data.answer));

  const badges = el('div', 'badges');
  badges.appendChild(data.grounded ? chip('Grounded in documents', 'ok') : chip('Not found in documents', 'warn'));
  if (data.route) {
    const [where, reason] = data.route.split(': ');
    const local = where === 'local';
    badges.appendChild(chip((local ? 'Local model' : 'Hosted model') + (reason ? ' · ' + reason : ''), local ? 'local' : 'hosted'));
  }
  bubble.appendChild(badges);

  if (data.sources && data.sources.length) {
    bubble.appendChild(el('div', 'label', 'Sources'));
    const row = el('div', 'badges');
    for (const s of data.sources) row.appendChild(chip(s, 'source'));
    bubble.appendChild(row);
  }
  if (data.toolLines && data.toolLines.length) {
    const details = el('details');
    details.appendChild(el('summary', '', 'Tools used (' + data.toolLines.length + ')'));
    details.appendChild(el('pre', '', data.toolLines.join('\n')));
    bubble.appendChild(details);
  }
}

function renderError(bubble, message) {
  bubble.replaceChildren(el('div', 'text', message));
  const badges = el("div", "badges");
  badges.appendChild(chip("Error", "bad"));
  bubble.appendChild(badges);
}

function scrollDown() { content.scrollTop = content.scrollHeight; }

async function ask(question) {
  empty.hidden = true;
  addUser(question);
  const bubble = addAssistant();
  send.disabled = true;
  try {
    const response = await fetch('/api/ask', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ question })
    });
    const data = await response.json();
    if (!response.ok) throw new Error(data.error || 'Request failed.');
    renderAnswer(bubble, data);
  } catch (error) {
    renderError(bubble, error.message);
  } finally {
    send.disabled = false;
    scrollDown();
    box.focus();
  }
}

function resize() {
  box.style.height = 'auto';
  box.style.height = Math.min(box.scrollHeight, 144) + 'px';
  box.style.overflowY = box.scrollHeight > 144 ? 'auto' : 'hidden';
  count.textContent = box.value.length + ' / 2000';
}

form.addEventListener('submit', (event) => {
  event.preventDefault();
  const question = box.value.trim();
  if (!question || send.disabled) return;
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
