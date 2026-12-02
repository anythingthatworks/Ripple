'use strict';

// The entity inspector: one entity at a time, every per-entity variable it has at the frame on screen, each with a "why?"
// and its own change timeline from the long history (/api/changes). It opens from a per-entity variable's value in the
// list ("17 ent"), from "#12" typed in the search box, or from an entity named in a why chain. Loaded before app.js.

const E = {
  mode: 'list',         // 'list' or 'entity'
  component: null,      // the list: entities with this component (null: all)
  id: null,             // the entity shown
  entities: [],         // [{ id, label }] for the list
  timeline: null,       // { name, changes, oldest } of one component of the shown entity
};

/** Lists the live entities (that have `component`, if given) in the Entities tab. */
async function openEntities(component = null) {
  E.mode = 'list';
  E.component = component;
  switchTab('entities');
  $('entity-search').value = '';
  try {
    const data = await api(`/api/entities${component ? `?component=${encodeURIComponent(component)}` : ''}`);
    E.entities = data.entities;
  } catch (e) { E.entities = []; showToast(`Entities: ${e.message}`); }
  renderEntities();
}

/** Shows one entity: its per-entity variables at the frame on screen. */
async function openEntity(id) {
  E.mode = 'entity';
  E.id = id;
  E.timeline = null;
  switchTab('entities');
  await refreshEntity();
}

async function refreshEntity() {
  if (E.mode !== 'entity' || E.id == null) return;
  const frame = H.mode !== 'live' && H.cursor >= 0 ? H.cursor : null;
  try {
    E.data = await api(`/api/entities/${E.id}${frame != null ? `?frame=${frame}` : ''}`);
  } catch (e) { E.data = null; showToast(`Entity #${E.id}: ${e.message}`); }
  renderEntities();
}

/** The change timeline of one of the shown entity's variables. */
async function openTimeline(name) {
  try {
    const data = await api(`/api/changes?name=${encodeURIComponent(name)}&entity=${E.id}&limit=400`);
    E.timeline = { name, changes: data.changes, oldest: data.oldest };
  } catch (e) { showToast(`Changes of ${name}: ${e.message}`); }
  renderEntities();
}

function el(tag, cls, text) {
  const x = document.createElement(tag);
  if (cls) x.className = cls;
  if (text != null) x.textContent = text;
  return x;
}

/** A value as an expandable block: one line, and the whole (pretty) JSON on click. */
function valueBlock(v) {
  const short = typeof shortValue === 'function' ? shortValue(v) : formatValue(v, 80);
  if (v === null || typeof v !== 'object') return el('span', 'mono', short);
  const d = el('details', 'entity-value');
  const s = el('summary', 'mono', formatValue(v, 90));
  const pre = el('pre', 'mono', JSON.stringify(v, null, 1));
  d.append(s, pre);
  return d;
}

/** What changed between two values of a record: "Dest 1017 → 1018, Moved true → false" (null when not two records). */
function describeChange(before, after) {
  if (!before || !after || typeof before !== 'object' || typeof after !== 'object' || Array.isArray(before) || Array.isArray(after)) return null;
  const parts = [];
  for (const k of Object.keys(after)) {
    const a = JSON.stringify(before[k]), b = JSON.stringify(after[k]);
    if (a !== b) parts.push(`${k} ${formatValue(before[k], 24)} → ${formatValue(after[k], 24)}`);
  }
  return parts.length ? parts.join(', ') : 'no visible change';
}

function renderEntities() {
  const body = $('entity-body');
  if (E.mode === 'list') {
    const filter = $('entity-search').value.trim().toLowerCase();
    const head = el('div', 'panel-note muted', `${E.entities.length} live entit${E.entities.length === 1 ? 'y' : 'ies'}${E.component ? ` with ${E.component}` : ''}. Click one to inspect it.`);
    const rows = E.entities.filter((x) => !filter || `#${x.id} ${x.label}`.toLowerCase().includes(filter)).slice(0, 400).map((x) => {
      const row = el('div', 'entity-row');
      row.append(el('span', 'mono entity-id', `#${x.id}`), el('span', 'muted', x.label));
      row.onclick = () => openEntity(x.id);
      return row;
    });
    body.replaceChildren(head, ...rows);
    return;
  }
  const d = E.data;
  if (!d) { body.replaceChildren(el('div', 'panel-note muted', `Entity #${E.id}: nothing to show.`)); return; }
  const at = d.frame != null ? `at frame ${d.frame}` : 'now';
  const head = el('div', 'panel-head entity-head');
  const back = el('button', '', '← entities');
  back.onclick = () => openEntities(E.component);
  head.append(back, el('span', 'mono entity-title', ` #${d.id}`), el('span', 'muted', ` ${at}${d.live ? '' : ' · destroyed'} · ${d.components.length} variables`));
  const table = el('table', 'entity-table');
  for (const c of d.components) {
    const tr = document.createElement('tr');
    const why = el('td');
    const ask = el('button', 'why-button', 'why?');
    ask.title = `Why is ${c.name}[#${d.id}] this value?`;
    ask.onclick = () => askWhy(c.name, H.cursor, d.id);
    why.append(ask);
    const name = el('td', 'mono entity-name', c.name + (c.defined ? ' =' : '') + (c.world ? ` (${c.world})` : ''));
    name.title = `Click: every change of ${c.name}[#${d.id}] in the long history`;
    name.onclick = () => openTimeline(c.name);
    const value = el('td');
    value.append(valueBlock(c.value));
    tr.append(why, name, value);
    table.append(tr);
  }
  const parts = [head, table];
  if (E.timeline) {
    const t = E.timeline;
    const box = el('div', 'entity-timeline');
    box.append(el('div', 'panel-note', `${t.name}[#${d.id}]: ${t.changes.length} change${t.changes.length === 1 ? '' : 's'}` +
      (t.oldest >= 0 ? ` (history of ${t.name} goes back to frame ${t.oldest})` : '') + '. Click a frame to go there.'));
    const list = t.changes;
    for (let i = list.length - 1; i >= 0; i--) {
      const c = list[i];
      const row = el('div', 'entity-change');
      const f = el('button', 'mono', `frame ${c.frame}`);
      f.onclick = () => seekTo(c.frame);
      const diff = i > 0 ? describeChange(list[i - 1].value, c.value) : null;
      row.append(f, el('span', 'muted', ` by ${c.by} `), diff ? el('span', 'mono', diff) : valueBlock(c.value));
      box.append(row);
    }
    parts.push(box);
  }
  body.replaceChildren(...parts);
}

function initEntities() {
  const input = $('entity-search');
  input.addEventListener('input', () => { if (E.mode === 'list') renderEntities(); });
  input.addEventListener('keydown', (e) => {
    const m = /^#?(\d+)$/.exec(input.value.trim());
    if (e.key === 'Enter' && m) openEntity(Number(m[1]));
  });
}

/** "#12" in the main search box opens entity 12; returns true when it did. */
function searchEntity(query) {
  const m = /^#(\d+)$/.exec(query.trim());
  if (!m) return false;
  openEntity(Number(m[1]));
  return true;
}
