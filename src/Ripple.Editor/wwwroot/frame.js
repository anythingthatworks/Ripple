'use strict';

// The frame panel, below the strip: the frame on screen, one row per reaction in the order they ran (grouped by what set
// them off), with how often each ran, how long it took and what it wrote. Click a row for the helper calls those runs
// made (the frame is replayed with every call recorded); click a name to inspect it. The panel's height is dragged from
// its top edge. Loaded before app.js.

const F = {
  open: new Set(),        // reactions whose calls are shown
  holding: false,         // live: the panel stays on one frame while calls are open
  height: (() => { try { return Number(localStorage.getItem('ripple-frame-h')) || 190; } catch { return 190; } })(),
};

/** Shows a frame's trace in the frame panel. */
function renderDetail(trace) {
  const list = $('detail');
  if (!trace) { list.replaceChildren(); return; }
  const live = trace.frame === H.head && H.mode === 'live';
  const runs = new Map(trace.listeners.map((r) => [r.name, r]));
  const invocations = trace.invocationCount ?? trace.listeners.reduce((s, r) => s + (r.invocations ?? 1), 0);
  const writes = trace.listeners.reduce((s, r) => s + Object.values(r.changed ?? {}).reduce((a, b) => a + b, 0), 0);
  $('detail-title').textContent = `Frame ${trace.frame}${live ? ' (latest)' : ''} · ${trace.durationMs.toFixed(2)} ms · ` +
    `${invocations} run${invocations === 1 ? '' : 's'} of ${trace.listeners.length} reaction${trace.listeners.length === 1 ? '' : 's'} · ${writes} write${writes === 1 ? '' : 's'}`;
  $('detail-hold').hidden = !F.holding;

  const slowest = Math.max(0.001, ...trace.listeners.map((r) => r.durationMs));
  const isNext = (i) => i.trigger?.startsWith('deferred');
  const delivered = (trace.depths ?? []).flatMap((g) => g.invocations.filter(isNext));
  const groups = [...(delivered.length ? [{ depth: 0, invocations: delivered }] : []),
    ...(trace.depths ?? []).map((g) => ({ ...g, invocations: g.invocations.filter((i) => !isNext(i)) })).filter((g) => g.invocations.length)];
  const rows = [];
  for (const group of groups) {
    rows.push(el('div', 'frame-group', group.depth === 0 ? 'delivered from the last frame (Next)'
      : group.depth === 1 ? 'set off by inputs, time and spawns' : group.depth === 2 ? 'set off by what those wrote' : `set off at depth ${group.depth}`));
    const byFunction = new Map();
    for (const inv of group.invocations) {
      if (!byFunction.has(inv.function)) byFunction.set(inv.function, []);
      byFunction.get(inv.function).push(inv);
    }
    for (const [name, list] of byFunction) rows.push(...reactionRow(trace, name, list, runs.get(name), slowest));
  }
  // The end of the instant: settling, conflicts, spawns and destroys, and what changed.
  const end = el('div', 'frame-end');
  const conflicts = trace.conflicts ?? [];
  end.append(el('span', 'muted', `settled ${trace.settledCount ?? 0} variable${trace.settledCount === 1 ? '' : 's'}`));
  if (conflicts.length) end.append(el('span', 'frame-conflict', `set by more than one reaction (the last won): ${conflicts.join(', ')}`));
  const eof = trace.endOfFrame ?? { spawned: trace.spawned, destroyed: trace.destroyed };
  if (eof.spawned || eof.destroyed) end.append(el('span', 'muted', `+${eof.spawned} spawned, −${eof.destroyed} destroyed`));
  const changed = trace.changedVariables.filter((v) => S.nodes.has(v) && !['Time', 'DeltaTime', 'FrameCount', 'Screen'].includes(v));
  if (changed.length) {
    const box = el('span', 'frame-changed');
    box.append(el('span', 'muted', 'changed '), ...changed.map(variableChip));
    end.append(box);
  }
  rows.push(end);
  list.replaceChildren(...rows);
}

/** A variable name that inspects it. */
function variableChip(name, count) {
  const a = el('a', 'chip', count > 1 ? `${name} ×${count}` : name);
  a.href = '#';
  a.title = `Inspect ${name}`;
  a.onclick = (e) => { e.preventDefault(); e.stopPropagation(); inspect({ kind: 'variable', id: name }); select(name, { openCode: false }); };
  return a;
}

