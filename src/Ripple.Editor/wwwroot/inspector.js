'use strict';

// The inspector: one place for whatever is selected: a variable, an entity or a reaction. A variable shows its value (as
// fields, with what changed since its previous value), a chart of it over time, every change in the long history, who
// writes and reads it, and the code that does. A per-entity variable lists its entities. An entity shows all its values. A
// reaction shows how often it runs, how long it takes, what it reads and writes, and the helper calls it made in the frame
// on screen. Back and forward step through what was inspected. Loaded before app.js.

const I = {
  target: null,        // { kind: 'variable' | 'entity' | 'reaction', id }
  back: [],
  forward: [],
  seq: 0,              // the latest load; older loads that finish late are dropped
  field: new Map(),    // variable (or entity:component) -> the field charted
  openComponents: new Set(), // an entity's components whose history is shown
  lastRefresh: 0,
};

const sameTarget = (a, b) => a && b && a.kind === b.kind && a.id === b.id;
const frameOnScreen = () => (H.mode !== 'live' && H.cursor >= 0 ? H.cursor : null);

/** Inspects something; it becomes a step in the inspector's history. */
function inspect(target, { fromHistory = false, show = true } = {}) {
  if (!fromHistory && I.target && !sameTarget(I.target, target)) {
    I.back.push(I.target);
    if (I.back.length > 100) I.back.shift();
    I.forward = [];
  }
  I.target = target;
  if (show && S.panel !== 'inspect') switchTab('inspect'); // which draws it
  else if (S.panel === 'inspect') renderInspector();
  else { $('inspect-back').disabled = I.back.length === 0; $('inspect-forward').disabled = I.forward.length === 0; }
}

function inspectorHistory(direction) {
  const from = direction === 'back' ? I.back : I.forward;
  const to = direction === 'back' ? I.forward : I.back;
  const next = from.pop();
  if (!next) return;
  if (I.target) to.push(I.target);
  inspect(next, { fromHistory: true });
  if (next.kind !== 'entity' && S.nodes.has(next.id) && next.id !== S.selected) select(next.id, { openCode: false, fromInspector: true });
}

/** Called after a seek and while live: the values follow the frame on screen. */
function refreshInspector() {
  if (S.panel !== 'inspect' || !I.target) return;
  renderInspector({ quiet: true });
}

/** Live values move on; the inspector catches up about once a second (keeping what is unfolded). */
function tickInspector(now) {
  if (S.panel !== 'inspect' || !I.target || H.mode !== 'live' || now - I.lastRefresh < 1000) return;
  if (document.querySelector('#inspect-body :focus')) return; // not while typing in it
  I.lastRefresh = now;
  renderInspector({ quiet: true });
}

async function renderInspector({ quiet = false } = {}) {
  const body = $('inspect-body');
  const t = I.target;
  $('inspect-back').disabled = I.back.length === 0;
  $('inspect-forward').disabled = I.forward.length === 0;
  if (!t) {
    body.replaceChildren(el('div', 'empty-note', 'Click a variable or reaction in the graph or the list, or type #12 in the search box for an entity.'));
    return;
  }
  const seq = ++I.seq;
  let parts;
  try {
    parts = t.kind === 'entity' ? await entityParts(t.id)
      : t.kind === 'reaction' ? await reactionParts(t.id)
      : S.nodes.get(t.id)?.perEntity ? await componentParts(t.id)
      : await variableParts(t.id);
  } catch (e) {
    parts = [el('div', 'value-error', e.message)];
  }
  if (seq !== I.seq) return; // something newer was asked for meanwhile
  const open = quiet ? openDetails(body) : null;
  const scroll = body.scrollTop;
  body.replaceChildren(...parts);
  if (open) { reopenDetails(body, open); body.scrollTop = scroll; }
}

/** The unfolded parts of the inspector by position, so a refresh can unfold them again. */
function openDetails(root) {
  return new Set([...root.querySelectorAll('details')].map((d, i) => (d.open ? `${i}:${d.querySelector('summary')?.textContent ?? ''}` : null)).filter(Boolean));
}

function reopenDetails(root, open) {
  [...root.querySelectorAll('details')].forEach((d, i) => { if (open.has(`${i}:${d.querySelector('summary')?.textContent ?? ''}`)) d.open = true; });
}

function header(kindText, title, extra) {
  const h = el('div', 'inspect-head');
  h.append(el('span', 'inspect-kind', kindText), el('span', 'inspect-title', title));
  const frame = frameOnScreen();
  h.append(el('span', 'inspect-when', frame != null ? `at frame ${frame}` : 'live'));
  if (extra) h.append(extra);
  return h;
}

