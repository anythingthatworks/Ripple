'use strict';

// The overview: what the program is doing right now. Where frame time goes (reactions by time per second), what changes
// most, the watches, the program's own views ([View] variables), problems, and the other Ripple editors running on this
// machine (a game server's and each client's), linked from the header. Also the command palette (Ctrl+K). Loaded before
// app.js.

const O = { lastRender: 0, peers: [], lastProbe: 0 };

function renderOverview(now = performance.now()) {
  if (S.panel !== 'overview' || !S.graph) return;
  O.lastRender = now;
  const body = $('overview-body');
  const parts = [];

  // Frame time, from the strip's last second.
  const recent = H.frames.slice(-60);
  const avg = recent.length ? recent.reduce((s, f) => s + f.durationMs, 0) / recent.length : 0;
  const worst = recent.length ? Math.max(...recent.map((f) => f.durationMs)) : 0;
  const stats = el('div', 'stats');
  const stat = (label, value, cls = '') => { const s = el('div', `stat ${cls}`); s.append(el('span', 'stat-value', value), el('span', 'stat-label', label)); stats.append(s); };
  stat('frame', H.cursor >= 0 ? String(H.cursor) : '—');
  stat('mode', H.mode);
  stat('avg frame time', `${avg.toFixed(2)} ms`, avg > TARGET_FRAME_MS ? 'bad' : '');
  stat('worst, last second', `${worst.toFixed(2)} ms`, worst > TARGET_FRAME_MS ? 'bad' : '');
  parts.push(stats);

  // Where the time goes: ms per second = runs per second × average ms.
  const reactions = S.graph.nodes.filter((n) => n.graphKind === 'reaction').map((n) => {
    const rate = rateOf(n.id, now), ms = averageMs(n.id) ?? 0;
    return { id: n.id, rate, ms, load: rate * ms };
  });
  const slow = reactions.filter((r) => r.load > 0).sort((a, b) => b.load - a.load).slice(0, 8);
  parts.push(section('Where frame time goes', rankList(slow, (r) => `${r.load.toFixed(1)} ms/s`, (r) => `${formatRate(r.rate)} runs/s × ${r.ms.toFixed(3)} ms`, 'Nothing is running.')));

  const variables = S.graph.nodes.filter((n) => VARIABLE_KINDS.has(n.kind) && !['Time', 'DeltaTime', 'FrameCount', 'Screen'].includes(n.id))
    .map((n) => ({ id: n.id, rate: rateOf(n.id, now) })).filter((v) => v.rate > 0).sort((a, b) => b.rate - a.rate).slice(0, 8);
  parts.push(section('Changing most', rankList(variables, (v) => `${formatRate(v.rate)}/s`, (v) => nodeLabel(S.values[v.id], S.nodes.get(v.id)?.perEntity), 'Nothing is changing.')));

  // Watches.
  const watchBox = el('div', 'watch-list');
  renderWatches(watchBox);
  const watchInput = $('watch-input');
  parts.push(section('Watches', watchInput, watchBox));

  // The program's own views.
  const views = S.graph.nodes.filter((n) => n.view);
  if (views.length) parts.push(section('Views', chips(views.map((n) => n.id), '')));

  // Problems.
  const errors = S.diagnostics.filter((d) => d.severity === 'error');
  const warnings = S.diagnostics.filter((d) => d.severity === 'warning');
  const problems = el('div', 'problems');
  if (!errors.length && !warnings.length) problems.append(el('div', 'muted', 'No problems.'));
  for (const d of [...errors, ...warnings].slice(0, 6)) {
    const row = el('div', `problem ${d.severity}`, `${d.code} ${d.fragment ?? ''}: ${d.message}`);
    row.title = d.message;
    if (d.fragment) row.onclick = () => openFragment(d.fragment, d.line);
    problems.append(row);
  }
  if (errors.length + warnings.length > 6) problems.append(el('div', 'muted', `… ${errors.length + warnings.length - 6} more in the code panel`));
  parts.push(section(`Problems (${errors.length} error${errors.length === 1 ? '' : 's'}, ${warnings.length} warning${warnings.length === 1 ? '' : 's'})`, problems));

  if (O.peers.length) {
    const box = el('div', 'chips');
    for (const p of O.peers) box.append(peerLink(p));
    parts.push(section('Other editors on this machine', box));
  }
  body.replaceChildren(...parts);
}

function rankList(items, value, note, empty) {
  if (!items.length) return el('div', 'muted', empty);
  const list = el('div', 'rank');
  const top = Math.max(...items.map((x) => Number.parseFloat(value(x)) || 0), 1e-9);
  for (const x of items) {
    const row = el('div', 'rank-row');
    const name = el('a', 'rank-name', displayName(x.id));
    name.href = '#';
    name.onclick = (e) => { e.preventDefault(); select(x.id, { openCode: false }); inspect({ kind: isVariable(x.id) ? 'variable' : 'reaction', id: x.id }); };
    const bar = el('span', 'frame-bar');
    const fill = el('span', 'frame-bar-fill');
    fill.style.width = `${Math.max(2, ((Number.parseFloat(value(x)) || 0) / top) * 100)}%`;
    bar.append(fill);
    row.append(name, bar, el('span', 'rank-value mono', value(x)), el('span', 'rank-note muted', note(x)));
    list.append(row);
  }
  return list;
}

function tickOverview(now) {
  if (S.panel === 'overview' && now - O.lastRender > 1000 && !document.querySelector('#overview-body :focus')) {
    renderOverview(now);
    if (now - (O.lastWatchFetch ?? 0) > 3000) { O.lastWatchFetch = now; refreshWatchInfo(); }
  }
  if (now - O.lastProbe > 15000) { O.lastProbe = now; probePeers(); }
}