function reactionRow(trace, name, list, run, slowest) {
  const row = el('div', 'frame-row');
  const open = F.open.has(name);
  if (open) row.classList.add('open');
  const toggle = el('span', 'frame-toggle', open ? '▾' : '▸');
  const title = el('a', 'frame-name', displayName(name));
  title.href = '#';
  title.title = `Inspect ${displayName(name)} · double-click the row to open its code`;
  title.onclick = (e) => { e.preventDefault(); e.stopPropagation(); inspect({ kind: 'reaction', id: name }); };
  const count = el('span', 'frame-count muted', list.length > 1 ? `×${list.length}` : '');
  const cause = list[0].happening != null ? `write of ${list[0].variables.join(', ')}` : `${list[0].trigger} of ${list[0].variables.join(', ')}`;
  const why = el('span', 'frame-cause muted', cause);
  const ms = (run?.durationMs ?? 0) * (list.length / Math.max(1, run?.invocations ?? 1));
  const bar = el('span', 'frame-bar');
  const fill = el('span', 'frame-bar-fill');
  fill.style.width = `${Math.max(2, Math.round((ms / slowest) * 100))}%`;
  bar.append(fill);
  const time = el('span', 'frame-ms', `${ms.toFixed(3)} ms`);
  const wrote = new Map();
  for (const inv of list) for (const w of inv.writes) wrote.set(w.variable, (wrote.get(w.variable) ?? 0) + 1);
  const chips = el('span', 'frame-wrote');
  if (wrote.size) chips.append(...[...wrote].map(([v, n]) => variableChip(v, n)));
  else chips.append(el('span', 'muted', 'wrote nothing'));
  row.append(toggle, title, count, why, bar, time, chips);
  row.onmouseenter = () => focusListener(name, true);
  row.onmouseleave = () => focusListener(name, false);
  row.onclick = () => {
    if (F.open.has(name)) F.open.delete(name); else F.open.add(name);
    F.holding = F.open.size > 0 && H.mode === 'live';
    renderDetail(trace);
  };
  row.ondblclick = () => { const f = S.nodes.get(name)?.fragment; if (f) openFragment(f); };
  if (!open) return [row];
  const calls = el('div', 'frame-calls');
  loadCalls(calls, trace.frame, name);
  return [row, calls];
}

/** The helper calls one reaction's runs made in a frame (or a definition's), as an indented tree. */
async function loadCalls(box, frame, name, entity = null) {
  box.replaceChildren(el('div', 'muted', `replaying frame ${frame}…`));
  let data;
  try {
    data = await api(`/api/frames/${frame}/calls?function=${encodeURIComponent(name)}${entity != null ? `&entity=${entity}` : ''}`);
  } catch (e) { box.replaceChildren(el('div', 'value-error', e.message)); return; }
  if (data.total === 0) { box.replaceChildren(el('div', 'muted', 'It called no helpers.')); return; }
  box.replaceChildren(callTree(data));
}

/** A recorded call list as a filterable tree: name(args) → result, indented by depth. */
function callTree(data) {
  const wrap = el('div', 'calls');
  const head = el('div', 'calls-head');
  head.append(el('span', 'muted', `${data.total} helper call${data.total === 1 ? '' : 's'}${data.related ? ` involving #${data.entity}` : ''}${data.truncated ? ' (cut short)' : ''}`));
  const filter = el('input', 'calls-filter');
  filter.type = 'search';
  filter.placeholder = 'filter…';
  head.append(filter);
  const list = el('div', 'calls-list');
  const base = Math.min(...data.calls.map((x) => x.depth));
  const draw = () => {
    const f = filter.value.trim().toLowerCase();
    const rows = data.calls.filter((x) => !f || `${x.fn}(${x.args}) ${x.result ?? ''}`.toLowerCase().includes(f)).slice(0, 800);
    list.replaceChildren(...rows.map((x) => {
      const row = el('div', 'call-row');
      row.style.paddingLeft = `${(x.depth - base) * 14 + 4}px`;
      row.append(el('span', 'call-fn', x.fn), el('span', 'call-args', `(${x.args})`));
      if (x.result !== '') row.append(el('span', 'call-arrow', ' → '), el('span', 'call-result', x.result ?? '…'));
      row.title = `${x.fn}(${x.args})${x.result === '' ? '' : ` → ${x.result}`}\nClick to open ${x.fn}`;
      row.onclick = (e) => { e.stopPropagation(); openFragment(S.nodes.get(x.fn)?.fragment ?? x.fn); };
      return row;
    }));
  };
  filter.addEventListener('input', draw);
  filter.addEventListener('click', (e) => e.stopPropagation());
  wrap.append(head, list);
  draw();
  return wrap;
}

/** Drag the panel's top edge to resize it; the height is remembered. */
function initFramePanel() {
  const apply = () => document.documentElement.style.setProperty('--frame-h', `${F.height}px`);
  apply();
  const handle = $('frame-resize');
  handle.addEventListener('mousedown', (e) => {
    e.preventDefault();
    const startY = e.clientY, start = F.height;
    const move = (m) => { F.height = Math.max(60, Math.min(window.innerHeight * 0.7, start + (startY - m.clientY))); apply(); };
    const up = () => {
      window.removeEventListener('mousemove', move);
      window.removeEventListener('mouseup', up);
      try { localStorage.setItem('ripple-frame-h', String(Math.round(F.height))); } catch { /* storage unavailable */ }
      drawStrip();
    };
    window.addEventListener('mousemove', move);
    window.addEventListener('mouseup', up);
  });
  $('detail-hold').onclick = () => { F.open.clear(); F.holding = false; S.latestTrace = null; S.lastDetailFetch = 0; };
}