function section(title, ...content) {
  const s = el('section', 'inspect-section');
  if (title) s.append(el('h3', '', title));
  s.append(...content);
  return s;
}

function foldSection(title, build, { open = false } = {}) {
  const d = el('details', 'inspect-section fold');
  d.open = open;
  d.append(el('summary', '', title));
  let built = false;
  const fill = () => { if (!built && d.open) { built = true; d.append(...[].concat(build())); } };
  d.addEventListener('toggle', fill);
  fill();
  return d;
}

/** A node name that selects and inspects it. */
function nodeChip(id, note) {
  const a = el('a', 'chip', displayName(id) + (note ? ` ${note}` : ''));
  a.href = '#';
  a.title = `Inspect ${displayName(id)}`;
  a.onclick = (e) => { e.preventDefault(); select(id, { openCode: false }); inspect({ kind: isVariable(id) ? 'variable' : 'reaction', id }); };
  return a;
}

function chips(ids, empty, note) {
  const box = el('div', 'chips');
  if (!ids.length) box.append(el('span', 'muted', empty));
  else box.append(...ids.map((id) => nodeChip(id, note?.(id))));
  return box;
}

function roleText(node) {
  const parts = [];
  if (node.world === 'input') parts.push('input');
  else if (node.world === 'output') parts.push('output');
  if (node.perEntity) parts.push('per entity');
  if (node.defined) parts.push('defined');
  if (node.watch) parts.push('watch');
  if (node.view) parts.push('view');
  if (!parts.length || (parts.length === 1 && parts[0] === 'per entity')) parts.push('variable');
  return parts.join(' · ');
}

/** Who writes and reads a variable, with the code lines folded. */
function connectionParts(id) {
  const writers = [...new Set(S.edges.filter((e) => e.to === id && (e.kind === 'write' || e.kind === 'spawnInit' || e.kind === 'defines')).map((e) => e.from))];
  const triggered = [...new Set(S.edges.filter((e) => e.from === id && isTrigger(e)).map((e) => e.to))];
  const readers = [...new Set(S.edges.filter((e) => e.from === id && isInto(e) && !isTrigger(e)).map((e) => e.to))];
  const node = S.nodes.get(id);
  const out = [section(node?.defined ? 'Defined from' : node?.world === 'input' ? 'Written by the host' : 'Written by',
    chips(node?.defined ? S.edges.filter((e) => e.to === id && e.kind === 'defines').map((e) => e.from) : writers, node?.world === 'input' ? 'the host program' : 'nothing'))];
  if (triggered.length) out.push(section('Sets off', chips(triggered, '')));
  out.push(section('Read by', chips(readers, node?.world === 'output' ? 'the host program' : 'nothing')));
  out.push(foldSection('Code that uses it', () => codeLines(id)));
  return out;
}

/** Every source line behind a variable, grouped by the reaction or helper it is in. */
function codeLines(id) {
  const groups = new Map();
  for (const e of S.edges) {
    if (e.from !== id && e.to !== id) continue;
    const fn = e.from === id ? e.to : e.from;
    if (!groups.has(fn)) groups.set(fn, []);
    for (const loc of e.locations ?? []) groups.get(fn).push([loc, siteTag(e, loc)]);
  }
  if (!groups.size) return [el('div', 'muted', 'No code mentions it.')];
  const box = el('div', 'references');
  for (const fn of [...groups.keys()].sort((a, b) => (S.orderIndex.get(a) ?? 1e9) - (S.orderIndex.get(b) ?? 1e9) || a.localeCompare(b)))
    box.append(referenceGroup(fn, groups.get(fn)));
  return [box];
}

// ------------------------------------------------------------------ a variable

async function variableParts(id) {
  const node = S.nodes.get(id);
  if (!node) return [el('div', 'value-error', `${id} no longer exists.`)];
  const frame = frameOnScreen();
  if (node.view) return viewParts(id, node, frame);
  const [value, history] = await Promise.all([
    frame != null ? api(`/api/frames/${frame}/state?names=${encodeURIComponent(id)}`).then((r) => r.values[id]) : api(`/api/values?names=${encodeURIComponent(id)}`).then((r) => r.values[id]),
    api(`/api/changes?name=${encodeURIComponent(id)}&limit=2000${frame != null ? `&before=${frame}` : ''}`).catch(() => ({ changes: [], oldest: -1 })),
  ]);
  const changes = history.changes ?? [];
  const last = changes[changes.length - 1];
  const prev = changes.length >= 2 ? changes[changes.length - 2].value : undefined;
  const parts = [header(roleText(node), id, node.type ? el('span', 'inspect-type mono', node.type) : null)];
  const v = el('div');
  v.append(valueView(value, { prev }));
  if (last) v.append(el('div', 'value-note', `last changed at frame ${last.frame} by ${last.by}${prev !== undefined && isRecord(value) ? '; changed fields are marked' : ''}`));
  parts.push(section('Value', v));
  const fields = changes.length ? chartFields(changes[changes.length - 1].value) : chartFields(value);
  if (fields.length && changes.length >= 1) parts.push(section('Over time', chartBox(id, changes, fields)));
  parts.push(foldSection(`Changes (${changes.length}${history.oldest >= 0 ? `, back to frame ${history.oldest}` : ''})`, () => changeList(changes, false)));
  parts.push(...connectionParts(id));
  return parts;
}

