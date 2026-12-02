'use strict';

// Watches: a bool expression typed above the list becomes a fragment of its own, `[Watch] bool WatchN => <expression>;`,
// so it is compiled, shown in the graph with what it reads, and checked like any definition. Live play pauses on the frame a
// watch becomes true (the runtime reports it with the transport status), and the editor says which one. Loaded before app.js.

let lastWatchSeen = null;

async function addWatch(expression) {
  const used = new Set((S.graph?.nodes ?? []).map((n) => n.id));
  let n = 1;
  while (used.has(`Watch${n}`)) n++;
  const name = `Watch${n}`;
  const text = `// A watch added in the editor: live play pauses on the frame this becomes true.\n[Watch] bool ${name} => ${expression};\n`;
  try {
    const reply = await api('/api/fragments', { method: 'POST', body: JSON.stringify({ name, text }) });
    const errors = (reply?.diagnostics ?? []).filter((d) => d.severity === 'error' && d.fragment === name);
    if (errors.length) {
      showToast(`${name}: ${errors[0].message}`);
      await api(`/api/fragments/${name}`, { method: 'DELETE' });
      return;
    }
    showToast(`Watching ${name}: ${expression}`);
  } catch (e) { showToast(`Watch: ${e.message}`); }
}

async function removeWatch(node) {
  try { await api(`/api/fragments/${encodeURIComponent(node.fragment)}`, { method: 'DELETE' }); }
  catch (e) { showToast(`Remove ${node.id}: ${e.message}`); }
}

function renderWatches() {
  const list = $('watch-list');
  if (!list || !S.graph) return;
  const watches = S.graph.nodes.filter((n) => n.watch);
  list.replaceChildren(...watches.map((n) => {
    const row = document.createElement('div');
    row.className = 'watch-row';
    const on = S.values[n.id] === true;
    const name = document.createElement('span');
    name.className = 'mono' + (on ? ' watch-on' : '');
    name.textContent = `${n.id} ${on ? '● true' : '○ false'}`;
    name.title = 'Click to see it in the graph';
    name.onclick = () => select(n.id);
    const x = document.createElement('button');
    x.textContent = '✕';
    x.title = `Remove ${n.id}`;
    x.onclick = () => removeWatch(n);
    row.append(name, x);
    return row;
  }));
}

/** From the transport status: a watch that paused live play since the last status. */
function noticeWatch(status) {
  const w = status?.watch;
  if (!w) return;
  const key = `${w.name}@${w.frame}`;
  if (key === lastWatchSeen) return;
  const first = lastWatchSeen === null;
  lastWatchSeen = key;
  if (first && status.mode !== 'paused') return; // an old hit from before this page loaded
  showToast(`Paused: ${w.name} became true at frame ${w.frame}`);
  if (S.nodes.has(w.name)) select(w.name);
}

function initWatches() {
  const input = $('watch-input');
  input.addEventListener('keydown', (e) => {
    if (e.key !== 'Enter' || !input.value.trim()) return;
    addWatch(input.value.trim());
    input.value = '';
  });
}