// ------------------------------------------------------------------ other editors

/** Looks for Ripple editors on nearby ports (a server's on 5050, each client's on 5051, 5052, ...). */
async function probePeers() {
  const own = Number(location.port || 80);
  const ports = [];
  for (let p = 5050; p <= 5059; p++) if (p !== own) ports.push(p);
  const found = await Promise.all(ports.map(async (port) => {
    const ctl = new AbortController();
    const timer = setTimeout(() => ctl.abort(), 800);
    try {
      const r = await fetch(`http://localhost:${port}/api/identity`, { signal: ctl.signal });
      return r.ok ? { ...(await r.json()), port } : null;
    } catch { return null; } finally { clearTimeout(timer); }
  }));
  O.peers = found.filter(Boolean);
  const box = $('peers');
  box.replaceChildren(...O.peers.map(peerLink));
  box.hidden = O.peers.length === 0;
}

function peerLink(p) {
  const a = el('a', 'peer', `${p.program} :${p.port}`);
  a.href = `http://localhost:${p.port}/`;
  a.target = '_blank';
  a.title = `The editor of ${p.program}, on port ${p.port}`;
  return a;
}

// ------------------------------------------------------------------ command palette (Ctrl+K)

function commands() {
  const list = [
    ['Overview', () => switchTab('overview')],
    ['Variables and reactions (list)', () => switchTab('variables')],
    ['Inspector', () => switchTab('inspect')],
    [playing() ? 'Pause (F8)' : 'Play (F8)', togglePlay],
    ['Step forward (F10)', stepForward],
    ['Step back (Shift+F10)', stepBack],
    ['Go live (End)', () => { transport('head'); backToLive(); }],
    ['Oldest frame (Home)', () => transport('oldest')],
    [H.loop ? 'End loop (L)' : 'Loop the saved timeline (L)', toggleLoop],
    ['Slower ([)', () => changeSpeed(1)],
    ['Faster (])', () => changeSpeed(-1)],
    ['Show the whole graph (Clear)', overview],
    ['Insert new code', () => openInsert()],
    [`${S.show.variables ? 'Hide' : 'Show'} variables in the graph`, () => setShow('variables', !S.show.variables)],
    [`${S.show.functions ? 'Hide' : 'Show'} reactions in the graph`, () => setShow('functions', !S.show.functions)],
    ['Add a watch…', () => { switchTab('overview'); setTimeout(() => $('watch-input').focus(), 0); }],
  ];
  if (S.selected) list.push([`Pin or unpin ${displayName(S.selected)} (P)`, () => togglePin(S.selected)]);
  for (const p of O.peers) list.push([`Open the editor of ${p.program} (:${p.port})`, () => window.open(`http://localhost:${p.port}/`, '_blank')]);
  return list.map(([label, run]) => ({ label, run, kind: 'command' }));
}

function paletteItems(query) {
  const q = query.trim().toLowerCase();
  const entity = /^#?(\d+)$/.exec(q);
  const items = [];
  if (entity) items.push({ label: `Inspect entity #${entity[1]}`, kind: 'entity', run: () => inspect({ kind: 'entity', id: Number(entity[1]) }) });
  items.push(...commands().filter((c) => !q || c.label.toLowerCase().includes(q)));
  const kindOf = new Map((S.graph?.fragments ?? []).map((f) => [f.name, f.kind]));
  for (const name of rankByName(query, [...kindOf.keys()], { name: (n) => n, kind: (n) => kindOf.get(n), limit: q ? 30 : 0 })) {
    items.push({ label: name, kind: KIND_LABEL[kindOf.get(name)] || kindOf.get(name) || '', run: () => {
      if (S.nodes.has(name)) { select(name, { openCode: !isVariable(name) }); if (isVariable(name)) inspect({ kind: 'variable', id: name }); }
      else openFragment(name);
    } });
  }
  return items.slice(0, 40);
}

function openPalette() {
  const overlay = $('quick-open');
  const input = $('quick-open-input');
  const list = $('quick-open-list');
  let active = 0;
  input.placeholder = 'Type a command, a name, or #12 for an entity…';
  const show = () => {
    const items = paletteItems(input.value);
    active = Math.min(active, Math.max(0, items.length - 1));
    list.replaceChildren(...items.map((item, i) => {
      const li = el('li', i === active ? 'active' : '');
      li.append(el('span', '', item.label), el('span', 'kind', item.kind));
      li.onmousedown = (e) => { e.preventDefault(); run(item); };
      return li;
    }));
    return items;
  };
  const close = () => { overlay.hidden = true; input.placeholder = 'Go to declaration… (variables, functions, helpers, types)'; };
  const run = (item) => { close(); item.run(); };
  input.value = '';
  overlay.hidden = false;
  input.focus();
  show();
  input.oninput = () => { active = 0; show(); };
  input.onkeydown = (e) => {
    const items = paletteItems(input.value);
    if (e.key === 'Escape') { e.preventDefault(); close(); }
    else if (e.key === 'ArrowDown') { e.preventDefault(); active = Math.min(items.length - 1, active + 1); show(); }
    else if (e.key === 'ArrowUp') { e.preventDefault(); active = Math.max(0, active - 1); show(); }
    else if (e.key === 'Enter' && items[active]) { e.preventDefault(); run(items[active]); }
  };
  overlay.onmousedown = (e) => { if (e.target === overlay) close(); };
}

function initOverview() {
  window.addEventListener('keydown', (e) => {
    if ((e.ctrlKey || e.metaKey) && !e.shiftKey && !e.altKey && e.key.toLowerCase() === 'k') { e.preventDefault(); e.stopPropagation(); openPalette(); }
  }, true);
  $('palette').onclick = openPalette;
  probePeers();
}