/** A chart with a choice of field when the value is a record. */
function chartBox(key, changes, fields) {
  const box = el('div');
  let field = I.field.get(key);
  if (!fields.includes(field)) field = fields[0];
  if (fields.length > 1 || fields[0] !== '') {
    const pick = el('div', 'chips');
    for (const f of fields.slice(0, 24)) {
      const b = el('button', 'chip-button' + (f === field ? ' on' : ''), f || 'value');
      b.onclick = () => { I.field.set(key, f); box.replaceWith(chartBox(key, changes, fields)); };
      pick.append(b);
    }
    box.append(pick);
  }
  box.append(chartView(changes, field, { head: H.head, cursor: H.cursor }));
  return box;
}

/** Changes, newest first: frame (click to go there), writer, entity and what changed. */
function changeList(changes, showEntity) {
  if (!changes.length) return [el('div', 'muted', 'No changes recorded.')];
  const list = el('div', 'changes');
  const previous = new Map(); // entity -> its value before, while walking oldest first
  const rows = [];
  for (const c of changes) {
    const key = c.entity ?? '';
    const before = previous.get(key);
    previous.set(key, c.value);
    const row = el('div', 'change-row');
    const f = el('a', 'change-frame mono', `f${c.frame}`);
    f.href = '#';
    f.title = `Go to frame ${c.frame}`;
    f.onclick = (e) => { e.preventDefault(); seekTo(c.frame); };
    row.append(f);
    if (showEntity && c.entity != null) row.append(entityLink(c.entity));
    row.append(el('span', 'change-what mono', before === undefined ? `= ${textOf(c.value, 70)}` : describeChange(before, c.value)));
    row.append(el('span', 'change-by muted', c.by));
    rows.push(row);
  }
  list.append(...rows.reverse().slice(0, 500));
  return [list];
}

// ------------------------------------------------------------------ a per-entity variable

async function componentParts(id) {
  const node = S.nodes.get(id);
  const [list, history] = await Promise.all([
    api(`/api/entities?component=${encodeURIComponent(id)}`),
    api(`/api/changes?name=${encodeURIComponent(id)}&limit=400`).catch(() => ({ changes: [] })),
  ]);
  const parts = [header(roleText(node), id, node.type ? el('span', 'inspect-type mono', node.type) : null)];
  const filter = el('input', 'inspect-filter');
  filter.type = 'search';
  filter.placeholder = `Filter ${list.entities.length} entities…`;
  const rows = el('div', 'entity-list');
  const draw = () => {
    const f = filter.value.trim().toLowerCase();
    rows.replaceChildren(...list.entities.filter((x) => !f || `#${x.id} ${x.label}`.toLowerCase().includes(f)).slice(0, 300).map((x) => {
      const r = el('div', 'entity-row');
      r.append(el('span', 'mono entity-id', `#${x.id}`), el('span', 'muted', x.label));
      r.onclick = () => inspect({ kind: 'entity', id: x.id });
      return r;
    }));
  };
  filter.addEventListener('input', draw);
  draw();
  parts.push(section(`Entities (${list.entities.length} live)`, filter, rows));
  parts.push(foldSection(`Recent changes (${history.changes.length})`, () => changeList(history.changes, true)));
  parts.push(...connectionParts(id));
  return parts;
}

// ------------------------------------------------------------------ an entity

