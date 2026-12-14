'use strict';

// Values as people read them: records as tables of fields, lists as rows, entity ids as links, and what changed since the
// previous value marked. Charts of a number (or a number inside a record) over its change history. Shared by the inspector,
// the overview and the frame panel. Loaded before app.js.

/** A small element helper: el('div', 'cls', 'text'). */
function el(tag, cls, text) {
  const x = document.createElement(tag);
  if (cls) x.className = cls;
  if (text != null) x.textContent = text;
  return x;
}

const isRecord = (v) => v !== null && typeof v === 'object' && !Array.isArray(v);
const isVector = (v) => isRecord(v) && 'X' in v && 'Y' in v && Object.keys(v).length <= 3 && Object.keys(v).every((k) => k === 'X' || k === 'Y' || k === 'Z');
/** A field that names an entity: Id, Entity, or anything ending in Id or Entity, holding a non-negative integer. */
const isEntityField = (key, v) => Number.isInteger(v) && v >= 0 && /(^|[a-z])(Id|Entity)$|^(Id|Entity)$/.test(key);

/** The server's trimmed forms (Values.Short): one entity's item of a list, a table, a capped list, an entity count. */
function unwrap(v) {
  if (isRecord(v) && 'of' in v && 'item' in v && 'entity' in v) return { note: `#${v.entity}'s item of ${v.of}`, value: v.item };
  if (isRecord(v) && 'items' in v && 'count' in v) return { note: v.count > v.items.length ? `${v.count} items, first ${v.items.length}` : null, value: v.items };
  if (isRecord(v) && 'table' in v && 'count' in v) return { note: `${v.count} entities`, value: v.table };
  return { note: null, value: v };
}

/** One line of text, at most `max` characters. */
function textOf(v, max = 60) {
  return formatValue(unwrap(v).value, max);
}

/** A short summary for a graph node: never wider than a node. */
function nodeLabel(v, perEntity) {
  if (v === undefined) return '';
  if (perEntity) return `${v} entit${v === 1 ? 'y' : 'ies'}`;
  if (v === null) return 'null';
  if (typeof v === 'number') return Number.isInteger(v) ? String(v) : v.toFixed(2);
  if (typeof v === 'boolean') return String(v);
  if (typeof v === 'string') return v.length > 16 ? `"${v.slice(0, 14)}…"` : `"${v}"`;
  if (Array.isArray(v)) return v.length === 0 ? 'empty' : `${v.length} item${v.length === 1 ? '' : 's'}`;
  if (isRecord(v) && Array.isArray(v.items) && typeof v.count === 'number' && Object.keys(v).length === 2) return `${v.count} items`; // a long list, cut short (LiveSession)
  if (isVector(v)) return formatValue(v, 18);
  const keys = Object.keys(v);
  return keys.length ? `{${keys.length} fields}` : '{}';
}

/** An entity id as a link that opens it in the inspector. */
function entityLink(id) {
  const a = el('a', 'entity-link mono', `#${id}`);
  a.href = '#';
  a.title = `Inspect entity ${id}`;
  a.onclick = (e) => { e.preventDefault(); e.stopPropagation(); inspect({ kind: 'entity', id }); };
  return a;
}

/** A scalar as an element: numbers rounded, strings quoted, booleans and null plain. */
function scalarView(v, key) {
  if (key && isEntityField(key, v)) return entityLink(v);
  const span = el('span', `val val-${v === null ? 'null' : typeof v}`);
  span.textContent = v === null ? 'null' : typeof v === 'number' ? (Number.isInteger(v) ? String(v) : String(+v.toFixed(3))) : typeof v === 'string' ? `"${v}"` : String(v);
  return span;
}

/**
 * Any value as an element. Records become a table of fields (nested ones fold), lists of records a table with one row per
 * item, other lists their items, vectors (x, y, z). With `prev`, fields that differ from it are marked as changed.
 */
function valueView(raw, { prev, depth = 0, limit = 50 } = {}) {
  const { note, value: v } = unwrap(raw);
  const p = prev === undefined ? undefined : unwrap(prev).value;
  const box = el('div', 'value-view');
  if (note) box.append(el('div', 'value-note', note));
  box.append(valueBody(v, p, depth, limit));
  return box;
}

function valueBody(v, p, depth, limit) {
  if (v === null || typeof v !== 'object') return scalarView(v);
  if (isVector(v)) return el('span', 'val mono', formatValue(v, 60));
  if (Array.isArray(v)) return listView(v, p, depth, limit);
  return recordView(v, p, depth, limit);
}

