'use strict';

// Watches: a bool expression typed in the overview becomes a fragment of its own, `[Watch] bool WatchN => <expression>;`,
// so it is compiled, shown in the graph with what it reads, and checked like any definition. Live play pauses on the frame a
// watch becomes true (the runtime reports it with the transport status), and the editor says which one. A watch can be
// switched off (its [Watch] attribute is removed, so it stays a plain definition) and on again. Loaded before app.js.

let lastWatchSeen = null;
const watchInfo = new Map(); // name -> { expression, on, hits, version }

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

async function removeWatch(name) {
  try { await api(`/api/fragments/${encodeURIComponent(S.nodes.get(name)?.fragment ?? name)}`, { method: 'DELETE' }); }
  catch (e) { showToast(`Remove ${name}: ${e.message}`); }
}

/** Switches a watch off (a plain definition that pauses nothing) or on again, by editing its [Watch] attribute. */
async function toggleWatch(name, on) {
  const fragment = S.nodes.get(name)?.fragment ?? name;
  try {
    const { text } = await api(`/api/fragments/${encodeURIComponent(fragment)}`);
    const next = on ? text.replace(new RegExp(`(^|\\n)\\s*bool ${name}\\b`), `$1[Watch] bool ${name}`) : text.replace(/\[Watch\]\s*/, '');
    if (next === text) return;
    await api(`/api/fragments/${encodeURIComponent(fragment)}`, { method: 'PUT', body: JSON.stringify({ text: next }) });
  } catch (e) { showToast(`${name}: ${e.message}`); }
}

/** The watches: [Watch] variables, and the editor's own WatchN definitions that are switched off. */
const watchNodes = () => (S.graph?.nodes ?? []).filter((n) => n.watch || (/^Watch\d+$/.test(n.id) && n.type === 'bool' && n.defined));

/** Each watch's expression and how often it has turned true, fetched when the graph changes (and hits now and then). */
async function refreshWatchInfo() {
  for (const n of watchNodes()) {
    const info = watchInfo.get(n.id) ?? {};
    if (info.version !== S.graph.version) {
      try {
        const { text } = await api(`/api/fragments/${encodeURIComponent(n.fragment ?? n.id)}`);
        info.expression = /=>\s*([\s\S]*?);\s*$/.exec(text.trim())?.[1]?.trim() ?? '';
      } catch { info.expression = ''; }
      info.version = S.graph.version;
    }
    try {
      const { changes } = await api(`/api/changes?name=${encodeURIComponent(n.id)}&limit=2000`);
      info.hits = changes.filter((c) => c.value === true).length;
      info.lastHit = [...changes].reverse().find((c) => c.value === true)?.frame ?? null;
    } catch { info.hits = null; }
    watchInfo.set(n.id, info);
  }
}

function renderWatches(box) {
  const watches = watchNodes();
  if (!watches.length) { box.replaceChildren(el('div', 'muted', 'No watches. Type a condition above; live play pauses when it becomes true.')); return; }
  box.replaceChildren(...watches.map((n) => {
    const info = watchInfo.get(n.id) ?? {};
    const row = el('div', 'watch-row' + (n.watch ? '' : ' off'));
    const on = S.values[n.id] === true;
    const state = el('span', 'watch-state' + (on ? ' true' : ''), on ? 'true' : 'false');
    const name = el('a', 'watch-name mono', n.id);
    name.href = '#';
    name.title = 'Inspect it';
    name.onclick = (e) => { e.preventDefault(); select(n.id, { openCode: false }); inspect({ kind: 'variable', id: n.id }); };
    const expr = el('span', 'watch-expr mono', info.expression ?? '');
    const hits = el('span', 'watch-hits muted', info.hits == null ? '' : info.hits === 0 ? 'never true' : `true ${info.hits}× · last f${info.lastHit}`);
    if (info.lastHit != null) { hits.classList.add('clickable'); hits.title = `Go to frame ${info.lastHit}`; hits.onclick = () => seekTo(info.lastHit); }
    const sw = el('button', 'watch-switch', n.watch ? 'on' : 'off');
    sw.title = n.watch ? 'Switch off: it stays, but no longer pauses' : 'Switch on: pause when it becomes true';
    sw.onclick = () => toggleWatch(n.id, !n.watch);
    const x = el('button', 'watch-remove', '✕');
    x.title = `Remove ${n.id}`;
    x.onclick = () => removeWatch(n.id);
    row.append(state, name, expr, hits, sw, x);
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
  if (S.nodes.has(w.name)) { select(w.name, { openCode: false }); inspect({ kind: 'variable', id: w.name }); }
}

function initWatches() {
  const input = $('watch-input');
  input.addEventListener('keydown', (e) => {
    if (e.key !== 'Enter' || !input.value.trim()) return;
    addWatch(input.value.trim());
    input.value = '';
  });
}
