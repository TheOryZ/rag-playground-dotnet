// Model cevabı güvenilmeyen metindir: her şey textContent ile eklenir, innerHTML kullanılmaz.
const form = document.getElementById('ask-form');
const questionBox = document.getElementById('question');
const sendButton = document.getElementById('send');
const resultBox = document.getElementById('result');
const errorBox = document.getElementById('error');

function fill(listId, items) {
  const list = document.getElementById(listId);
  list.replaceChildren();
  for (const item of items) {
    const li = document.createElement('li');
    li.textContent = item;
    list.appendChild(li);
  }
}

form.addEventListener('submit', async (event) => {
  event.preventDefault();
  errorBox.hidden = true;
  resultBox.hidden = true;
  sendButton.disabled = true;
  sendButton.textContent = 'Thinking...';
  try {
    const response = await fetch('/api/ask', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ question: questionBox.value })
    });
    const data = await response.json();
    if (!response.ok) throw new Error(data.error || 'Request failed.');
    document.getElementById('answer').textContent = data.answer;
    document.getElementById('route').textContent = data.route ? '[' + data.route + ']' : '';
    fill('tools', data.toolLines);
    fill('sources', data.sources);
    resultBox.hidden = false;
  } catch (error) {
    errorBox.textContent = error.message;
    errorBox.hidden = false;
  } finally {
    sendButton.disabled = false;
    sendButton.textContent = 'Ask';
  }
});