function recordView(v, p, depth, limit) {
  const table = el('table', 'fields');
  for (const [k, x] of Object.entries(v)) {
    const tr = el('tr');
    const changed = isRecord(p) && JSON.stringify(p[k]) !== JSON.stringify(x);
    if (changed) tr.className = 'changed';
    const name = el('td', 'field-name', k);
    const cell = el('td', 'field-value');
    if (x !== null && typeof x === 'object' && !isVector(x)) {
      if (depth >= 3) cell.append(el('span', 'muted', formatValue(x, 60)));
      else {
        const d = el('details');
        d.append(el('summary', 'mono', formatValue(x, 50)), valueBody(x, isRecord(p) ? p[k] : undefined, depth + 1, limit));
        cell.append(d);
      }
    } else {
      cell.append(isVector(x) ? el('span', 'val mono', formatValue(x, 60)) : scalarView(x, k));
    }
    if (changed && (p[k] === null || typeof p[k] !== 'object')) cell.append(el('span', 'was', `was ${formatValue(p[k], 24)}`));
    tr.append(name, cell);
    table.append(tr);
  }
  return table;
}

function listView(v, p, depth, limit) {
  if (v.length === 0) return el('span', 'muted', 'empty');
  const shown = v.slice(0, limit);
  const more = v.length - shown.length;
  const records = shown.every(isRecord) && !shown.every(isVector);
  if (records) {
    // One row per item, one column per field (the first eight fields of all the items).
    const cols = [...new Set(shown.flatMap((x) => Object.keys(x)))].filter((c) => !c.startsWith('…')).slice(0, 8);
    const table = el('table', 'rows');
    const head = el('tr');
    head.append(el('th', '', '#'), ...cols.map((c) => el('th', '', c)));
    table.append(head);
    shown.forEach((x, i) => {
      const tr = el('tr');
      const before = Array.isArray(p) ? p[i] : undefined;
      if (before !== undefined && JSON.stringify(before) !== JSON.stringify(x)) tr.className = 'changed';
      tr.append(el('td', 'muted', String(i)));
      for (const c of cols) {
        const td = el('td');
        const x2 = x[c];
        td.append(x2 !== null && typeof x2 === 'object' ? el('span', 'mono', formatValue(x2, 28)) : scalarView(x2, c));
        tr.append(td);
      }
      table.append(tr);
    });
    const wrap = el('div', 'rows-wrap');
    wrap.append(table);
    if (more > 0) wrap.append(el('div', 'muted', `… and ${more} more`));
    return wrap;
  }
  const list = el('div', 'items');
  shown.forEach((x, i) => {
    if (typeof x === 'string' && x.startsWith('… ')) { list.append(el('span', 'muted', x)); return; }
    const item = el('span', 'item');
    if (Array.isArray(p) && p[i] !== undefined && JSON.stringify(p[i]) !== JSON.stringify(x)) item.classList.add('changed');
    item.append(x !== null && typeof x === 'object' ? el('span', 'mono', formatValue(x, 40)) : scalarView(x));
    list.append(item);
  });
  if (more > 0) list.append(el('span', 'muted', `… ${more} more`));
  return list;
}

/** What changed between two values, in words: "Dest 1017 → 1018, Moved true → false". */
function describeChange(before, after) {
  const a = unwrap(before).value, b = unwrap(after).value;
  if (isRecord(a) && isRecord(b) && !isVector(a)) {
    const parts = [];
    for (const k of Object.keys(b)) if (JSON.stringify(a[k]) !== JSON.stringify(b[k])) parts.push(`${k} ${formatValue(a[k], 20)} → ${formatValue(b[k], 20)}`);
    return parts.length ? parts.join(', ') : 'no visible change';
  }
  if (Array.isArray(a) && Array.isArray(b)) {
    if (a.length !== b.length) return `${a.length} → ${b.length} items`;
    const changed = b.filter((x, i) => JSON.stringify(x) !== JSON.stringify(a[i])).length;
    return `${changed} of ${b.length} item${b.length === 1 ? '' : 's'} changed`;
  }
  return `${formatValue(a, 30)} → ${formatValue(b, 30)}`;
}

// ------------------------------------------------------------------ charts

/** The numbers a value offers to chart: itself, or its numeric (and bool) fields. */
function chartFields(v) {
  const x = unwrap(v).value;
  if (typeof x === 'number' || typeof x === 'boolean') return [''];
  if (isRecord(x)) return Object.entries(x).filter(([, y]) => typeof y === 'number' || typeof y === 'boolean').map(([k]) => k);
  if (Array.isArray(x)) return ['(count)'];
  return [];
}

function chartNumber(v, field) {
  const x = unwrap(v).value;
  if (field === '(count)') return Array.isArray(x) ? x.length : null;
  const y = field ? (isRecord(x) ? x[field] : undefined) : x;
  return typeof y === 'boolean' ? (y ? 1 : 0) : typeof y === 'number' ? y : null;
}