async function entityParts(id) {
  const frame = frameOnScreen();
  const d = await api(`/api/entities/${id}${frame != null ? `?frame=${frame}` : ''}`);
  const label = el('span', 'inspect-type', d.live ? '' : 'destroyed');
  const parts = [header('entity', `#${id}`, label)];
  if (!d.components.length) { parts.push(el('div', 'muted', 'It has no values at this frame.')); return parts; }
  // its code: the reactions that change or read any of its per-entity variables
  const names = new Set(d.components.map((c) => c.name));
  const writers = [...new Set(S.edges.filter((e) => names.has(e.to) && (e.kind === 'write' || e.kind === 'spawnInit')).map((e) => e.from))];
  const readers = [...new Set(S.edges.filter((e) => names.has(e.from) && isInto(e) && !isVariable(e.to)).map((e) => e.to))];
  parts.push(section('Code that changes it', chips(writers, 'nothing')), section('Code that reads it', chips(readers, 'nothing')));
  for (const c of d.components) {
    const key = `${id}:${c.name}`;
    const box = el('section', 'inspect-section component');
    const head = el('div', 'component-head');
    const name = el('a', 'component-name mono', c.name);
    name.href = '#';
    name.title = `Inspect ${c.name} for every entity`;
    name.onclick = (e) => { e.preventDefault(); select(c.name, { openCode: false }); inspect({ kind: 'variable', id: c.name }); };
    head.append(name, el('span', 'muted', [c.type, c.world, c.defined ? 'defined' : null].filter(Boolean).join(' · ')));
    const more = el('button', 'chip-button' + (I.openComponents.has(key) ? ' on' : ''), 'history');
    more.title = `Every change of ${c.name} for #${id}, and a chart`;
    more.onclick = () => { if (I.openComponents.has(key)) I.openComponents.delete(key); else I.openComponents.add(key); renderInspector({ quiet: true }); };
    head.append(more);
    box.append(head);
    let prev;
    let history = null;
    if (I.openComponents.has(key)) {
      history = await api(`/api/changes?name=${encodeURIComponent(c.name)}&entity=${id}&limit=1000${frame != null ? `&before=${frame}` : ''}`).catch(() => null);
      const list = history?.changes ?? [];
      prev = list.length >= 2 ? list[list.length - 2].value : undefined;
    }
    box.append(valueView(c.value, { prev }));
    if (history) {
      const fields = chartFields(c.value);
      if (fields.length && history.changes.length) box.append(chartBox(key, history.changes, fields));
      box.append(...changeList(history.changes, false));
    }
    parts.push(box);
  }
  return parts;
}

// ------------------------------------------------------------------ a reaction

async function reactionParts(id) {
  const node = S.nodes.get(id);
  if (!node) return [el('div', 'value-error', `${id} no longer exists.`)];
  const open = el('button', '', 'Open code');
  open.onclick = () => { if (node.fragment) openFragment(node.fragment); };
  const parts = [header(node.perEntity ? 'reaction · per entity' : 'reaction', displayName(id), open)];
  const a = S.activity.get(id);
  const ms = averageMs(id);
  const stats = el('div', 'stats');
  const stat = (label, value) => { const s = el('div', 'stat'); s.append(el('span', 'stat-value', value), el('span', 'stat-label', label)); stats.append(s); };
  stat('runs per second', formatRate(rateOf(id)));
  stat('average time', ms == null ? '—' : `${ms.toFixed(3)} ms`);
  stat('last ran', a?.lastFrame != null ? `frame ${a.lastFrame}` : '—');
  if (node.perEntity) stat('entities last run', String(a?.entities ?? '—'));
  parts.push(stats);
  const triggers = S.edges.filter((e) => e.to === id && isTrigger(e));
  parts.push(section('Runs', el('div', '', triggers.length
    ? triggers.map((e) => (e.kind === 'next' ? 'at the start of the next frame, ' : '') + (e.mark === 'write' ? `on every write to ${e.from}` : `when ${e.from} changes`)).join(', or ')
    : node.label ?? '—')));
  parts.push(section('Reads', chips([...new Set(S.edges.filter((e) => e.to === id && isInto(e)).map((e) => e.from))], 'nothing')));
  parts.push(section('Writes', chips([...new Set(S.edges.filter((e) => e.from === id && (e.kind === 'write' || e.kind === 'spawnInit')).map((e) => e.to))], 'nothing')));
  const frame = H.cursor;
  if (frame >= 0) {
    parts.push(foldSection(`Helper calls in frame ${frame}`, () => {
      const box = el('div');
      loadCalls(box, frame, id);
      return box;
    }));
  }
  return parts;
}

function initInspector() {
  $('inspect-back').onclick = () => inspectorHistory('back');
  $('inspect-forward').onclick = () => inspectorHistory('forward');
}

/** "#12" in the main search box inspects entity 12; returns true when it did. */
function searchEntity(query) {
  const m = /^#(\d+)$/.exec(query.trim());
  if (!m) return false;
  inspect({ kind: 'entity', id: Number(m[1]) });
  return true;
}

/** A [View]: the program's own picture, drawn by the runtime for the frame on screen. */
async function viewParts(id, node, frame) {
  const data = await api(`/api/views/${encodeURIComponent(id)}${frame != null ? `?frame=${frame}` : ''}`);
  return [header(roleText(node), id), section('', safeSvg(data.svg)), ...connectionParts(id)];
}