/**
 * A step chart of a value over frames, from its change history (each change holds until the next): `changes` oldest first,
 * up to `head` (the newest frame). Marks the frame on screen; click a point to go to that frame.
 */
function chartView(changes, field, { head, cursor, height = 90 } = {}) {
  const points = changes.map((c) => ({ frame: c.frame, y: chartNumber(c.value, field), by: c.by })).filter((p) => p.y != null);
  const box = el('div', 'chart');
  if (points.length === 0) { box.append(el('div', 'muted', 'Nothing to chart yet.')); return box; }
  const width = 320;
  const pad = { l: 34, r: 6, t: 6, b: 14 };
  const x0 = points[0].frame, x1 = Math.max(head ?? points[points.length - 1].frame, points[points.length - 1].frame + 1);
  let lo = Math.min(...points.map((p) => p.y)), hi = Math.max(...points.map((p) => p.y));
  if (lo === hi) { lo -= 1; hi += 1; }
  const X = (f) => pad.l + ((f - x0) / Math.max(1, x1 - x0)) * (width - pad.l - pad.r);
  const Y = (y) => pad.t + (1 - (y - lo) / (hi - lo)) * (height - pad.t - pad.b);
  const svg = svgEl('svg', { viewBox: `0 0 ${width} ${height}`, class: 'chart-svg', preserveAspectRatio: 'none' });
  for (const y of [lo, hi]) {
    svg.append(svgEl('line', { x1: pad.l, x2: width - pad.r, y1: Y(y), y2: Y(y), class: 'chart-grid' }));
    const t = svgEl('text', { x: pad.l - 4, y: Y(y) + 3, 'text-anchor': 'end', class: 'chart-axis' });
    t.textContent = formatValue(y, 8);
    svg.append(t);
  }
  let d = '';
  points.forEach((p, i) => {
    const next = i + 1 < points.length ? points[i + 1].frame : x1;
    d += `${i === 0 ? 'M' : 'L'}${X(p.frame).toFixed(1)},${Y(p.y).toFixed(1)} H${X(next).toFixed(1)} `;
  });
  svg.append(svgEl('path', { d, class: 'chart-line' }));
  const left = svgEl('text', { x: pad.l, y: height - 2, class: 'chart-axis' });
  left.textContent = `f${x0}`;
  const right = svgEl('text', { x: width - pad.r, y: height - 2, 'text-anchor': 'end', class: 'chart-axis' });
  right.textContent = `f${x1}`;
  svg.append(left, right);
  if (cursor != null && cursor >= x0 && cursor <= x1) svg.append(svgEl('line', { x1: X(cursor), x2: X(cursor), y1: pad.t, y2: height - pad.b, class: 'chart-cursor' }));
  // Click: the frame under the pointer.
  svg.addEventListener('click', (e) => {
    const r = svg.getBoundingClientRect();
    const fx = x0 + ((e.clientX - r.left) / r.width * width - pad.l) / (width - pad.l - pad.r) * (x1 - x0);
    seekTo(Math.round(fx));
  });
  svg.addEventListener('mousemove', (e) => {
    const r = svg.getBoundingClientRect();
    const fx = x0 + ((e.clientX - r.left) / r.width * width - pad.l) / (width - pad.l - pad.r) * (x1 - x0);
    const p = [...points].reverse().find((q) => q.frame <= fx) ?? points[0];
    svg.querySelector('title')?.remove();
    const title = svgEl('title');
    title.textContent = `frame ${Math.round(fx)}: ${formatValue(p.y, 16)} (set at frame ${p.frame} by ${p.by}) · click to go there`;
    svg.append(title);
  });
  box.append(svg);
  return box;
}

// ------------------------------------------------------------------ views: SVG a program draws ([View])

/** Program SVG, made safe to show: parsed as SVG, with scripts, foreign objects, event handlers and external links removed. */
function safeSvg(markup) {
  if (typeof markup !== 'string' || !markup.trim()) return el('div', 'muted', 'The view is empty.');
  const doc = new DOMParser().parseFromString(markup, 'image/svg+xml');
  const root = doc.documentElement;
  if (root.nodeName !== 'svg' || doc.querySelector('parsererror')) return el('div', 'value-error', 'The view is not valid SVG.');
  for (const bad of root.querySelectorAll('script, foreignObject, iframe, object, embed')) bad.remove();
  for (const node of [root, ...root.querySelectorAll('*')]) {
    for (const attr of [...node.attributes]) {
      const name = attr.name.toLowerCase();
      if (name.startsWith('on') || ((name === 'href' || name === 'xlink:href') && !attr.value.startsWith('#'))) node.removeAttribute(attr.name);
    }
  }
  const svg = document.importNode(root, true);
  svg.classList.add('program-view');
  return svg;
}
