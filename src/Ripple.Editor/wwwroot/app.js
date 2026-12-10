'use strict';

// Ripple editor: the read/write graph of a running program, with live activity on top of it.
//
// Structure (top to bottom): constants and state, API, graph model, layout, SVG scene, pan/zoom,
// activity (outlines, pulses), the list, side panel tabs, code editor,
// diagnostics, frame controls, live connection, start-up.

const MONACO = 'https://cdn.jsdelivr.net/npm/monaco-editor@0.52.2/min';
const SVG = 'http://www.w3.org/2000/svg';
// Display kinds: the graph has two node kinds, variable and reaction (REACTIONS_SPEC 8.1); the badges (per entity,
// defined, world input or output) decide how a node is drawn. `displayKind` turns a graph node into one of these.
// A folded derived group (8.4) is drawn as one stacked node of kind 'group'.
const VARIABLE_KINDS = new Set(['global', 'component', 'builtin']);
const LISTENER_KINDS = new Set(['globalListener', 'perEntityListener', 'group']);
const KIND_LABEL = {
  global: 'variable', component: 'per-entity variable', builtin: 'world variable',
  globalListener: 'reaction', perEntityListener: 'per-entity reaction', group: 'group',
  definition: 'definition',
};
const displayKind = (n) => n.kind === 'variable' ? (n.perEntity ? 'component' : n.world ? 'builtin' : 'global')
  : n.kind === 'reaction' ? (n.perEntity ? 'perEntityListener' : 'globalListener') : n.kind;
/** Edges into a reaction or a definition: triggers and definitions (heavy), next-frame triggers (dashed), reads (thin). */
const isInto = (e) => e.kind === 'read' || e.kind === 'trigger' || e.kind === 'next' || e.kind === 'defines';
const isTrigger = (e) => e.kind === 'trigger' || e.kind === 'next';
/** What a node is called on screen: a reaction by its name, saying what it does (D101); an unnamed one (declared
    'void On', so its id is its key) by its label ("each frame, per Position, Velocity"); anything else by name. */
const displayName = (id) => (id.includes(' ') ? S.nodes.get(id)?.label : null) || S.nodes.get(id)?.display || id;

const WINDOW_MS = 2000;          // sliding window for rates
const PULSE_MS = 300;            // pulse decay
const PULSE_GAP_MS = 334;        // never pulse an element more than 3 times per second
const RARE_RATE = 3;             // runs/changes per second below which activity pulses
const MESSAGE_MS = 100;          // live message interval; markers are spread across it
const TARGET_FRAME_MS = 1000 / 60;
const STRIP_FRAMES = 600;
const HIGHLIGHT_MS = 4000;       // reload glow / ghost duration
const DETAIL_REFRESH_MS = 500;

// prefers-reduced-motion, or ?reduced-motion in the URL (to check the reduced mode without changing OS settings).
const motionQuery = matchMedia('(prefers-reduced-motion: reduce)');
const reducedMotion = {
  get matches() { return motionQuery.matches || new URLSearchParams(location.search).has('reduced-motion'); },
};

const S = {
  graph: null,
  nodes: new Map(),          // id -> graph node
  edges: [],                 // graph edges with .key
  edgesByKey: new Map(),
  orderIndex: new Map(),     // listener -> position in execution order
  diagnostics: [],
  diagnosticsJson: '',
  open: null,                // { name, loaded } of the fragment in the code editor
  pendingFocus: null,
  highlight: null,           // recent reload changes
  values: {},                // live aggregate per variable
  activity: new Map(),       // id -> { samples: [{t, n, ms}], lastFrame, lastPulse, pulseAt, entities }
  view: { k: 1, x: 0, y: 0 },
  scene: { nodes: new Map(), edges: new Map() },
  mode: 'live',              // 'live' | 'frame'
  paused: false,
  frame: -1,
  strip: [],                 // [{ frame, durationMs }]
  selectedFrame: null,
  latestTrace: null,
  lastDetailFetch: 0,
  refSelection: null,        // { type: 'variable', id } | { type: 'edge', key }
  varSort: { key: 'rate', dir: -1 }, // the list ranks by changes per second, most first (D107)
  // What the list shows: variables, reactions, or both (at least one; remembered).
  listShow: (() => { try { return JSON.parse(localStorage.getItem('ripple-list-show')) ?? { variables: true, reactions: true }; } catch { return { variables: true, reactions: true }; } })(),
  panel: 'overview',        // the side panel showing
  lastRestyle: 0,
  selected: null,            // the node at the center of the view (the one being inspected): a function or a variable
  viewBack: [],              // previously inspected nodes (mouse button 4 goes back)
  viewForward: [],           // nodes gone back from (mouse button 5 goes forward)
  pinned: new Set(),         // nodes that must stay on screen (per program, remembered)
  pinnedProgram: null,
  degree: (() => {
    try {
      const saved = Number.parseInt(localStorage.getItem('ripple-degree') ?? '', 10);
      return Number.isNaN(saved) ? 1 : Math.max(0, saved); // 0 falls back to 1 without two anchors (planView)
    } catch { return 1; }
  })(),
  plan: null,                // the current layout
  tween: null,               // camera and node glide between views
  // What is drawn as nodes. Hidden kinds become lines: hide variables and functions are joined by variable lines;
  // hide functions and variables are joined by function lines. At least one stays visible.
  // DeltaTime, Time and Screen grouped into badges (on by default; remembered).
  groupHubs: (() => { try { return localStorage.getItem('ripple-group-hubs') !== 'false'; } catch { return true; } })(),
  show: (() => { try { return JSON.parse(localStorage.getItem('ripple-show')) ?? { variables: true, functions: true }; } catch { return { variables: true, functions: true }; } })(),
  // Derived groups (REACTIONS_SPEC 8.4) folded into one stacked node each, by component (remembered).
  folded: (() => { try { return new Set(JSON.parse(localStorage.getItem('ripple-folded')) ?? []); } catch { return new Set(); } })(),
  // Spawn-initialization writes (Position[e] = ... right after Spawn()) are assignments like any other, and shown (D110).
  showSpawnInit: true,
};

let ed = null;   // code editor wrapper
let ws = null;

const $ = (id) => document.getElementById(id);
const svgEl = (tag, attrs = {}) => {
  const el = document.createElementNS(SVG, tag);
  for (const [k, v] of Object.entries(attrs)) el.setAttribute(k, v);
  return el;
};
const edgeKey = (e) => `${e.from}|${e.to}|${e.kind}`;
const isVariable = (id) => VARIABLE_KINDS.has(S.nodes.get(id)?.kind);
const isListener = (id) => LISTENER_KINDS.has(S.nodes.get(id)?.kind);
const css = (name) => getComputedStyle(document.documentElement).getPropertyValue(name).trim();

// ------------------------------------------------------------------ API

async function api(path, options = {}) {
  const res = await fetch(path, {
    ...options,
    headers: options.body ? { 'Content-Type': 'application/json' } : undefined,
  });
  const text = await res.text();
  const data = text ? JSON.parse(text) : null;
  if (!res.ok) throw new Error((data && data.error) || `${res.status} ${res.statusText}`);
  return data;
}

// ------------------------------------------------------------------ graph model

/**
 * Fetches the graph. After a reload (new version) the connections that appeared or disappeared are highlighted
 * for a few seconds. `focus` names a fragment that was just saved; it becomes the selection.
 */
async function loadGraph(focus) {
  const g = await api('/api/graph');
  const previous = S.graph;
  focus ??= S.pendingFocus;
  if (previous && g.version === previous.version) {
    setDiagnostics(g.diagnostics);
    return;
  }
  for (const n of g.nodes) { n.graphKind = n.kind; n.kind = displayKind(n); }
  S.graph = g;
  S.nodes = new Map(g.nodes.map((n) => [n.id, n]));
  for (const group of g.groups ?? [])
    S.nodes.set(`group:${group.component}`, { id: `group:${group.component}`, kind: 'group', display: group.component, perEntity: true, members: group.members });
  S.edges = g.edges.map((e) => ({ ...e, key: edgeKey(e) }));
  S.edgesByKey = new Map(S.edges.map((e) => [e.key, e]));
  S.orderIndex = new Map(g.order.map((name, i) => [name, i]));
  $('program-name').textContent = g.program;
  document.title = `Ripple · ${g.program}`;

  if (previous) {
    const diff = diffGraphs(previous, g);
    revealChanges(diff, focus);
    S.pendingFocus = null;
    showToast(describeDiff(diff));
    await refreshOpenFragment();
  }
  setDiagnostics(g.diagnostics, { silent: true });
  render();
  renderReferences();
  renderVariables();
  renderGroupChips();
}

function diffGraphs(before, after) {
  const oldEdges = new Map(before.edges.map((e) => [edgeKey(e), e]));
  const newEdges = new Map(after.edges.map((e) => [edgeKey(e), e]));
  const oldNodes = new Set(before.nodes.map((n) => n.id));
  return {
    addedEdges: [...newEdges].filter(([k]) => !oldEdges.has(k)).map(([, e]) => e),
    removedEdges: [...oldEdges].filter(([k]) => !newEdges.has(k)).map(([, e]) => e),
    addedNodes: after.nodes.filter((n) => !oldNodes.has(n.id)).map((n) => n.id),
    removedNodes: before.nodes.filter((n) => !S.nodes.has(n.id)).map((n) => n.id),
  };
}

function revealChanges(diff, focus) {
  // A function that was just saved becomes the center of the view, so its new connections are in sight.
  const saved = focus && S.graph.nodes.find((n) => n.fragment === focus && (isListener(n.id) || isVariable(n.id)));
  if (saved) S.selected = saved.id;
  clearTimeout(S.highlightTimer);
  S.highlight = {
    addedEdges: new Set(diff.addedEdges.map(edgeKey)),
    addedNodes: new Set(diff.addedNodes),
    removedEdges: diff.removedEdges.filter((e) => S.nodes.has(e.from) && S.nodes.has(e.to)).map((e) => ({ ...e, key: edgeKey(e) })),
  };
  S.highlightTimer = setTimeout(() => { S.highlight = null; render(); }, HIGHLIGHT_MS);
}

function describeDiff(diff) {
  const parts = [];
  const plural = (n, word) => `${n} ${word}${n === 1 ? '' : 's'}`;
  if (diff.addedEdges.length) parts.push(`+${plural(diff.addedEdges.length, 'connection')}`);
  if (diff.removedEdges.length) parts.push(`−${plural(diff.removedEdges.length, 'connection')}`);
  if (diff.addedNodes.length) parts.push(`new: ${diff.addedNodes.join(', ')}`);
  if (diff.removedNodes.length) parts.push(`removed: ${diff.removedNodes.join(', ')}`);
  return parts.length ? `Graph updated: ${parts.join(' · ')}` : 'Graph updated: no connection changes';
}

function showToast(text) {
  const toast = $('graph-toast');
  toast.textContent = text;
  toast.hidden = false;
  clearTimeout(S.toastTimer);
  S.toastTimer = setTimeout(() => { toast.hidden = true; }, HIGHLIGHT_MS);
}

// ------------------------------------------------------------------ view
//
// Two toggles decide what is drawn as nodes. Whatever is hidden becomes lines:
//  - functions only: function blocks joined by variable lines (a writer's line splits to its readers);
//  - variables only: variable nodes joined by function lines (a function is a narrow bar: its inputs enter on
//    the left and its outputs leave on the right);
//  - both: functions and variables as nodes, joined by read and write edges.
// Each node appears once. Every line has rounded corners and its own color from the whole spectrum; lines that bring
// last frame's data back (a later writer, a Previous read, entities spawned last frame, a function's own carried
// state) are routed around the columns.
//
// Navigation: one node is always selected (inspected). The view shows what is within N degrees of it along control
// flow, one column per degree (N degrees = 2N + 1 columns: upstream left, downstream right); the wheel, +/- and the
// zoom buttons step N, arrow keys move the selection, and the camera frames the whole view unless that would make
// names too small to read (MIN_SCALE): then it centers the selection and the background drags to pan.

const START = '$start';
const TWEEN_MS = 320;
const junctionKey = (fn) => `fn:${fn}`;
const idOfKey = (key) => (key.startsWith('fn:') ? key.slice(3) : key);
const order = (id) => S.orderIndex.get(id) ?? 1e9;

function viewMode() {
  if (S.show.variables && S.show.functions) return 'both';
  return S.show.variables ? 'variables' : 'functions';
}

function nodeSize(n) {
  const pill = VARIABLE_KINDS.has(n.kind);
  const text = Math.max(displayName(n.id).length + (n.conflict ? 2 : 0), 9);
  const w = text * 6.7 + (pill ? 30 : 24); // a pill's round ends take a little more room than a box's corners
  return { w: Math.max(56, Math.round(w)), h: 34 };
}

/** A variable's round ends: half the height of a one-line block, so tall variables stay pills with straight sides. */
const pillRadius = (h) => Math.min(h / 2, 17);

function shapePath(kind, w, h) {
  const x = -w / 2, y = -h / 2, r = 2; // a reaction is a box, nearly square-cornered
  switch (kind) {
    case 'global':
    case 'builtin':
    case 'component':
      { // a variable is a pill: round ends, straight sides (an ellipse wasted the room above and below its name)
        const p = pillRadius(h);
        return `M${x + p},${y} H${-x - p} A${p},${p} 0 0,1 ${-x},${y + p} V${-y - p} A${p},${p} 0 0,1 ${-x - p},${-y} H${x + p} A${p},${p} 0 0,1 ${x},${-y - p} V${y + p} A${p},${p} 0 0,1 ${x + p},${y} Z`;
      }
    case 'start':
      return `M${x},${y} H${-x} V${-y} H${x} Z`;
    default:
      return `M${x + r},${y} H${-x - r} Q${-x},${y} ${-x},${y + r} V${-y - r} Q${-x},${-y} ${-x - r},${-y} H${x + r} Q${x},${-y} ${x},${-y - r} V${y + r} Q${x},${y} ${x + r},${y} Z`;
  }
}

const kindOf = (n) => (n.type === 'start' || n.type === 'junction' ? 'start' : S.nodes.get(n.id)?.kind);
const isEllipse = (n) => VARIABLE_KINDS.has(kindOf(n));

/** Where a node's outline is on its left or right side, dy from its center (matches shapePath). */
function edgeX(n, dy, side) {
  const half = n.w / 2;
  const sign = side === 'right' ? 1 : -1;
  switch (kindOf(n)) {
    case 'global':
    case 'builtin':
    case 'component':
      { // the pill: straight sides, then round ends
        const p = pillRadius(n.h);
        const into = Math.abs(dy) - (n.h / 2 - p);
        return sign * (into <= 0 ? half : half - p + Math.sqrt(Math.max(0, p * p - into * into)));
      }
    default:
      return sign * half;
  }
}

function errorFragments() {
  return new Set(S.diagnostics.filter((d) => d.severity === 'error' && d.fragment).map((d) => d.fragment));
}

/** Adds or removes classes on every drawn element behind a scene edge (an edge can be drawn as several lines). */
function edgeClass(se, on, ...names) {
  for (const el of se.els) for (const name of names) el.classList.toggle(name, on);
}

/**
 * The value `reader` gets through `read` was written last frame by `write`: every read sees the start of the instant
 * (TRIGGERS_SPEC 2.1), a deferred trigger delivers next instant, and a spawned entity's values arrive next instant.
 * Only a scheduled trigger carries a write within the same instant.
 */
function crossFrameLink(write, read) {
  if (read.kind === 'read' || read.kind === 'next') return true;
  return !!write.spawnInit || write.kind === 'spawnInit';
}

/** Whether what `read` carries comes from last frame: a read (the start snapshot) or a deferred trigger. World inputs come from the frame start. */
function crossFrameRead(read) {
  if (S.nodes.get(read.from)?.kind === 'builtin') return false;
  return read.kind === 'read' || read.kind === 'next';
}

/** Nodes and links for the current toggles. Links carry the graph edge keys they stand for (for belt dots and frame view). */
/** The world variables with very large fan-in or fan-out (7.2). Grouped, they are badges on the functions they connect. */
const HUBS = ['DeltaTime', 'Time', 'Screen'];

/** The hubs left out of the view: all of them while grouped, except one being inspected. */
function hiddenHubs() {
  if (!S.groupHubs) return new Set();
  return new Set(HUBS.filter((id) => id !== S.selected && S.nodes.has(id)));
}

/** A function's badges for grouped hubs: "every frame" for a trigger on DeltaTime or Time, "draws" for adding to Screen. */
function hubBadges(id) {
  const hidden = hiddenHubs();
  const badges = [];
  if (S.edges.some((e) => e.to === id && isTrigger(e) && hidden.has(e.from))) badges.push('⟳ every frame');
  if (S.edges.some((e) => e.from === id && e.kind === 'write' && e.to === 'Screen' && hidden.has('Screen'))) badges.push('▣ draws');
  return badges;
}

function buildModel(mode) {
  const nodes = new Map();
  const links = [];
  const add = (key, id, type) => { if (!nodes.has(key)) nodes.set(key, { key, id, type }); };
  // Grouped hubs (DeltaTime, Time, Screen) are left out; the reactions they connect show a badge instead (7.2).
  const hidden = hiddenHubs();
  // Defined variables: in the reactions-only view they are lines like any variable, and a line through a definition
  // runs from the reactions writing what it is defined from (D109).
  const defined = new Set(S.graph.nodes.filter((n) => n.defined && !hidden.has(n.id)).map((n) => n.id));
  const fns = S.graph.nodes.filter((n) => LISTENER_KINDS.has(n.kind));
  const vars = S.graph.nodes.filter((n) => VARIABLE_KINDS.has(n.kind) && !hidden.has(n.id));
  // Spawn-initialization writes are hidden unless asked for (8.2).
  const edges = S.edges.filter((e) => !hidden.has(e.from) && !hidden.has(e.to) && (S.showSpawnInit || e.kind !== 'spawnInit'));
  const reads = (v) => edges.filter((e) => e.from === v && isInto(e));
  const writes = (v) => edges.filter((e) => e.to === v && (e.kind === 'write' || e.kind === 'spawnInit'));

  if (mode === 'functions') {
    // Only reactions are nodes. Who produces a variable's value: the reactions writing it, or for a defined variable
    // the reactions writing what it is defined from, followed through definitions; the world's inputs are the start.
    for (const f of fns) add(f.id, f.id, 'fn');
    const sourcesOf = (v, seen = new Set()) => {
      if (seen.has(v)) return { ws: [], world: false };
      seen.add(v);
      if (!defined.has(v)) return S.nodes.get(v)?.kind === 'builtin' ? { ws: [], world: true } : { ws: writes(v), world: false };
      const out = { ws: [], world: false };
      for (const e of S.edges) {
        if (e.to !== v || e.kind !== 'defines') continue;
        if (hidden.has(e.from)) { out.world = true; continue; }
        const s = sourcesOf(e.from, seen);
        out.ws.push(...s.ws);
        out.world ||= s.world;
      }
      return out;
    };
    for (const v of vars) {
      const { ws, world } = sourcesOf(v.id);
      for (const r of reads(v.id)) {
        if (!nodes.has(r.to)) continue; // into a definition: drawn from the reactions that read the definition
        const sources = ws.filter((w) => w.from !== r.to);
        if (sources.length === 0) {
          if (world || ws.length === 0) {
            add(START, START, 'start');
            links.push({ from: START, to: r.to, keys: [r.key], via: v.id, group: `${START}|${v.id}`, kind: r.kind, cross: false });
          }
          continue; // a reaction reading back only its own write: carried state, no line to draw
        }
        // One line per writer, carrying every write of it that reaches this read.
        const byWriter = new Map();
        for (const w of sources) {
          if (!byWriter.has(w.from)) byWriter.set(w.from, []);
          byWriter.get(w.from).push(w);
        }
        for (const [from, list] of byWriter)
          links.push({ from, to: r.to, keys: [r.key, ...list.map((w) => w.key)], via: v.id, group: `${from}|${v.id}`, kind: r.kind,
            cross: crossFrameLink(list[0], r), init: list.every((w) => w.kind === 'spawnInit') });
      }
    }
  } else if (mode === 'variables') {
    // The mirror of the reactions view: each reaction is a line from every variable it reads to every variable it
    // writes; a definition is a line straight from what it reads.
    for (const v of vars) add(v.id, v.id, 'var');
    for (const f of fns) {
      const ins = edges.filter((e) => e.to === f.id && isInto(e));
      const outs = edges.filter((e) => e.from === f.id && (e.kind === 'write' || e.kind === 'spawnInit'));
      if (outs.length === 0) continue;
      if (ins.length === 0) add(START, START, 'start');
      for (const w of outs) {
        if (ins.length === 0) {
          links.push({ from: START, to: w.to, keys: [w.key], via: f.id, group: `${START}|${f.id}`, kind: 'write', cross: false, init: w.kind === 'spawnInit' });
          continue;
        }
        for (const r of ins)
          links.push({ from: r.from, to: w.to, keys: [r.key, w.key], via: f.id, group: f.id, kind: r.kind, cross: crossFrameRead(r), init: w.kind === 'spawnInit' });
      }
    }
    for (const e of edges.filter((x) => x.kind === 'defines'))
      links.push({ from: e.from, to: e.to, keys: [e.key], via: e.to, group: e.key, kind: 'defines', cross: false });
  } else {
    for (const f of fns) add(f.id, f.id, 'fn');
    for (const v of vars) add(v.id, v.id, 'var');
    for (const e of edges) {
      if (!nodes.has(e.from) || !nodes.has(e.to)) continue;
      links.push({ from: e.from, to: e.to, keys: [e.key], via: null, group: e.key, kind: e.kind === 'spawnInit' ? 'write' : e.kind, cross: e.kind === 'write' || e.kind === 'spawnInit' || e.kind === 'defines' ? false : crossFrameRead(e), init: e.kind === 'spawnInit' });
    }
  }
  foldGroups(nodes, links);
  // Ports: lines leave and enter a node in parallel, so its inputs and outputs can be counted. When one kind is drawn
  // as lines, a port is that line's variable (reactions view) or reaction (variables view), and one cable fans out
  // from it; with both kinds shown, a port is the node at the other end.
  for (const l of links) {
    l.outPort = mode === 'both' ? idOfKey(l.to) : l.via;
    l.inPort = mode === 'both' ? idOfKey(l.from) : l.via;
  }
  return { mode, nodes, links: links.filter((l) => l.from !== l.to) };
}

/**
 * Folds each folded derived group (REACTIONS_SPEC 8.4) into one stacked node named after its component: its members
 * (reactions, definitions, and the component itself) leave the view, and their lines in and out attach to the group.
 * Groups may overlap: a node in two folded groups goes into the first.
 */
function foldGroups(nodes, links) {
  const into = new Map();
  for (const component of S.folded) {
    const group = S.nodes.get(`group:${component}`);
    if (!group) continue;
    const key = `group:${component}`;
    let any = false;
    for (const id of [component, ...group.members]) {
      for (const k of [id, junctionKey(id)]) {
        if (!nodes.has(k) || into.has(k)) continue;
        into.set(k, key);
        nodes.delete(k);
        any = true;
      }
    }
    if (any) nodes.set(key, { key, id: key, type: 'fn' });
  }
  if (into.size === 0) return;
  const seen = new Set();
  for (let i = links.length - 1; i >= 0; i--) {
    const l = links[i];
    l.from = into.get(l.from) ?? l.from;
    l.to = into.get(l.to) ?? l.to;
    const id = `${l.from}|${l.to}|${l.kind}|${l.via}`;
    if (l.from === l.to || seen.has(id)) links.splice(i, 1);
    else seen.add(id);
  }
}

function adjacency(links) {
  const out = new Map();
  const inn = new Map();
  const add = (m, a, b) => { if (!m.has(a)) m.set(a, new Set()); m.get(a).add(b); };
  for (const l of links) { add(out, l.from, l.to); add(inn, l.to, l.from); }
  return { out, inn };
}

/** The node key for the selection in this view; a hidden kind maps to its nearest visible neighbor. */
function selectionKey(model) {
  const id = S.selected;
  if (id) {
    if (model.nodes.has(id)) return id;
    if (model.nodes.has(junctionKey(id))) return junctionKey(id);
    const candidates = isVariable(id)
      ? [S.edges.find((e) => e.to === id && e.kind === 'write')?.from, S.edges.find((e) => e.from === id && e.kind !== 'write')?.to]
      : [S.edges.find((e) => e.from === id && e.kind === 'write')?.to, S.edges.find((e) => e.to === id && isInto(e))?.from];
    for (const c of candidates) {
      if (c && model.nodes.has(c)) return c;
      if (c && model.nodes.has(junctionKey(c))) return junctionKey(c);
    }
  }
  let saved = null;
  try { saved = localStorage.getItem(`ripple-selected:${S.graph.program}`); } catch { /* storage unavailable */ }
  for (const c of [saved, ...S.graph.order]) {
    if (c && model.nodes.has(c)) return c;
    if (c && model.nodes.has(junctionKey(c))) return junctionKey(c);
  }
  return model.nodes.keys().next().value;
}

/**
 * The program's columns in this view: dagre's ranks over every node, so a block keeps its column whichever part of
 * the program is on screen. Also each node's height in that full layout, the starting point for the window's own.
 */
function programColumns(model) {
  const key = `${model.mode}|${S.graph.version}|${model.nodes.size}|${model.links.length}`;
  if (S.columns?.key === key) return S.columns;
  const g = new dagre.graphlib.Graph({ multigraph: true });
  g.setGraph({ rankdir: 'LR', nodesep: 12, ranksep: 40, edgesep: 8, acyclicer: 'greedy' });
  g.setDefaultEdgeLabel(() => ({}));
  for (const n of model.nodes.values()) g.setNode(n.key, { width: 100, height: n.type === 'junction' ? 12 : 34 });
  model.links.forEach((l, i) => g.setEdge(l.from, l.to, { weight: l.cross ? 1 : 4, minlen: 1 }, `l${i}`));
  dagre.layout(g);
  // Every node of a rank sits at one x.
  const xs = [...new Set([...model.nodes.keys()].map((k) => Math.round(g.node(k).x)))].sort((a, b) => a - b);
  const index = new Map(xs.map((x, i) => [x, i]));
  const col = new Map();
  const y = new Map();
  for (const k of model.nodes.keys()) { col.set(k, index.get(Math.round(g.node(k).x))); y.set(k, g.node(k).y); }
  // The world's inputs sit leftmost and Screen rightmost (REACTIONS_SPEC 8.1): the world feeds the program and draws it.
  for (const k of model.nodes.keys()) {
    if (S.nodes.get(idOfKey(k))?.world === 'input') col.set(k, 0);
    if (idOfKey(k) === 'Screen') col.set(k, xs.length - 1);
  }
  return (S.columns = { key, col, y, count: xs.length });
}

// Zoom (S.degree = N): the view shows what is within N degrees of the selection along control flow, one column per
// degree: the selection in the middle, upstream to its left, downstream to its right. N degrees is 2N + 1 columns.

/**
 * Signed control-flow degree of every node the selection reaches, in hops between the nodes this view draws (in the
 * functions view a variable is a line, so a function to a function that reads what it writes is one degree; with
 * variables shown, each variable is a degree of its own). Downstream (positive) is reached only going forward: what
 * the selection writes, who reads that, what they write. Upstream (negative) only going backward: what the selection
 * reads, who writes that, what they read. Directions never mix, so siblings (another reader of something the
 * selection reads, another writer of something it writes) are not reached. A node reached both ways takes the
 * nearer side (upstream on a tie: what reads and writes the selection sits left of it, the step that feeds it drawn).
 *
 * Every line counts as a step, reads included (D100): most reactions run every frame and get their data through reads,
 * so following only triggers and writes reached a few nodes and then nothing, and zooming out jumped straight to the
 * whole program. Reads are still drawn thin, so what causes a run stays distinct from what only uses a value.
 */
function controlFlowDegrees(model, center) {
  const forward = new Map();
  const backward = new Map();
  const add = (m, a, b) => { if (!m.has(a)) m.set(a, []); m.get(a).push(b); };
  for (const l of model.links) {
    add(forward, l.from, l.to);
    add(backward, l.to, l.from);
  }
  const walk = (next) => {
    const distance = new Map([[center, 0]]);
    let frontier = [center];
    for (let d = 1; frontier.length; d++) {
      const step = [];
      for (const f of frontier) for (const n of next.get(f) ?? []) if (!distance.has(n)) { distance.set(n, d); step.push(n); }
      frontier = step;
    }
    return distance;
  };
  const down = walk(forward);
  const up = walk(backward);
  const degrees = new Map(down);
  for (const [k, d] of up) if (k !== center && (!degrees.has(k) || d <= degrees.get(k))) degrees.set(k, -d);
  return Object.assign(degrees, { down, up });
}

/**
 * Whether a link is a step of the degree count from one center, within n degrees: downstream from a node at degree d
 * to one at d + 1, or upstream from a node at d + 1 back to one at d. Any other link between shown nodes (upstream
 * straight to downstream, between nodes at the same degree, a loop back toward the center) is not drawn.
 */
function isDegreeStep(flow, l, n) {
  const df = flow.down.get(l.from), dt = flow.down.get(l.to);
  if (df != null && dt === df + 1 && dt <= n) return true;
  const uf = flow.up.get(l.from), ut = flow.up.get(l.to);
  return ut != null && uf === ut + 1 && uf <= n;
}

/** Zoom level past the widest degree view: the whole program, every node and every connection. */
const WHOLE_GRAPH = 1000;
/** One more step out: the whole program fitted on screen, however small its names get (MIN_SCALE does not apply). */
const FIT_ALL = WHOLE_GRAPH + 1;

/** The port that stands for a node's connections out of view: at the top of its side, under a reaction's trigger. */
const MORE_PORT = '$more';

/**
 * Height of a port on one side of a node. Every line is LINE_W wide (app.css), and the lines on one side enter or leave
 * exactly side by side, touching, like ribbon cable, in a band centered on the node; they fan out once clear of it.
 * Lines that cause a run (triggers, writes, definitions) sit above lines that only read (orderPorts).
 */
const LINE_W = 2;
const portY = (n, list, port) => (list.includes(port) ? n.y + (list.indexOf(port) - (list.length - 1) / 2) * LINE_W : n.y);
/** How tall the band of ports on one side of a node is, with a little room either side. */
const portBand = (n, side) => (side === 'out' ? n.outs : n.ins).length * LINE_W + 2;

/**
 * Moves each column, as one piece, level with what it connects to: working outward from the selection, a column is
 * centered on the blocks it links to in the next column in. Columns otherwise keep the heights of the whole-program
 * layout, which can put a second-degree column hundreds of pixels above or below the selection.
 */
function alignColumns(nodes, links, centerKey) {
  const center = nodes.get(centerKey);
  if (!center) return;
  const columns = [];
  for (const n of nodes.values()) (columns[n.col] ??= []).push(n);
  const avg = (ys) => ys.reduce((s, y) => s + y, 0) / ys.length;
  const outward = columns.map((_, k) => k).filter((k) => columns[k] && k !== center.col)
    .sort((a, b) => Math.abs(a - center.col) - Math.abs(b - center.col));
  for (const k of outward) {
    const inner = k < center.col ? k + 1 : k - 1;
    const ys = [];
    for (const l of links) {
      const a = nodes.get(l.from), b = nodes.get(l.to);
      if (!a || !b) continue;
      if (a.col === k && b.col === inner) ys.push(b.y);
      if (b.col === k && a.col === inner) ys.push(a.y);
    }
    const shift = (ys.length ? avg(ys) : center.y) - avg(columns[k].map((n) => n.y));
    for (const n of columns[k]) n.y += shift;
  }
}

const NODE_GAP = 26; // vertical space between blocks in a column
const CLUMP_GAP = 8; // ...between two that connect to the same block in the next column in, so they read as a group
const GROUP_GAP = 14; // extra space between groups in a column split into sub-columns

/**
 * Notes, for every block, what it connects to in the next column in toward the selection (n.inner); in a view with no
 * selection, the next column to the right. Blocks sharing one are a group: kept together and closer.
 */
function noteInner(nodes, links, centerKey) {
  const center = nodes.get(centerKey);
  const innerCol = (k) => (!center ? k + 1 : k < center.col ? k + 1 : k > center.col ? k - 1 : null);
  for (const n of nodes.values()) n.inner = new Set();
  for (const l of links) {
    const a = nodes.get(l.from), b = nodes.get(l.to);
    if (!a || !b) continue;
    if (innerCol(a.col) === b.col) a.inner.add(b.key);
    if (innerCol(b.col) === a.col) b.inner.add(a.key);
  }
}
const sharesInner = (a, b) => !!a.inner && !!b.inner && [...a.inner].some((k) => b.inner.has(k));
const gapBetween = (a, b) => (sharesInner(a, b) ? CLUMP_GAP : NODE_GAP);

/** Neighbors in a column that belong to no common group, when both belong to one: fewer keeps groups together. */
function clumpBreaks(columns) {
  let count = 0;
  for (const col of columns) {
    if (!col) continue;
    for (let i = 1; i < col.length; i++) if (col[i - 1].inner?.size && col[i].inner?.size && !sharesInner(col[i - 1], col[i])) count++;
  }
  return count;
}

// ---- sub-columns
// A column of more than LANE_AFTER blocks is laid out as two sub-columns, its blocks alternating between them in
// column order and staggered, like rounds in a double-stack magazine. Lines into a block in the right sub-column pass
// through the left one, and lines out of the left one pass through the right one, each in the gap between two blocks of
// the other sub-column: a block only needs its band of ports kept clear, not its whole height, so the column takes
// about half the height. A third sub-column would gain nothing: every block's band must still stay clear of its
// neighbors in all the others. Sub-columns sit SUB_GAP apart, much closer than columns (channels are at least MIN_CHANNEL).
const LANE_AFTER = 5;
const SUB_GAP = 12;
const LANE_CLEAR = 6;

/** Staggers every column with more than LANE_AFTER blocks into two sub-columns (sets n.lane and n.y), keeping its order. */
function staggerColumns(nodes) {
  const columns = [];
  for (const n of nodes.values()) { n.lane = 0; (columns[n.col] ??= []).push(n); }
  for (const col of columns) {
    if (!col || col.length <= LANE_AFTER) continue;
    col.sort((a, b) => a.y - b.y);
    const middle = col.reduce((s, n) => s + n.y, 0) / col.length;
    col.forEach((n, i) => { n.lane = i % 2; });
    col[0].y = 0;
    for (let i = 1; i < col.length; i++) {
      const a = col[i - 1], b = col[i];
      const [left, right] = a.lane === 0 ? [a, b] : [b, a];
      // The left block's outgoing lines pass the right block, and the right block's incoming lines pass the left one.
      let y = a.y + Math.max(right.h / 2 + portBand(left, 'out') / 2, left.h / 2 + portBand(right, 'in') / 2) + LANE_CLEAR;
      if (!sharesInner(a, b)) y += GROUP_GAP; // groups (blocks feeding the same block) kept apart
      if (i >= 2) y = Math.max(y, col[i - 2].y + (col[i - 2].h + b.h) / 2 + LANE_CLEAR); // the block above in its own sub-column
      b.y = y;
    }
    const shift = middle - col.reduce((s, n) => s + n.y, 0) / col.length;
    for (const n of col) n.y += shift;
  }
}

// ---- column order (D106)
//
// Each column's blocks are ordered by three rules, in this order of importance:
//  1. as few crossing lines as possible, counted on the lines as the router draws them;
//  2. a reaction's trigger above the other things entering it (D102);
//  3. the most often changed at the top: variables by changes per second, reactions by runs per second.
// The order is chosen when the layout is made (each new view: a new selection, degree or graph), from the rates then,
// and kept while the view stays, so blocks never shuffle under the pointer. Candidate layouts (an ordering search on
// straight lines, and lines pulling blocks toward what they connect to) are each routed and scored; the best is then
// refined by swapping neighbors in a column while that lowers the score, within a time budget.

/**
 * How often a block is updated: a variable's writes or changes per second, whichever is more (DeltaTime is written every
 * frame with the same value, so it never "changes"), a reaction's runs per second; 0 when not live.
 */
const changeRate = (n) => {
  if (n.type === 'start' || S.mode !== 'live') return 0;
  const id = idOfKey(n.key);
  return isVariable(id) ? Math.max(rateOf(id), writeRate(id)) : rateOf(id);
};

/** Stacks each column's blocks in their order, centered on 0. */
function stackColumns(columns) {
  for (const col of columns) {
    if (!col) continue;
    let total = col.reduce((s, n) => s + n.h, 0);
    for (let i = 1; i < col.length; i++) total += gapBetween(col[i - 1], col[i]);
    let top = -total / 2;
    col.forEach((n, i) => { if (i) top += gapBetween(col[i - 1], n); n.y = top + n.h / 2; top += n.h; });
  }
}

/**
 * How many pairs of lines cross, judging each line as a straight segment between the centers of its blocks (columns
 * are evenly spaced). Lines sharing a block never count, nor lines within one column.
 */
function countCrossings(links, nodes) {
  const segs = [];
  for (const l of links) {
    const a = nodes.get(l.from), b = nodes.get(l.to);
    if (!a || !b || a.col === b.col) continue;
    const [p, q] = a.col < b.col ? [a, b] : [b, a];
    segs.push({ x1: p.col, y1: p.y, x2: q.col, y2: q.y, a: l.from, b: l.to });
  }
  const yAt = (s, x) => s.y1 + ((s.y2 - s.y1) * (x - s.x1)) / (s.x2 - s.x1);
  let crossings = 0;
  for (let i = 0; i < segs.length; i++) {
    const s = segs[i];
    for (let j = i + 1; j < segs.length; j++) {
      const t = segs[j];
      if (s.a === t.a || s.a === t.b || s.b === t.a || s.b === t.b) continue;
      const lo = Math.max(s.x1, t.x1), hi = Math.min(s.x2, t.x2);
      if (hi <= lo) continue;
      const d1 = yAt(s, lo) - yAt(t, lo), d2 = yAt(s, hi) - yAt(t, hi);
      if (d1 * d2 < 0) crossings++;
    }
  }
  return crossings;
}

/** Reactions whose trigger is not above all of their other inputs (D102). */
function triggerViolations(links, nodes) {
  const isTrigger = (l) => l.kind === 'trigger' || l.kind === 'next';
  let count = 0;
  const into = new Map();
  for (const l of links) { if (!into.has(l.to)) into.set(l.to, []); into.get(l.to).push(l); }
  for (const list of into.values()) {
    const triggers = list.filter(isTrigger).map((l) => nodes.get(l.from)).filter(Boolean);
    const others = list.filter((l) => !isTrigger(l) && !triggers.some((t) => t.key === l.from)).map((l) => nodes.get(l.from)).filter(Boolean);
    if (!triggers.length || !others.length) continue;
    if (Math.max(...triggers.map((t) => t.y)) > Math.min(...others.map((o) => o.y))) count++;
  }
  return count;
}

/** Pairs in a column where the less often changed block sits above the more often changed one. */
function rankInversions(columns) {
  let count = 0;
  for (const col of columns) {
    if (!col) continue;
    for (let i = 0; i < col.length; i++)
      for (let j = i + 1; j < col.length; j++) if (col[i].rate < col[j].rate) count++;
  }
  return count;
}

/** The three rules as one comparable score: any crossing outweighs any trigger rule, which outweighs any rank. */
const orderCost = (columns, nodes, links) =>
  countCrossings(links, nodes) * 1e8 + triggerViolations(links, nodes) * 1e4 + clumpBreaks(columns) * 1e3 + rankInversions(columns);

/** A candidate layout: orders columns by the rules above judged on straight lines, then gives each block its height. */
function orderingLayout(nodes, links) {
  const columns = [];
  for (const n of nodes.values()) { n.rate = changeRate(n); (columns[n.col] ??= []).push(n); }
  // Start from the whole-program layout's order, the most changed first among equals.
  for (const col of columns) col?.sort((a, b) => a.y - b.y || b.rate - a.rate);
  stackColumns(columns);

  // Barycenter sweeps: each block moves toward the average height of what it connects to in other columns.
  const neighbors = new Map([...nodes.keys()].map((k) => [k, []]));
  for (const l of links) {
    if (!nodes.has(l.from) || !nodes.has(l.to)) continue;
    neighbors.get(l.from).push(l.to);
    neighbors.get(l.to).push(l.from);
  }
  let best = columns.map((col) => col && [...col]);
  let bestCost = orderCost(columns, nodes, links);
  const remember = () => {
    const cost = orderCost(columns, nodes, links);
    if (cost < bestCost) { bestCost = cost; best = columns.map((col) => col && [...col]); }
  };
  for (let pass = 0; pass < 8; pass++) {
    for (const col of pass % 2 ? [...columns].reverse() : columns) {
      if (!col) continue;
      const key = new Map(col.map((n, i) => {
        const ys = neighbors.get(n.key).map((k) => nodes.get(k)).filter((m) => m.col !== n.col).map((m) => m.y);
        return [n, ys.length ? ys.reduce((s, y) => s + y, 0) / ys.length : n.y];
      }));
      col.sort((a, b) => key.get(a) - key.get(b) || b.rate - a.rate);
      stackColumns(columns);
    }
    remember();
  }
  columns.splice(0, columns.length, ...best);
  stackColumns(columns);

  // Adjacent swaps while any of them lowers the score: this removes the crossings the sweeps leave, then honors the
  // trigger rule, then ranks by change rate wherever that costs neither.
  let cost = bestCost;
  for (let round = 0, improved = true; improved && round < 30; round++) {
    improved = false;
    for (const col of columns) {
      if (!col || col.length < 2) continue;
      for (let i = 0; i + 1 < col.length; i++) {
        [col[i], col[i + 1]] = [col[i + 1], col[i]];
        stackColumns([col]);
        const next = orderCost(columns, nodes, links);
        if (next < cost) { cost = next; improved = true; continue; }
        [col[i], col[i + 1]] = [col[i + 1], col[i]];
        stackColumns([col]);
      }
    }
  }

  // Straighter lines: each block slides toward what it connects to, keeping its column's order and gaps; a slide that
  // would add a crossing or break the trigger rule is undone.
  const stacked = new Map([...nodes.values()].map((n) => [n, n.y]));
  for (let pass = 0; pass < 6; pass++) {
    for (const col of columns) {
      if (!col) continue;
      for (const n of col) {
        const ys = neighbors.get(n.key).map((k) => nodes.get(k)).filter((m) => m.col !== n.col).map((m) => m.y);
        if (ys.length) n.y = (n.y + ys.reduce((s, y) => s + y, 0) / ys.length) / 2;
      }
      for (let i = 1; i < col.length; i++) col[i].y = Math.max(col[i].y, col[i - 1].y + (col[i - 1].h + col[i].h) / 2 + gapBetween(col[i - 1], col[i]));
    }
  }
  if (orderCost(columns, nodes, links) > cost) for (const [n, y] of stacked) n.y = y;
}

/** The other candidate: each block slides toward the blocks it is linked to, its column kept apart (the earlier layout). */
function pullLayout(nodes, links) {
  const columns = [];
  for (const n of nodes.values()) (columns[n.col] ??= []).push(n);
  const pulls = new Map([...nodes.keys()].map((k) => [k, []]));
  for (const l of links) {
    if (!nodes.has(l.from) || !nodes.has(l.to)) continue;
    const w = l.cross ? 1 : 4;
    pulls.get(l.from).push([l.to, w]);
    pulls.get(l.to).push([l.from, w]);
  }
  const pack = (col) => {
    col.sort((a, b) => a.y - b.y);
    const want = col.map((n) => n.y);
    for (let i = 1; i < col.length; i++) col[i].y = Math.max(col[i].y, col[i - 1].y + (col[i - 1].h + col[i].h) / 2 + gapBetween(col[i - 1], col[i]));
    const drift = col.reduce((s, n, i) => s + n.y - want[i], 0) / col.length;
    for (const n of col) n.y -= drift;
  };
  for (const col of columns) if (col) pack(col);
  for (let pass = 0; pass < 6; pass++) {
    for (const col of pass % 2 ? [...columns].reverse() : columns) {
      if (!col) continue;
      for (const n of col) {
        const p = pulls.get(n.key);
        if (!p.length) continue;
        const total = p.reduce((s, [, w]) => s + w, 0);
        n.y = (n.y + p.reduce((s, [k, w]) => s + nodes.get(k).y * w, 0) / total) / 2;
      }
      pack(col);
    }
  }
}

/**
 * Orders each block's ports. On both sides, lines that cause a run (a trigger, a write, a definition) are above lines
 * that only read, so width no longer has to tell them apart; a trigger enters at the very top (D102). Within each, by
 * the height of what they connect to, to reduce crossings.
 */
function orderPorts(nodes, links) {
  const avg = (xs) => xs.reduce((s, x) => s + x, 0) / (xs.length || 1);
  for (const n of nodes.values()) {
    const outY = (p) => avg(links.filter((l) => l.from === n.key && l.outPort === p).map((l) => nodes.get(l.to).y));
    const inY = (p) => avg(links.filter((l) => l.to === n.key && l.inPort === p).map((l) => nodes.get(l.from).y));
    // Connections out of view take the top port on their side, below a reaction's trigger (D102).
    const more = (p) => (p === MORE_PORT ? -Infinity : 0);
    // Out: what it triggers or writes on top, what only reads it below (7.2).
    const readOut = (p) => (links.some((l) => l.from === n.key && l.outPort === p && l.kind !== 'read') ? 0 : 1);
    n.outs.sort((a, b) => more(a) - more(b) || readOut(a) - readOut(b) || outY(a) - outY(b) || a.localeCompare(b));
    // In: the trigger first, then the other causes, then reads.
    const rank = (p) => {
      const kinds = links.filter((l) => l.to === n.key && l.inPort === p).map((l) => l.kind);
      return kinds.some((k) => k === 'trigger' || k === 'next') ? 0 : kinds.some((k) => k !== 'read') ? 1 : 2;
    };
    n.ins.sort((a, b) => Math.min(rank(a), 1) - Math.min(rank(b), 1) || more(a) - more(b) || rank(a) - rank(b) || inY(a) - inY(b) || a.localeCompare(b));
  }
}

/**
 * How many times the routed lines cross. Lines sharing one cable (one source port) never count against each other;
 * lines into the same block do: they enter at different ports and can cross on the way there.
 */
function routedCrossings(links) {
  const segs = [];
  links.forEach((l, i) => {
    const p = l.points ?? [];
    for (let k = 0; k + 1 < p.length; k++) {
      const [a, b] = [p[k], p[k + 1]];
      segs.push({ i, a, b, net: l.net,
        x0: Math.min(a[0], b[0]), x1: Math.max(a[0], b[0]), y0: Math.min(a[1], b[1]), y1: Math.max(a[1], b[1]) });
    }
  });
  const crosses = (p1, p2, p3, p4) => {
    const d = (p2[0] - p1[0]) * (p4[1] - p3[1]) - (p2[1] - p1[1]) * (p4[0] - p3[0]);
    if (Math.abs(d) < 1e-9) return false;
    const t = ((p3[0] - p1[0]) * (p4[1] - p3[1]) - (p3[1] - p1[1]) * (p4[0] - p3[0])) / d;
    const u = ((p3[0] - p1[0]) * (p2[1] - p1[1]) - (p3[1] - p1[1]) * (p2[0] - p1[0])) / d;
    return t > 1e-6 && t < 1 - 1e-6 && u > 1e-6 && u < 1 - 1e-6;
  };
  let count = 0;
  for (let x = 0; x < segs.length; x++) {
    const s = segs[x];
    for (let y = x + 1; y < segs.length; y++) {
      const t = segs[y];
      if (s.i === t.i || (s.net && s.net === t.net)) continue;
      if (s.x1 < t.x0 || t.x1 < s.x0 || s.y1 < t.y0 || t.y1 < s.y0) continue;
      if (crosses(s.a, s.b, t.a, t.b)) count++;
    }
  }
  return count;
}

/** Time to refine a layout: views change on a click or a wheel notch, so small ones must be quick; large ones get longer. */
const layoutBudget = (nodes) => (nodes.size > 30 ? 600 : 180);

/**
 * Orders every column by the rules (D106) and routes the lines; returns what the camera must frame. Each candidate is
 * routed and scored on the real lines: crossings, then the trigger rule, then the change-rate rank.
 */
function arrangeColumns(nodes, links, center) {
  const started = performance.now();
  const budget = layoutBudget(nodes);
  for (const n of nodes.values()) n.rate = changeRate(n);
  noteInner(nodes, links, center);
  const byColumn = () => {
    const columns = [];
    for (const n of nodes.values()) (columns[n.col] ??= []).push(n);
    for (const col of columns) col?.sort((a, b) => a.y - b.y);
    return columns;
  };
  const evaluate = () => {
    for (const n of nodes.values()) n.x = n.col * 100;
    orderPorts(nodes, links);
    const extents = routeCables(nodes, links);
    const columns = byColumn();
    return { crossings: routedCrossings(links), triggers: triggerViolations(links, nodes), clumps: clumpBreaks(columns), rank: rankInversions(columns), extents };
  };
  const better = (a, b) => a.crossings - b.crossings || a.triggers - b.triggers || a.clumps - b.clumps || a.rank - b.rank;
  const save = () => new Map([...nodes.values()].map((n) => [n, n.y]));
  const restore = (ys) => { for (const [n, y] of ys) n.y = y; };

  const start = save();
  let best = null, bestYs = null;
  for (const candidate of [orderingLayout, pullLayout]) {
    restore(start);
    candidate(nodes, links);
    const score = evaluate();
    if (!best || better(score, best) < 0) { best = score; bestYs = save(); }
  }
  restore(bestYs);

  // Refine: move one block to any other slot in its column (the column restacked from its top) while that lowers the
  // score, until out of time. Moving a block several slots at once crosses plateaus that swapping neighbors cannot: a
  // trigger only satisfies rule 2 once it is above every other input, however many slots that takes.
  const restack = (col) => {
    let top = Math.min(...col.map((n) => n.y - n.h / 2));
    col.forEach((n, i) => { if (i) top += gapBetween(col[i - 1], n); n.y = top + n.h / 2; top += n.h; });
  };
  for (let improved = true; improved && performance.now() - started < budget;) {
    improved = false;
    for (const col of byColumn()) {
      if (!col || col.length < 2) continue;
      for (const block of [...col]) {
        if (performance.now() - started >= budget) break;
        let move = null;
        for (let slot = 0; slot < col.length; slot++) {
          const order = col.filter((n) => n !== block);
          order.splice(slot, 0, block);
          if (order.every((n, i) => n === col[i])) continue;
          restack(order);
          const score = evaluate();
          if (better(score, move?.score ?? best) < 0) move = { score, ys: save(), order };
          restore(bestYs);
        }
        if (move) { best = move.score; bestYs = move.ys; restore(bestYs); col.splice(0, col.length, ...move.order); improved = true; }
      }
    }
  }
  restore(bestYs);
  staggerColumns(nodes); // the order is chosen on single columns; crowded ones then split into two
  alignColumns(nodes, links, center); // then each column moves level with the selection
  const final = evaluate();
  S.layoutScore = { crossings: final.crossings, triggerViolations: final.triggers, clumpBreaks: final.clumps, rankInversions: final.rank, ms: Math.round(performance.now() - started) };
  return final.extents;
}


/**
 * What connects two or more anchors (the selection and the pinned blocks this view can show): for each ordered pair,
 * every shortest path from one to the other along the drawn lines (reads included, as for degrees). Degree 0 shows
 * only these; degree N adds what is within N degrees of each anchor. Null with fewer than two anchors.
 */
function pathsBetweenAnchors(model, center) {
  const keyOf = (id) => (model.nodes.has(id) ? id : model.nodes.has(junctionKey(id)) ? junctionKey(id) : null);
  const anchors = [...new Set([center, ...[...S.pinned].map(keyOf)].filter(Boolean))];
  if (anchors.length < 2) return null;
  const forward = new Map();
  const backward = new Map();
  const add = (m, a, b) => { if (!m.has(a)) m.set(a, []); m.get(a).push(b); };
  for (const l of model.links) { add(forward, l.from, l.to); add(backward, l.to, l.from); }
  const hops = (start, next) => {
    const distance = new Map([[start, 0]]);
    for (let frontier = [start], d = 1; frontier.length; d++) {
      const step = [];
      for (const k of frontier) for (const m of next.get(k) ?? []) if (!distance.has(m)) { distance.set(m, d); step.push(m); }
      frontier = step;
    }
    return distance;
  };
  const from = new Map(anchors.map((a) => [a, hops(a, forward)]));
  const to = new Map(anchors.map((a) => [a, hops(a, backward)]));
  const links = new Set();
  for (const a of anchors) for (const b of anchors) {
    const d = a === b ? null : from.get(a).get(b);
    if (d == null) continue;
    for (const l of model.links) {
      const x = from.get(a).get(l.from);
      const y = to.get(b).get(l.to);
      if (x != null && y != null && x + 1 + y === d) links.add(l);
    }
  }
  const visible = new Set(anchors);
  for (const l of links) { visible.add(l.from); visible.add(l.to); }
  return { visible, links: [...links], anchors };
}

/** Everything needed to draw the view at N degrees (2N + 1 columns), including the camera that frames it. */
function planView(degree, { layout = true } = {}) {
  const model = buildModel(viewMode());
  const adj = adjacency(model.links);
  const center = selectionKey(model);
  if (center) S.selected = idOfKey(center);
  // With two or more anchors (the selection and pins), degrees count out from what connects them; 0 is only that.
  // With fewer, the closest view is degree 1.
  const between = degree < WHOLE_GRAPH && center ? pathsBetweenAnchors(model, center) : null;
  if (degree === 0 && !between) degree = 1;
  const columns = programColumns(model); // the whole-program layout: only its heights are used, as a starting point
  const degrees = center ? controlFlowDegrees(model, center) : new Map();
  const visible = new Set([...degrees].filter(([, d]) => Math.abs(d) <= degree).map(([k]) => k));
  const columnOf = new Map([...visible].map((k) => [k, degrees.get(k)]));
  let canGrow = [...degrees.values()].some((d) => Math.abs(d) > degree);
  // Pinned nodes this view can show (a pinned variable has no node while variables are lines). Each pin is a center
  // too: what is within N degrees of it, upstream and downstream, is shown as well, laid out around it in the same
  // way. A pin the selection reaches sits at its degree from the selection; one further than N degrees is left out
  // (with everything around it), and zooming in to such a view is refused. A pin the selection cannot reach either
  // way gets a band of its own beyond the view, on its side of the program.
  const pinKeys = [...S.pinned].map((id) => (model.nodes.has(id) ? id : model.nodes.has(junctionKey(id)) ? junctionKey(id) : null)).filter(Boolean);
  const missingPins = [];
  const around = []; // [pin column, degrees from the pin]
  for (const k of pinKeys) {
    if (k === center) continue;
    if (!between && degrees.has(k) && Math.abs(degrees.get(k)) > degree) { missingPins.push(idOfKey(k)); continue; }
    const at = degrees.has(k) ? degrees.get(k) : (columns.col.get(k) < columns.col.get(center) ? -1 : 1) * (2 * degree + 1);
    const fromPin = controlFlowDegrees(model, k);
    around.push([at, fromPin]);
    if ([...fromPin.values()].some((d) => Math.abs(d) > degree)) canGrow = true;
  }
  // Nodes reached from the selection keep their place; the rest go with the pin fewest degrees away.
  const fromPins = new Map(); // key -> [column, degrees from that pin]
  for (const [at, fromPin] of around) {
    for (const [k, d] of fromPin) {
      if (Math.abs(d) > degree || visible.has(k)) continue;
      const best = fromPins.get(k);
      if (!best || Math.abs(d) < best[1]) fromPins.set(k, [at + d, Math.abs(d)]);
    }
  }
  for (const [k, [c]] of fromPins) {
    visible.add(k);
    columnOf.set(k, c);
  }
  // The whole graph: every node in its column of the whole-program layout, and every connection.
  const whole = degree >= WHOLE_GRAPH;
  if (whole) {
    for (const k of model.nodes.keys()) { visible.add(k); columnOf.set(k, columns.col.get(k)); }
    canGrow = false;
    missingPins.length = 0;
  }
  const unshownPins = [...S.pinned].filter((id) => !model.nodes.has(id) && !model.nodes.has(junctionKey(id)));
  // Only the links the degree count steps along are drawn. For the selection, only where that step runs one column to
  // the right as laid out: a node reached both ways (through a loop) sits on one side, so its step on the other side,
  // which would run back across the selection, is left out like any other upstream-to-downstream link. A pin's steps
  // are all drawn, wherever its neighbours sit: they are placed for the selection, so a pin's connections often run
  // within a column or back to the left (through the return trays).
  const pinFlows = around.map(([, fromPin]) => fromPin);
  // Reads are shown between nodes already in view, never followed, and only on one side of the selection: a line from
  // something upstream straight to something downstream does not run through the selection, so it is not drawn.
  const bypasses = (l) => degrees.get(l.from) < 0 && degrees.get(l.to) > 0;
  let links = model.links.filter((l) => whole || visible.has(l.from) && visible.has(l.to)
    && ((center && columnOf.get(l.to) === columnOf.get(l.from) + 1 && isDegreeStep(degrees, l, degree))
      || pinFlows.some((f) => isDegreeStep(f, l, degree))
      || (l.kind === 'read' && columnOf.get(l.to) > columnOf.get(l.from) && !bypasses(l))));
  // A node within the degree that no drawn line joins to the selection (or a pin) is left out: it would float
  // unconnected. This happens far out, where a node reached both ways sits on its nearer side and the steps that led to
  // it run on the other.
  if (!whole && center) {
    const joined = new Set([center, ...pinKeys.filter((k) => visible.has(k))]);
    const next = new Map();
    const add = (a, b) => { if (!next.has(a)) next.set(a, []); next.get(a).push(b); };
    for (const l of links) { add(l.from, l.to); add(l.to, l.from); }
    for (let frontier = [...joined]; frontier.length;) {
      const step = [];
      for (const k of frontier) for (const m of next.get(k) ?? []) if (!joined.has(m)) { joined.add(m); step.push(m); }
      frontier = step;
    }
    for (const k of [...visible]) if (!joined.has(k)) { visible.delete(k); columnOf.delete(k); }
    links = links.filter((l) => visible.has(l.from) && visible.has(l.to));
  }
  if (between) {
    // Two or more anchors: the shortest connections between them, plus what is within N degrees of each anchor (at 0,
    // only the connections). Columns follow the whole program's order, packed together.
    for (const k of between.visible) visible.add(k);
    const drawn = new Set(links);
    for (const l of between.links) if (!drawn.has(l)) links.push(l);
    links = links.filter((l) => visible.has(l.from) && visible.has(l.to));
    const packed = [...new Set([...visible].map((k) => columns.col.get(k)))].sort((p, q) => p - q);
    const index = new Map(packed.map((c, i) => [c, i]));
    columnOf.clear();
    for (const k of visible) columnOf.set(k, index.get(columns.col.get(k)));
    missingPins.length = 0;
  }
  // Connections leading out of view: counted per node and side, drawn as short stubs.
  const hiddenOut = new Map();
  const hiddenIn = new Map();
  const note = (m, key, name) => { if (!m.has(key)) m.set(key, new Set()); m.get(key).add(name); };
  for (const l of model.links) {
    if (visible.has(l.from) && !visible.has(l.to)) note(hiddenOut, l.from, idOfKey(l.to));
    if (visible.has(l.to) && !visible.has(l.from)) note(hiddenIn, l.to, idOfKey(l.from));
  }

  // Nodes, each with one port per line on either side; nodes grow to fit their ports.
  const nodes = new Map();
  for (const key of visible) {
    const m = model.nodes.get(key);
    const n = S.nodes.get(m.id);
    // dist: degrees from the nearest anchor (the selection or a pin), which decides line colors.
    const dist = Math.min(...[degrees, ...pinFlows].map((f) => (f.has(key) ? Math.abs(f.get(key)) : Infinity)));
    const node = { ...m, ins: [], outs: [], dist };
    if (m.type === 'junction') Object.assign(node, { w: 8, h: 12 });
    else if (m.type === 'start') Object.assign(node, { w: 120, h: 34 });
    else Object.assign(node, nodeSize(n));
    nodes.set(key, node);
  }
  for (const l of links) {
    const a = nodes.get(l.from);
    const b = nodes.get(l.to);
    if (!a.outs.includes(l.outPort)) a.outs.push(l.outPort);
    if (!b.ins.includes(l.inPort)) b.ins.push(l.inPort);
  }
  for (const [key, n] of nodes) {
    if (hiddenOut.has(key)) n.outs.push(MORE_PORT);
    if (hiddenIn.has(key)) n.ins.push(MORE_PORT);
  }
  for (const n of nodes.values()) {
    // Ports are a band of touching lines; a block grows only when its band outgrows it, pills a little more for the
    // curve.
    const band = Math.max(portBand(n, 'in'), portBand(n, 'out'));
    if (n.type === 'junction') n.h = Math.max(n.h, band + 12);
    else n.h = Math.max(n.h, band + (isEllipse(n) ? 22 : 18));
  }

  // Layout: one column per degree, upstream left of the selection and downstream right; the order within each column
  // follows D106, and the cable router spaces the columns.
  const shift = Math.max(0, ...[...columnOf.values()].map((c) => -c));
  for (const n of nodes.values()) Object.assign(n, { col: columnOf.get(n.key) + shift, y: columns.y.get(n.key) });
  if (!layout) return { degree, nodes, links, canGrow, missingPins, unshownPins, center };
  const extents = arrangeColumns(nodes, links, center);
  const items = [...nodes.values(), ...extents];
  const view = degree >= FIT_ALL ? fitView(items) : readableView(items, nodes.get(center)); // Fit: names may get small
  return { degree, columns: new Set(columnOf.values()).size, mode: model.mode, center, adj, nodes, links, hiddenOut, hiddenIn, view, canGrow, missingPins, unshownPins };
}

// ---- cable routing
// Lines are laid like cabling: everything leaving one port is one cable that runs as a single trunk and splits only
// where its branches leave for their blocks. Vertical runs sit in the channels between columns of blocks, packed
// TRACK apart and ordered to cross as little as possible. Cables pass a column through the gaps between blocks.
// Lines that run right to left return through a tray above or below the blocks (shortest runs innermost, so returns
// nest instead of crossing). Channels widen to fit their cables.

const TRACK = LINE_W;     // spacing between cables running together (vertical runs, lanes, trays): touching
const CHANNEL_PAD = 10;   // room between a column of blocks and its nearest cable
const MIN_CHANNEL = 24;   // the narrowest gap between two columns, twice SUB_GAP
const TRAY_GAP = 22;      // distance from the blocks to the innermost return cable
const CLEARANCE = 9;      // how close a cable may pass a block
const PALETTE_SIZE = 16;  // --hue-0..15, evenly around the color wheel
const HUE_STRIDE = 5;      // consecutive cables step 5 of 16 around the wheel, so neighbors look different

/**
 * A block's line colors, fixed per block from its place in the program: one for the lines leaving it, and the opposite
 * side of the wheel for the lines entering it.
 */
function toneOf(id, entering = false) {
  if (S.toneIndex?.version !== S.graph.version) S.toneIndex = { version: S.graph.version, of: new Map([...S.nodes.keys()].map((k, i) => [k, i])) };
  return `hue-${((S.toneIndex.of.get(id) ?? 0) * HUE_STRIDE + (entering ? PALETTE_SIZE / 2 : 0)) % PALETTE_SIZE}`;
}

/**
 * Order of the vertical runs in one channel, left to right, that crosses least. A run joins horizontal stubs that
 * leave it to the left (L) or right (R); a stub crosses another run when it passes that run within its span.
 */
function orderWires(wires) {
  const inside = (y, w) => y > w.lo + 0.5 && y < w.hi - 0.5;
  const cost = (a, b) => { // crossings between a and b when a is left of b
    let c = 0;
    for (const s of a.stubs) if (s.side === 'R' && inside(s.y, b)) c++;
    for (const s of b.stubs) if (s.side === 'L' && inside(s.y, a)) c++;
    return c;
  };
  const out = [];
  for (const w of [...wires].sort((a, b) => a.lo + a.hi - b.lo - b.hi)) {
    let c = out.reduce((s, o) => s + cost(w, o), 0); // inserted leftmost
    let best = 0, bestCost = c;
    for (let p = 0; p < out.length; p++) {
      c += cost(out[p], w) - cost(w, out[p]);
      if (c < bestCost) { bestCost = c; best = p + 1; }
    }
    out.splice(best, 0, w);
  }
  for (let pass = 0, changed = true; changed && pass < 8; pass++) {
    changed = false;
    for (let i = 0; i + 1 < out.length; i++)
      if (cost(out[i + 1], out[i]) < cost(out[i], out[i + 1])) { [out[i], out[i + 1]] = [out[i + 1], out[i]]; changed = true; }
  }
  return out;
}

/**
 * Routes every link (sets l.points, l.back, l.tone) and spaces the columns to fit the cables (sets n.x).
 * Returns points the camera must also frame (return trays, outer channels).
 */
function routeCables(nodes, links) {
  // Columns: dagre puts every node of a rank at one x.
  const colXs = [...new Set([...nodes.values()].map((n) => Math.round(n.x)))].sort((a, b) => a - b);
  const colOf = new Map(colXs.map((x, i) => [x, i]));
  const columns = colXs.map(() => ({ nodes: [], w: 0, lanes: [0, 0] }));
  for (const n of nodes.values()) {
    n.col = colOf.get(Math.round(n.x));
    const c = columns[n.col];
    c.nodes.push(n);
    c.lanes[n.lane ?? 0] = Math.max(c.lanes[n.lane ?? 0], n.w);
  }
  for (const c of columns) c.w = c.lanes[1] ? c.lanes[0] + SUB_GAP + c.lanes[1] : c.lanes[0];
  for (const c of columns) c.nodes.sort((a, b) => a.y - b.y);

  // Cables: one per port and direction (a port carries one line, or in the functions view one variable to all its
  // readers).
  const nets = new Map();
  links.forEach((l, i) => {
    const a = nodes.get(l.from);
    const b = nodes.get(l.to);
    Object.assign(l, { index: i, y1: portY(a, a.outs, l.outPort), y2: portY(b, b.ins, l.inPort), s: a.col, t: b.col });
    l.tray = b.col <= a.col;
    l.back = !!l.cross || l.tray;
    const key = `${l.from}|${l.outPort}|${l.back ? 'back' : 'fwd'}`;
    if (!nets.has(key)) nets.set(key, { key, s: a.col, y1: l.y1, links: [], pass: new Map() });
    l.net = nets.get(key);
    l.net.links.push(l);
  });

  // A cable that passes columns runs along one lane: a single height from its source channel to its last branch,
  // clear of every block it passes and of every other lane it runs beside. Longest cables first, each takes the
  // free height that crosses the fewest runs already placed, preferring the middle of its ends (measured on the
  // demo: about a fifth fewer crossings than leaving every cable straight out of its port).
  const lanes = [];
  const placed = [];
  const farOf = (net) => Math.max(-1, ...net.links.filter((l) => !l.tray).map((l) => l.t));
  // The vertical runs a cable needs, per channel, if its lane runs at height y (null: it has no lane).
  const runsOf = (net, y) => {
    const runs = [];
    for (let k = net.s; k < farOf(net); k++) {
      const ys = net.links.filter((l) => !l.tray && l.t === k + 1).map((l) => l.y2);
      if (k === net.s) ys.push(net.y1);
      if (y != null && ys.length) ys.push(y);
      if (ys.length > 1) runs.push({ k, lo: Math.min(...ys), hi: Math.max(...ys) });
    }
    return runs;
  };
  for (const net of nets.values()) if (farOf(net) === net.s + 1) placed.push({ runs: runsOf(net, null), lane: null });
  const long = [...nets.values()].filter((net) => farOf(net) > net.s + 1)
    .sort((a, b) => farOf(b) - b.s - (farOf(a) - a.s) || a.s - b.s || a.y1 - b.y1);
  for (const net of long) {
    const far = farOf(net);
    const free = (y) => {
      for (let k = net.s + 1; k < far; k++)
        for (const n of columns[k].nodes) if (Math.abs(y - n.y) < n.h / 2 + CLEARANCE) return false;
      for (const lane of lanes)
        if (Math.max(lane.s, net.s) <= Math.min(lane.far, far) - 1 && Math.abs(lane.y - y) < TRACK - 0.01) return false;
      return true;
    };
    const ends = [net.y1, ...net.links.filter((l) => !l.tray).map((l) => l.y2)].sort((a, b) => a - b);
    const want = ends[Math.floor(ends.length / 2)];
    let best = want, bestCost = Infinity;
    for (let step = 0; step < 1600; step++) {
      // Every height further out costs at least its distance: once that reaches the best, nothing further can beat it.
      if (Math.ceil(step / 2) * TRACK * 0.05 >= bestCost) break;
      const y = want + Math.ceil(step / 2) * TRACK * (step % 2 ? -1 : 1);
      if (!free(y)) continue;
      let cost = Math.abs(y - want) * 0.05;
      const mine = runsOf(net, y);
      for (const p of placed) {
        for (const r of p.runs) if (r.k > net.s && r.k < far - 1 && y > r.lo && y < r.hi) cost++;
        if (p.lane) for (const r of mine) if (r.k > p.lane.s && r.k < p.lane.far - 1 && p.lane.y > r.lo && p.lane.y < r.hi) cost++;
      }
      if (cost < bestCost) { bestCost = cost; best = y; }
    }
    const lane = { s: net.s, far, y: best };
    lanes.push(lane);
    placed.push({ runs: runsOf(net, best), lane });
    for (let k = net.s + 1; k < far; k++) net.pass.set(k, best);
  }

  // Return trays above and below everything, on the side nearer the cable's ends; shortest runs innermost.
  let top = Infinity, bottom = -Infinity;
  for (const n of nodes.values()) { top = Math.min(top, n.y - n.h / 2); bottom = Math.max(bottom, n.y + n.h / 2); }
  for (const net of nets.values()) for (const y of net.pass.values()) { top = Math.min(top, y); bottom = Math.max(bottom, y); }
  const middle = (top + bottom) / 2;
  const returning = [...nets.values()].filter((net) => net.links.some((l) => l.tray));
  for (const net of returning) {
    const ends = net.links.filter((l) => l.tray);
    net.reach = net.s - Math.min(...ends.map((l) => l.t));
    const ys = [net.y1, ...ends.map((l) => l.y2)];
    net.side = ys.reduce((s, y) => s + y, 0) / ys.length < middle ? 'top' : 'bottom';
  }
  for (const side of ['top', 'bottom']) {
    returning.filter((net) => net.side === side)
      .sort((a, b) => a.reach - b.reach || a.s - b.s || a.y1 - b.y1)
      .forEach((net, i) => { net.trayY = side === 'top' ? top - TRAY_GAP - i * TRACK : bottom + TRAY_GAP + i * TRACK; });
  }

  // Vertical runs: one per cable per channel (channel k lies right of column k; -1 is left of everything).
  const channels = new Map();
  const wire = (k, net) => {
    if (!channels.has(k)) channels.set(k, new Map());
    const m = channels.get(k);
    if (!m.has(net.key)) m.set(net.key, { net, stubs: [] });
    return m.get(net.key);
  };
  const stub = (w, y, side) => { if (!w.stubs.some((s) => s.side === side && Math.abs(s.y - y) < 0.01)) w.stubs.push({ y, side }); };
  for (const net of nets.values()) {
    const ahead = net.links.filter((l) => !l.tray);
    const far = Math.max(-1, ...ahead.map((l) => l.t));
    const yAt = (k) => (k === net.s ? net.y1 : net.pass.get(k));
    for (let k = net.s; k < far; k++) {
      const w = wire(k, net);
      stub(w, yAt(k), 'L');
      for (const l of ahead) if (l.t === k + 1) stub(w, l.y2, 'R');
      if (ahead.some((l) => l.t > k + 1)) stub(w, yAt(k + 1), 'R');
    }
    if (net.trayY != null) {
      const w = wire(net.s, net);
      stub(w, net.y1, 'L');
      stub(w, net.trayY, 'L');
      for (const l of net.links) {
        if (!l.tray) continue;
        const w2 = wire(l.t - 1, net);
        stub(w2, net.trayY, 'R');
        stub(w2, l.y2, 'R');
      }
    }
  }
  const width = new Map();
  for (const [k, m] of channels) {
    for (const w of m.values()) { const ys = w.stubs.map((s) => s.y); w.lo = Math.min(...ys); w.hi = Math.max(...ys); }
    // A lane running straight through needs no track of its own.
    const wires = [...m.values()].filter((w) => w.hi - w.lo > 0.01);
    orderWires(wires).forEach((w, i) => { w.i = i; });
    m.tracks = wires.length;
    width.set(k, Math.max(MIN_CHANNEL, CHANNEL_PAD * 2 + (wires.length - 1) * TRACK));
  }

  // Space the columns so every channel fits its cables.
  const left = new Map();
  let x = 0;
  if (channels.has(-1)) { left.set(-1, x); x += width.get(-1); }
  columns.forEach((c, k) => {
    c.x = x + c.w / 2;
    x += c.w;
    if (k < columns.length - 1 || channels.has(k)) { left.set(k, x); x += width.get(k) ?? MIN_CHANNEL; }
  });
  for (const n of nodes.values()) {
    const c = columns[n.col];
    const left = c.x - c.w / 2;
    n.x = !c.lanes[1] ? c.x : n.lane === 1 ? left + c.lanes[0] + SUB_GAP + c.lanes[1] / 2 : left + c.lanes[0] / 2;
  }
  const trackX = (k, net) => {
    const m = channels.get(k);
    return left.get(k) + width.get(k) / 2 + ((m.get(net.key).i ?? (m.tracks - 1) / 2) - (m.tracks - 1) / 2) * TRACK;
  };

  for (const l of links) {
    const a = nodes.get(l.from);
    const b = nodes.get(l.to);
    const x1 = a.x + edgeX(a, l.y1 - a.y, 'right');
    const x2 = b.x + edgeX(b, l.y2 - b.y, 'left');
    const pts = [[x1, l.y1]];
    if (l.tray) {
      const xs = trackX(l.s, l.net);
      const xt = trackX(l.t - 1, l.net);
      pts.push([xs, l.y1], [xs, l.net.trayY], [xt, l.net.trayY], [xt, l.y2]);
    } else {
      let y = l.y1;
      for (let k = l.s; k < l.t; k++) {
        const xk = trackX(k, l.net);
        const next = k + 1 === l.t ? l.y2 : l.net.pass.get(k + 1);
        pts.push([xk, y], [xk, next]);
        y = next;
      }
    }
    pts.push([x2, l.y2]);
    l.points = simplifyPolyline(pts);
  }

  // Colors: a line takes its color from whichever end is fewer degrees from the selection (or a pin): the lines leaving
  // a block share its exit color, and the lines entering it share its entry color, so everything feeding Battle is
  // Battle's entry color. On a tie, the block it leaves. Each block keeps its colors in every view; blocks in program
  // order step HUE_STRIDE round the wheel, so neighbors differ.
  for (const l of links) {
    const a = nodes.get(l.from), b = nodes.get(l.to);
    l.tone = (b.dist ?? Infinity) < (a.dist ?? Infinity) ? toneOf(idOfKey(l.to), true) : toneOf(idOfKey(l.from));
  }

  const extents = returning.map((net) => ({ x: columns[net.s].x, y: net.trayY, w: 0, h: 0 }));
  if (channels.has(-1)) extents.push({ x: 0, y: middle, w: 0, h: 0 });
  extents.push({ x, y: middle, w: 0, h: 0 });
  return extents;
}

function simplifyPolyline(pts) {
  const out = [];
  const same = (a, b) => Math.abs(a - b) < 0.01;
  for (const p of pts) {
    const last = out[out.length - 1];
    if (last && same(last[0], p[0]) && same(last[1], p[1])) continue;
    const prev = out[out.length - 2];
    if (prev && ((same(prev[0], last[0]) && same(last[0], p[0])) || (same(prev[1], last[1]) && same(last[1], p[1])))) out.pop();
    out.push(p);
  }
  return out;
}


/** The same corners, rounded. */
function roundedPath(pts, radius = 7) {
  let d = `M${pts[0][0].toFixed(1)},${pts[0][1].toFixed(1)}`;
  for (let i = 1; i < pts.length - 1; i++) {
    const [px, py] = pts[i - 1], [x, y] = pts[i], [nx, ny] = pts[i + 1];
    const d1 = Math.hypot(x - px, y - py), d2 = Math.hypot(nx - x, ny - y);
    const r = Math.min(radius, d1 / 2, d2 / 2);
    const ax = x + ((px - x) / d1) * r, ay = y + ((py - y) / d1) * r;
    const bx = x + ((nx - x) / d2) * r, by = y + ((ny - y) / d2) * r;
    d += ` L${ax.toFixed(1)},${ay.toFixed(1)} Q${x.toFixed(1)},${y.toFixed(1)} ${bx.toFixed(1)},${by.toFixed(1)}`;
  }
  const end = pts[pts.length - 1];
  return `${d} L${end[0].toFixed(1)},${end[1].toFixed(1)}`;
}

function render(options = {}) {
  if (!S.graph) return;
  loadPins();
  // Pinned nodes always stay on screen: widen the view as far as it takes to show them all.
  let plan = planView(S.degree, { layout: false });
  while (plan.missingPins.length && plan.canGrow) plan = planView(plan.degree + 1, { layout: false });
  plan = planView(plan.degree);
  if (plan.degree !== S.degree) {
    S.degree = plan.degree;
    try { localStorage.setItem('ripple-degree', String(S.degree)); } catch { /* storage unavailable */ }
  }
  drawView(plan, options);
  renderPins();
  updateDegreeLabel();
}

function itemOf(id) {
  for (const item of S.scene.nodes.values()) if (item.id === id) return item;
  return null;
}

/**
 * The drawn lines that run between the anchors (the selection and every pinned block in view), when there are two or
 * more: each lies on a path of drawn lines, in their direction, from one anchor to another. Drawn in color, on top.
 */
function linksBetweenAnchors(plan) {
  const anchors = [plan.center, ...[...S.pinned].flatMap((id) => [id, junctionKey(id)])].filter((k) => k && plan.nodes.has(k));
  const unique = [...new Set(anchors)];
  if (unique.length < 2) return new Set();
  const forward = new Map(), backward = new Map();
  const add = (m, a, b) => { if (!m.has(a)) m.set(a, []); m.get(a).push(b); };
  for (const l of plan.links) { add(forward, l.from, l.to); add(backward, l.to, l.from); }
  const reach = (start, next) => {
    const seen = new Set([start]);
    for (let frontier = [start]; frontier.length;) {
      const step = [];
      for (const k of frontier) for (const m of next.get(k) ?? []) if (!seen.has(m)) { seen.add(m); step.push(m); }
      frontier = step;
    }
    return seen;
  };
  const from = new Map(unique.map((a) => [a, reach(a, forward)]));  // what each anchor leads to
  const to = new Map(unique.map((a) => [a, reach(a, backward)]));   // what leads to each anchor
  const out = new Set();
  for (const l of plan.links)
    if (unique.some((a) => from.get(a).has(l.from) && unique.some((b) => b !== a && to.get(b).has(l.to)))) out.add(l);
  return out;
}

function drawView(plan, options = {}) {
  const { nodes, links } = plan;
  const previous = S.plan;
  S.plan = plan;
  S.tween = null;
  $('edges').classList.remove('hidden-during-glide');
  $('nodes').replaceChildren();
  $('edges').replaceChildren();
  $('markers').replaceChildren();
  $('marks').replaceChildren();
  S.scene = { nodes: new Map(), edges: new Map() };
  const errors = errorFragments();

  // ---- nodes
  for (const n of nodes.values()) {
    const graphNode = S.nodes.get(n.id);
    const kind = n.type === 'start' ? 'start' : graphNode.kind;
    const g2 = svgEl('g', { class: `node ${kind} ${n.type}`, transform: `translate(${n.x},${n.y})` });
    g2.dataset.id = n.id;
    if (LISTENER_KINDS.has(kind)) g2.classList.add('listener-kind');
    const inspected = n.id === S.selected;
    if (inspected) g2.classList.add('inspected');
    if (graphNode && S.open && graphNode.fragment === S.open.name) g2.classList.add('open');
    if (graphNode?.fragment && errors.has(graphNode.fragment)) g2.classList.add('has-error');
    if (S.highlight?.addedNodes.has(n.id)) g2.classList.add('added');
    let pulse;
    let sub = null;
    if (n.type === 'junction') {
      // A function drawn as a junction: a bar with its inputs entering on the left and its outputs leaving on the
      // right, one port per variable.
      const bar = { x: -n.w / 2, y: -n.h / 2, width: n.w, height: n.h, rx: 3 };
      g2.append(svgEl('rect', { class: 'shape', ...bar }));
      pulse = svgEl('rect', { class: 'pulse', ...bar });
      const label = svgEl('text', { class: 'junction-label', 'text-anchor': 'middle', y: -n.h / 2 - 11 });
      label.textContent = n.id;
      g2.append(pulse, label);
    } else {
      const d = shapePath(kind, n.w, n.h);
      // Per-entity variables and reactions (and folded groups) are stacks: one per entity (REACTIONS_SPEC 8.1).
      if (kind === 'perEntityListener' || kind === 'component' || kind === 'group') {
        g2.classList.add('stacked');
        g2.append(svgEl('path', { class: 'stack', d, transform: 'translate(8,-8)' }), svgEl('path', { class: 'stack', d, transform: 'translate(4,-4)' }));
      }
      if (graphNode?.defined) g2.classList.add('defined');
      g2.append(svgEl('path', { class: 'shape', d }));
      pulse = svgEl('path', { class: 'pulse', d });
      g2.append(pulse);
      const name = svgEl('text', { class: 'name', 'text-anchor': 'middle', y: -2 });
      name.textContent = n.type === 'start' ? 'frame start' : (graphNode.conflict ? '⚠ ' : '') + displayName(n.id);
      sub = svgEl('text', { class: 'sub', 'text-anchor': 'middle', y: 11 });
      if (n.type === 'start') sub.textContent = 'built-ins';
      g2.append(name, sub);
      const badges = n.type === 'start' ? [] : hubBadges(n.id);
      if (badges.length) {
        const badge = svgEl('text', { class: 'hub-badge', x: -n.w / 2 + 2, y: -n.h / 2 - 4 });
        badge.textContent = badges.join('  ');
        g2.append(badge);
      }
      if (graphNode?.fragment && errors.has(graphNode.fragment)) {
        const badge = svgEl('text', { class: 'badge-text err-badge', x: n.w / 2 - 4, y: -n.h / 2 + 2, 'text-anchor': 'end' });
        badge.textContent = '✖';
        g2.append(badge);
      }
    }
    if (n.type !== 'start') {
      g2.addEventListener('click', (e) => { e.stopPropagation(); onNodeClick(n.id); });
      // Right-click: a tap toggles the pin; holding the button opens the block's menu (pin, react to it, define it...).
      g2.addEventListener('mousedown', (e) => { if (e.button === 2) { e.preventDefault(); e.stopPropagation(); startNodeHold(n.id, e); } });
      g2.addEventListener('contextmenu', (e) => { e.preventDefault(); e.stopPropagation(); });
      g2.addEventListener('dblclick', (e) => { if (n.id.startsWith('group:')) { e.stopPropagation(); toggleFold(n.id.slice(6)); } });
      g2.addEventListener('mouseenter', (e) => showTooltip(n.id, e));
      g2.addEventListener('mousemove', moveTooltip);
      g2.addEventListener('mouseleave', hideTooltip);
    }
    if (S.pinned.has(n.id)) {
      g2.classList.add('pinned');
      // A pin head on the top-right corner, over the outline.
      const pin = svgEl('g', { class: 'pin-badge', transform: `translate(${n.w / 2 - 3},${-n.h / 2 - 1})` });
      pin.append(svgEl('line', { x1: 0, y1: 0, x2: 4, y2: 6 }), svgEl('circle', { cx: 0, cy: 0, r: 4 }));
      g2.append(pin);
    }
    $('nodes').append(g2);
    S.scene.nodes.set(n.key, { id: n.id, g: g2, pulse, sub: n.type === 'start' ? null : sub, w: n.w, h: n.h, x: n.x, y: n.y });
  }

  // ---- lines
  const groups = new Map(); // group -> paths, for hover highlighting
  // Lines touching the inspected node are drawn last and at full strength; the rest are context, faded. Lines run
  // touching wherever they run together (ports and channels), so they have no casing: one would paint over its
  // neighbors.
  const focused = (l) => l.from === plan.center || l.to === plan.center;
  const between = linksBetweenAnchors(plan);
  const rankOf = (l) => (between.has(l) ? 2 : focused(l) ? 1 : 0); // drawn in this order, so the between lines are on top
  [...links].sort((p, q) => rankOf(p) - rankOf(q)).forEach((l) => {
    const a = nodes.get(l.from);
    // Routed by routeCables; every line has rounded corners.
    const d = roundedPath(l.points);
    // With lines between anchors, those are the colored ones; every other line is context.
    const look = between.size ? (between.has(l) ? 'focus between' : 'context') : focused(l) ? 'focus' : 'context';
    const path = svgEl('path', { class: `edge link ${l.kind} ${look}`, d });
    path.dataset.tone = l.tone;
    path.style.setProperty('--c', `var(--${l.tone})`);
    if (l.keys.some((k) => S.edgesByKey.get(k)?.kind === 'next')) path.classList.add('deferred'); // next frame: dashed
    // A write that adds (+=, merging with other writers) is dotted; a write that sets is solid.
    if (l.keys.some((k) => { const e = S.edgesByKey.get(k); return (e?.kind === 'write' || e?.kind === 'spawnInit') && e.mark === 'add'; })) path.classList.add('adds');
    if (a.type === 'start') path.classList.add('from-start');
    if (S.refSelection?.type === 'edge' && l.keys.includes(S.refSelection.key)) path.classList.add('selected');
    $('edges').append(path);
    if (!groups.has(l.group)) groups.set(l.group, []);
    groups.get(l.group).push(path);
    for (const key of l.keys) {
      if (!S.scene.edges.has(key) && S.edgesByKey.has(key)) S.scene.edges.set(key, { edge: S.edgesByKey.get(key), els: [] });
      S.scene.edges.get(key)?.els.push(path);
    }
    const hit = svgEl('path', { class: 'link-hit', d });
    hit.addEventListener('mouseenter', (e) => { for (const p of groups.get(l.group)) p.classList.add('hl'); showLinkTooltip(l, e); });
    hit.addEventListener('mousemove', moveTooltip);
    hit.addEventListener('mouseleave', () => { for (const p of groups.get(l.group)) p.classList.remove('hl'); hideTooltip(); });
    hit.addEventListener('click', (e) => { e.stopPropagation(); onLinkClick(l); });
    $('edges').append(hit);
  });

  // ---- stubs for connections that lead out of view: the top port on their side, with a count
  for (const [map, side] of [[plan.hiddenOut, 'out'], [plan.hiddenIn, 'in']]) {
    for (const [key, names] of map) {
      const n = nodes.get(key);
      if (!n) continue;
      const y = portY(n, side === 'out' ? n.outs : n.ins, MORE_PORT);
      const x = n.x + edgeX(n, y - n.y, side === 'out' ? 'right' : 'left');
      const d = side === 'out' ? `M${x},${y} h8` : `M${x - 8},${y} H${x}`;
      const stub = svgEl('path', { class: 'edge stub', d });
      const label = svgEl('text', { class: 'stub-label', x: side === 'out' ? x + 10 : x - 10, y: y + 3, 'text-anchor': side === 'out' ? 'start' : 'end' });
      label.textContent = `+${names.size}`;
      const hit = svgEl('path', { class: 'link-hit', d });
      hit.addEventListener('mouseenter', (e) => fillTooltip(side === 'out' ? 'Leads out of view' : 'Comes from out of view',
        [[side === 'out' ? 'to' : 'from', [...names].join(', ')], ['', 'zoom out (−, wheel down) to show them']], e));
      hit.addEventListener('mousemove', moveTooltip);
      hit.addEventListener('mouseleave', hideTooltip);
      $('edges').append(stub, label, hit);
    }
  }

  for (const se of S.scene.edges.values())
    if (S.highlight?.addedEdges.has(se.edge.key)) edgeClass(se, true, 'added');

  restyleActivity(performance.now());
  updateLabels();
  if (typeof drawProposedEdges === 'function') drawProposedEdges(); // the unsaved edit's ghost edges (lang.js)
  renderVariables(); // the list follows views, not live messages (D107)

  // Camera: always frame the whole window. Moving between views glides the nodes that stay on screen.
  const from = previous && previous.mode === plan.mode && !options.instant && !reducedMotion.matches ? previous : null;
  const glide = [];
  if (from) {
    for (const [key, item] of S.scene.nodes) {
      const before = from.nodes.get(key);
      if (before) glide.push({ item, from: [before.x, before.y], to: [item.x, item.y] });
      else item.g.classList.add('entering');
    }
  }
  $('graph').classList.toggle('pannable', !!plan.view.pannable); // the grab cursor only when there is somewhere to pan
  if (from && glide.length) {
    $('edges').classList.add('hidden-during-glide');
    const tween = { t0: performance.now(), fromView: { ...S.view }, toView: plan.view, glide };
    S.tween = tween;
    // Finish even if animation frames are not delivered (background tab): never leave lines hidden.
    setTimeout(() => { if (S.tween === tween) stepTween(tween.t0 + TWEEN_MS); }, TWEEN_MS + 60);
  } else {
    S.view = { ...plan.view };
    applyView();
  }
}

/** Advances the camera/node glide; called from the animation loop. */
function stepTween(now) {
  const t = S.tween;
  const f = Math.min(1, (now - t.t0) / TWEEN_MS);
  const e = f < 0.5 ? 2 * f * f : 1 - Math.pow(-2 * f + 2, 2) / 2;
  const lerp = (a, b) => a + (b - a) * e;
  S.view = { k: lerp(t.fromView.k, t.toView.k), x: lerp(t.fromView.x, t.toView.x), y: lerp(t.fromView.y, t.toView.y) };
  applyView();
  for (const { item, from, to } of t.glide) item.g.setAttribute('transform', `translate(${lerp(from[0], to[0])},${lerp(from[1], to[1])})`);
  if (f >= 1) {
    S.tween = null;
    $('edges').classList.remove('hidden-during-glide');
    for (const item of S.scene.nodes.values()) item.g.classList.remove('entering');
  }
}

function showLinkTooltip(link, event) {
  if (link.via && isVariable(link.via)) {
    showVariableTooltip(link.via, event, link);
  } else if (link.via && isListener(link.via)) {
    const from = idOfKey(link.from);
    showTooltip(link.via, event, from === START
      ? `this line is ${link.via}: it writes ${idOfKey(link.to)}`
      : `this line is ${link.via}: it reads ${from} and writes ${idOfKey(link.to)}`);
  } else {
    const e = S.edgesByKey.get(link.keys[0]);
    const variable = isVariable(e.from) ? e.from : e.to;
    showVariableTooltip(variable, event, link);
  }
}

function showVariableTooltip(variable, event, link) {
  const n = S.nodes.get(variable);
  const v = S.values[variable];
  const writers = S.edges.filter((e) => e.to === variable && (e.kind === 'write' || e.kind === 'spawnInit')).map((e) => e.from);
  const readers = S.edges.filter((e) => e.from === variable && isInto(e)).map((e) => e.to);
  const rows = [['kind', KIND_LABEL[n.kind]]];
  if (n.type) rows.push(['type', n.type]);
  rows.push([n.kind === 'component' ? 'entities' : 'value', v === undefined ? '—' : typeof v === 'object' ? JSON.stringify(v).slice(0, 160) : String(v)]);
  rows.push(['writes/s', formatRate(writeRate(variable))]);
  rows.push(['changes/s', formatRate(rateOf(variable))]);
  const marked = S.edges.filter((e) => e.to === variable && (e.kind === 'write' || e.kind === 'spawnInit')).map((e) => `${e.from} (${e.mark ?? 'set'})`);
  rows.push(['written by', marked.join(', ') || (n.world === 'input' ? 'the world' : '—')]);
  const onSet = S.edges.filter((e) => e.from === variable && isTrigger(e) && e.mark === 'write').map((e) => displayName(e.to));
  const onChange = S.edges.filter((e) => e.from === variable && isTrigger(e) && e.mark === 'change').map((e) => displayName(e.to));
  const reads = S.edges.filter((e) => e.from === variable && e.kind === 'read').map((e) => e.to);
  if (onSet.length) rows.push(['runs on every write', onSet.join(', ')]);
  if (onChange.length) rows.push(['runs when it changes', onChange.join(', ')]);
  rows.push(['read by', reads.join(', ') || '—']);
  if (link?.cross) rows.push(['this line', 'carries last frame’s value']);
  if (n.conflict) rows.push(['note', '⚠ set by more than one function, and its settled value is used']);
  fillTooltip(variable, rows, event);
}

function onLinkClick(link) {
  if (link.via && isVariable(link.via)) { selectVariable(link.via); switchTab('references'); }
  else if (link.via && isListener(link.via)) select(link.via);
  else selectEdge(link.keys[0]);
}

function updateDegreeLabel() {
  const label = $('degree-label');
  if (!label) return;
  const n = S.degree;
  const whole = n >= WHOLE_GRAPH;
  const fitted = n >= FIT_ALL;
  label.textContent = fitted ? 'Fit' : whole ? 'All' : `${n}°`;
  label.title = n === 0 ? `Showing only what connects ${S.selected ?? 'the selection'} and the pinned blocks: every shortest way from one to another`
    : fitted ? 'The whole program fitted on screen, names as small as that takes' : whole ? 'Showing the whole program: every node and every connection, names kept readable (drag to pan)' : `Showing what is within ${n} degree${n === 1 ? '' : 's'} of ${S.selected ?? 'the selection'} along control flow, one column `
    + 'per degree: what feeds it to the left, what it affects to the right';
  $('inspecting').textContent = S.selected ? `Inspecting ${displayName(S.selected)}` : '';
}

/**
 * Zoom: one degree of control flow (one column each side) at a time. A step that would show exactly the same nodes
 * (the view already holds everything within reach) is skipped.
 */
function changeDegree(delta) {
  if (!S.graph) return;
  // Past the widest degree view is the whole graph, then the whole graph fitted on screen; zooming in steps back.
  if (delta > 0 && S.degree >= FIT_ALL) { showToast('The whole program is already fitted on screen'); return; }
  if (delta > 0 && S.degree >= WHOLE_GRAPH) { showDegree(planView(FIT_ALL)); return; }
  if (delta < 0 && S.degree >= FIT_ALL) { showDegree(planView(WHOLE_GRAPH)); return; }
  if (delta > 0 && !S.plan?.canGrow) { showDegree(planView(WHOLE_GRAPH)); return; }
  if (delta < 0 && S.degree >= WHOLE_GRAPH) { showDegree(widestView()); return; }
  const shown = (plan) => [...plan.nodes.keys()].sort().join('|');
  const current = S.plan ? shown(S.plan) : '';
  let target = S.degree;
  let plan;
  do {
    target += delta;
    if (target < 0) { showToast('Closest view: only what connects the inspected block and the pinned ones'); return; }
    if (target === 0) { // only what connects the anchors: needs a pin besides the selection
      plan = planView(0);
      if (plan.degree !== 0) { showToast(`Closest view: ${S.selected}, what feeds it and what it affects (pin another block to see only what connects them)`); return; }
      if (!plan.links.length) showToast(`Nothing connects ${plan.nodes.size === 2 ? [...plan.nodes.keys()].map((k) => displayName(idOfKey(k))).join(' and ') : 'the inspected and pinned blocks'}`);
      showDegree(plan);
      return;
    }
    plan = planView(target, { layout: false }); // only which blocks it shows: laid out once chosen
    if (delta < 0 && plan.missingPins.length) {
      showToast(`Zooming in would push pinned ${plan.missingPins.join(', ')} out of view (right-click it to unpin)`);
      return;
    }
  } while (shown(plan) === current && (delta < 0 ? target > 1 : plan.canGrow));
  showDegree(planView(target));
}

function showDegree(plan) {
  S.degree = plan.degree;
  drawView(plan);
  try { localStorage.setItem('ripple-degree', String(S.degree)); } catch { /* storage unavailable */ }
  updateDegreeLabel();
}

/** The widest degree view: everything the selection and the pins reach, either way. */
function widestView() {
  let plan = planView(1, { layout: false });
  for (let d = 2; d < WHOLE_GRAPH && plan.canGrow; d++) plan = planView(d, { layout: false });
  return planView(plan.degree);
}

/** Clear: zoom all the way out, to the whole graph fitted on screen. */
function overview() {
  showDegree(planView(FIT_ALL));
  showToast('The whole program, every connection');
}

// ---- pins: nodes kept on screen whatever is selected; zooming in may not push one out of view

function loadPins() {
  if (S.pinnedProgram === S.graph.program) return;
  S.pinnedProgram = S.graph.program;
  try { S.pinned = new Set(JSON.parse(localStorage.getItem(`ripple-pinned:${S.graph.program}`)) ?? []); } catch { S.pinned = new Set(); }
  for (const id of [...S.pinned]) if (!S.nodes.has(id)) S.pinned.delete(id); // removed from the program
}

function togglePin(id) {
  if (!id || !S.nodes.has(id)) return;
  if (S.pinned.has(id)) S.pinned.delete(id);
  else S.pinned.add(id);
  try { localStorage.setItem(`ripple-pinned:${S.graph.program}`, JSON.stringify([...S.pinned])); } catch { /* storage unavailable */ }
  const before = S.degree;
  render();
  if (!S.pinned.has(id)) showToast(`Unpinned ${id}`);
  else showToast(`Pinned ${id}: ${S.degree > before ? 'zoomed out to keep it on screen' : 'it stays on screen'} (tap right-click again to unpin)`);
}

/** The list of pinned nodes in the toolbar. */
function renderPins() {
  const list = $('pins');
  if (!list) return;
  list.replaceChildren(...[...S.pinned].map((id) => {
    const chip = document.createElement('span');
    chip.className = 'pin';
    chip.title = S.plan?.unshownPins.includes(id) ? `${id} cannot be shown while ${isVariable(id) ? 'variables' : 'functions'} are hidden` : `Inspect ${id}`;
    if (S.plan?.unshownPins.includes(id)) chip.classList.add('unavailable');
    const name = document.createElement('span');
    name.textContent = id;
    name.onclick = () => select(id, { openCode: false });
    const remove = document.createElement('button');
    remove.textContent = '×';
    remove.title = `Unpin ${id}`;
    remove.onclick = () => togglePin(id);
    chip.append(name, remove);
    return chip;
  }));
}

/** Makes a node (function or variable) the center of the view. */
function select(id, { openCode = true, fromHistory = false, fromInspector = false } = {}) {
  if (!S.nodes.has(id)) return;
  // View history, like a browser's: each new selection is a step; going back and selecting something new drops the
  // steps ahead.
  if (!fromHistory && id !== S.selected) {
    if (S.selected) {
      S.viewBack.push(S.selected);
      if (S.viewBack.length > 100) S.viewBack.shift();
    }
    S.viewForward = [];
  }
  S.selected = id;
  try { localStorage.setItem(`ripple-selected:${S.graph.program}`, id); } catch { /* storage unavailable */ }
  render();
  // A variable opens in the inspector; a reaction opens its code (and is what the inspector shows when asked).
  if (isVariable(id)) {
    selectVariable(id);
    // The Code tab shows the variable's code (every fragment that writes it), unless that would throw away edits.
    const clean = !sliceDirtyNames().length && (!S.open || ed?.getValue() === S.open.loaded);
    if (openCode || clean) openSlice(id, { show: false });
    if (!fromInspector) inspect({ kind: 'variable', id }, { show: S.panel !== 'code' && (S.panel !== 'variables' || openCode) });
    return;
  }
  if (!fromInspector && !id.startsWith('group:')) inspect({ kind: 'reaction', id }, { show: S.panel === 'inspect' });
  const fragment = S.nodes.get(id)?.fragment;
  if (!fragment) { if (S.panel === 'code') switchTab('inspect'); return; } // a folded group: no code of its own
  // A reaction shows its code, unless that would throw away unsaved edits to another fragment.
  if (openCode || !S.open || ed?.getValue() === S.open.loaded) openFragment(fragment, undefined, { show: openCode || S.panel === 'code' });
}

/** Back (mouse button 4) and forward (mouse button 5) through the nodes inspected before. */
function viewHistory(direction) {
  const from = direction === 'back' ? S.viewBack : S.viewForward;
  const to = direction === 'back' ? S.viewForward : S.viewBack;
  while (from.length) {
    const id = from.pop();
    if (!S.nodes.has(id) || id === S.selected) continue; // removed since, or already shown
    if (S.selected) to.push(S.selected);
    select(id, { openCode: false, fromHistory: true });
    return;
  }
}

function initViewHistory() {
  // As in browsers: mouse button 4 (event button 3) goes back, mouse button 5 (event button 4) goes forward.
  const buttons = { 3: 'back', 4: 'forward' };
  window.addEventListener('mouseup', (e) => {
    if (!(e.button in buttons)) return;
    e.preventDefault();
    viewHistory(buttons[e.button]);
  });
  // Keep the browser itself from navigating the page on those buttons.
  window.addEventListener('mousedown', (e) => { if (e.button in buttons) e.preventDefault(); });
  window.addEventListener('auxclick', (e) => { if (e.button in buttons) e.preventDefault(); });
}

/** Arrow keys: left = something that feeds the selection, right = something it feeds, up/down = neighbors in the same column. */
function navigate(direction) {
  if (!S.plan) return;
  const { nodes, adj, center } = S.plan;
  const current = nodes.get(center);
  if (!current) return;
  const selectable = (key) => nodes.has(key) && nodes.get(key).type !== 'start';
  let candidates;
  if (direction === 'left') candidates = [...(adj.inn.get(center) ?? [])].filter(selectable);
  else if (direction === 'right') candidates = [...(adj.out.get(center) ?? [])].filter(selectable);
  else {
    const up = direction === 'up';
    const others = [...nodes.values()].filter((n) => n.type !== 'start' && n.key !== center && (up ? n.y < current.y : n.y > current.y));
    const column = others.filter((n) => Math.abs(n.x - current.x) < 30);
    candidates = (column.length ? column : others).map((n) => n.key);
  }
  if (candidates.length === 0) {
    showToast(direction === 'left' ? `Nothing in view feeds ${S.selected}` : direction === 'right' ? `Nothing in view reads from ${S.selected}` : 'Nothing further in that direction');
    return;
  }
  const distance = (key) => {
    const n = nodes.get(key);
    return Math.abs(n.y - current.y) + (direction === 'up' || direction === 'down' ? Math.abs(n.x - current.x) * 0.5 : 0);
  };
  candidates.sort((a, b) => distance(a) - distance(b) || a.localeCompare(b));
  select(idOfKey(candidates[0]), { openCode: false });
}

/** Turns a node kind on or off; at least one kind stays visible. */
function setShow(kind, on) {
  const next = { ...S.show, [kind]: on };
  if (!next.variables && !next.functions) { showToast('Show at least variables or reactions'); return; }
  S.show = next;
  try { localStorage.setItem('ripple-show', JSON.stringify(next)); } catch { /* storage unavailable */ }
  for (const button of document.querySelectorAll('[data-show]')) button.setAttribute('aria-pressed', String(S.show[button.dataset.show]));
  document.body.classList.toggle('show-variables', S.show.variables);
  document.body.classList.toggle('show-functions', S.show.functions);
  hideTooltip();
  S.plan = null;
  render();
}

// ------------------------------------------------------------------ labels and tooltips

/**
 * A value as a short label (at most `max` characters): numbers rounded, vectors as (x, y, z), records as compact JSON,
 * arrays of plain values as their first few items with a count, arrays of records as "n × {Field, Field, …}".
 */
function formatValue(v, max = 40) {
  const cut = (s) => (s.length > max ? s.slice(0, max - 1) + '…' : s);
  if (v === undefined) return '';
  if (v === null) return 'null';
  if (typeof v === 'number') return Number.isInteger(v) ? String(v) : v.toFixed(2);
  if (typeof v === 'boolean') return String(v);
  if (typeof v === 'string') return cut(v);
  if (Array.isArray(v)) {
    if (v.length === 0) return '—';
    if (v.every((x) => x === null || typeof x !== 'object')) {
      const shown = v.slice(0, 8).map((x) => formatValue(x, 12)).join(' ');
      return cut(v.length > 8 ? `${v.length} items: ${shown} …` : shown);
    }
    const first = v.find((x) => x && typeof x === 'object');
    const fields = first && !Array.isArray(first) ? Object.keys(first) : [];
    return cut(`${v.length} × ${fields.length ? `{${fields.slice(0, 3).join(', ')}${fields.length > 3 ? ', …' : ''}}` : '[…]'}`);
  }
  const keys = Object.keys(v);
  if ('X' in v && 'Y' in v && (keys.length === 2 || (keys.length === 3 && 'Z' in v)))
    return `(${[v.X, v.Y, v.Z].filter((x) => x !== undefined).map((x) => formatValue(x)).join(', ')})`;
  return cut(JSON.stringify(v));
}

function formatRate(rate) {
  if (rate === 0) return '0';
  if (rate < 1) return rate.toFixed(1);
  return String(Math.round(rate));
}

/** Runs (listeners) or changes (variables) per second over the sliding window. */
function rateOf(id, now = performance.now()) {
  const a = S.activity.get(id);
  if (!a) return 0;
  while (a.samples.length && now - a.samples[0].t > WINDOW_MS) a.samples.shift();
  let n = 0;
  for (const s of a.samples) n += s.n;
  return n / (WINDOW_MS / 1000);
}

function averageMs(id) {
  const a = S.activity.get(id);
  if (!a) return null;
  let n = 0, ms = 0;
  for (const s of a.samples) { n += s.n; ms += s.ms ?? 0; }
  return n ? ms / n : null;
}

/** Writes per second (happenings), as opposed to changes per second. */
const writeRate = (id) => rateOf('write:' + id);

function variableLabel(id) {
  return nodeLabel(S.values[id], S.nodes.get(id)?.kind === 'component');
}

function updateLabels() {
  const now = performance.now();
  for (const item of S.scene.nodes.values()) {
    const id = item.id;
    if (!item.sub) continue;
    let text;
    if (isVariable(id)) text = variableLabel(id);
    else {
      const rate = rateOf(id, now);
      text = rate === 0 ? 'idle' : `${formatRate(rate)}/s`;
    }
    if (item.sub.textContent !== text) item.sub.textContent = text;
  }
}

function showTooltip(id, event, note) {
  const n = S.nodes.get(id);
  const a = S.activity.get(id);
  const rows = [['kind', kindText(n) ?? n.kind]];
  if (n.type) rows.push(['type', n.type]);
  if (isVariable(id)) {
    rows.push(['writes/s', formatRate(writeRate(id))]);
    rows.push(['changes/s', formatRate(rateOf(id))]);
    rows.push(['last changed', a?.lastFrame != null ? `frame ${a.lastFrame}` : '—']);
    const v = S.values[id];
    rows.push([n.kind === 'component' ? 'entities' : 'value', v === undefined ? '—' : typeof v === 'object' ? JSON.stringify(v).slice(0, 160) : String(v)]);
    if (n.world) rows.push(['world', n.world === 'input' ? 'input: written by the host' : 'output: read by the host after every frame']);
    if (n.defined) rows.push(['defined from', S.edges.filter((e) => e.to === id && e.kind === 'defines').map((e) => e.from).join(', ') || '—']);
  } else {
    const triggers = S.edges.filter((e) => e.to === id && isTrigger(e));
    if (triggers.length) rows.push(['runs', triggers.map((e) => (e.kind === 'next' ? 'at the start of the next frame, ' : '') + (e.mark === 'write' ? `on every write to ${e.from}` : `when ${e.from} changes`)).join(', or ')]);
    rows.push(['runs/s', formatRate(rateOf(id))]);
    rows.push(['last ran', a?.lastFrame != null ? `frame ${a.lastFrame}` : '—']);
    const ms = averageMs(id);
    rows.push(['avg duration', ms == null ? '—' : `${ms.toFixed(3)} ms`]);
    if (n.kind === 'perEntityListener') rows.push(['entities last frame', a?.entities ?? '—']);
  }
  if (note) rows.push(['copy', note]);
  if (n.kind === 'group') rows.splice(1, rows.length - 1, ['members', n.members.map(displayName).join(', ')], ['', 'double-click to expand']);
  fillTooltip(displayName(id), rows, event);
}

function fillTooltip(title, rows, event) {
  const tip = $('tooltip');
  const h = document.createElement('h4');
  h.textContent = title;
  const dl = document.createElement('dl');
  for (const [k, v] of rows) {
    const dt = document.createElement('dt');
    dt.textContent = k;
    const dd = document.createElement('dd');
    dd.textContent = v;
    dl.append(dt, dd);
  }
  tip.replaceChildren(h, dl);
  tip.hidden = false;
  moveTooltip(event);
}

function moveTooltip(event) {
  const tip = $('tooltip');
  const pane = $('graph-pane').getBoundingClientRect();
  let x = event.clientX - pane.left + 14;
  let y = event.clientY - pane.top + 14;
  if (x + tip.offsetWidth > pane.width - 4) x -= tip.offsetWidth + 28;
  if (y + tip.offsetHeight > pane.height - 4) y -= tip.offsetHeight + 28;
  tip.style.left = `${x}px`;
  tip.style.top = `${y}px`;
}

function hideTooltip() { $('tooltip').hidden = true; }

// ------------------------------------------------------------------ pan and zoom

function applyView() {
  const { k, x, y } = S.view;
  $('viewport').setAttribute('transform', `translate(${x},${y}) scale(${k})`);
}

/**
 * The camera that frames all of `items` in the graph pane, leaving room for the toolbar row at the top.
 * Returns the raw scale (callers decide what is too small); `unknown` when the pane has no size yet.
 */
function fitView(items) {
  const svg = $('graph').getBoundingClientRect();
  if (items.length === 0 || svg.width < 50 || svg.height < 50) return { k: 1, x: 0, y: 0, unknown: true };
  let minX = Infinity, minY = Infinity, maxX = -Infinity, maxY = -Infinity;
  for (const it of items) {
    minX = Math.min(minX, it.x - it.w / 2 - 10); maxX = Math.max(maxX, it.x + it.w / 2 + 30);
    minY = Math.min(minY, it.y - it.h / 2 - 24); maxY = Math.max(maxY, it.y + it.h / 2 + 30);
  }
  const top = 44, side = 24, bottom = 34; // toolbar row above; hint and legend button below
  const k = Math.min(1.4, (svg.width - side * 2) / (maxX - minX || 1), (svg.height - top - bottom) / (maxY - minY || 1));
  return { k, x: (svg.width - (maxX + minX) * k) / 2, y: top + (svg.height - top - bottom - (maxY - minY) * k) / 2 - minY * k,
    box: { minX, maxX, minY, maxY } };
}

/** The smallest scale the camera goes to: names stay about 10 px tall. A view larger than that is panned, not shrunk. */
const MIN_SCALE = 0.9;

/**
 * The camera for a view: it frames everything when that keeps names readable (MIN_SCALE). Otherwise it stays at that
 * scale, centered on `focus` (the selection) along whichever direction does not fit, as far as that leaves no empty
 * margin past the view's edge; drag the background to pan.
 */
function readableView(items, focus) {
  const fit = fitView(items);
  if (fit.unknown || fit.k >= MIN_SCALE) return fit;
  const svg = $('graph').getBoundingClientRect();
  const k = MIN_SCALE;
  const { minX, maxX, minY, maxY } = fit.box;
  const axis = (lo, hi, from, to, at) => {
    if ((hi - lo) * k <= to - from) return from + (to - from - (hi - lo) * k) / 2 - lo * k;
    return Math.min(from - lo * k, Math.max(to - hi * k, (from + to) / 2 - at * k));
  };
  const top = 44, side = 24, bottom = 34;
  return { k, x: axis(minX, maxX, side, svg.width - side, focus?.x ?? (minX + maxX) / 2),
    y: axis(minY, maxY, top, svg.height - bottom, focus?.y ?? (minY + maxY) / 2), box: fit.box, pannable: true };
}

/** A panned camera kept from leaving the view: an edge of what is drawn can come to the pane's edge, no further. */
function clampPan(v) {
  const box = S.plan?.view?.box;
  if (!box) return v;
  const svg = $('graph').getBoundingClientRect();
  const top = 44, side = 24, bottom = 34;
  const axis = (pos, lo, hi, from, to) => ((hi - lo) * v.k <= to - from ? pos : Math.min(from - lo * v.k, Math.max(to - hi * v.k, pos)));
  return { ...v, x: axis(v.x, box.minX, box.maxX, side, svg.width - side), y: axis(v.y, box.minY, box.maxY, top, svg.height - bottom) };
}

/** The camera frames itself: the wheel widens or narrows the window of columns, and a resize re-plans the view. */
function initPanZoom() {
  const svg = $('graph');
  let wheelAccum = 0;
  let wheelAt = 0;
  svg.addEventListener('wheel', (e) => {
    e.preventDefault();
    // Whole steps only. Accumulate small (trackpad) deltas; at most one step per notch.
    const now = performance.now();
    if (now - wheelAt > 400) wheelAccum = 0;
    wheelAccum += e.deltaY;
    if (Math.abs(wheelAccum) < 60 || now - wheelAt < 220) return;
    wheelAt = now;
    changeDegree(wheelAccum > 0 ? 1 : -1);
    wheelAccum = 0;
  }, { passive: false });
  svg.addEventListener('contextmenu', (e) => e.preventDefault());
  initInsertGesture(svg);
  let resizeTimer = null;
  new ResizeObserver(() => {
    clearTimeout(resizeTimer);
    resizeTimer = setTimeout(() => render({ instant: true }), 120); // the widest window that fits may change
  }).observe(svg);
  // Dragging (left or middle button) pans: a view too large to frame at a readable size is shown at MIN_SCALE around
  // the selection, and the rest is a drag away. A drag may start anywhere, on a block or a line too (in a dense view
  // there is little bare background); a press that does not move is still a click.
  let drag = null, panned = false;
  svg.addEventListener('click', (e) => { if (panned) e.stopPropagation(); }, true); // a drag is not a click
  svg.addEventListener('pointerdown', (e) => {
    if ((e.button !== 0 && e.button !== 1) || S.tween || !S.plan?.view?.pannable) return; // all on screen: nothing to pan to
    if (e.button === 1) e.preventDefault(); // no autoscroll
    drag = { x: e.clientX, y: e.clientY, vx: S.view.x, vy: S.view.y, moved: false };
  });
  window.addEventListener('pointermove', (e) => {
    if (!drag) return;
    const dx = e.clientX - drag.x, dy = e.clientY - drag.y;
    if (!drag.moved && Math.hypot(dx, dy) < 4) return;
    if (!drag.moved) { drag.moved = true; svg.classList.add('panning'); hideTooltip(); }
    S.view = clampPan({ ...S.view, x: drag.vx + dx, y: drag.vy + dy });
    applyView();
  });
  window.addEventListener('pointerup', () => {
    if (drag?.moved) { panned = true; setTimeout(() => { panned = false; }, 0); }
    drag = null;
    svg.classList.remove('panning');
  });
  // A plain click on the background drops an edge selection.
  svg.addEventListener('click', (e) => {
    if (e.target.closest('.node') || e.target.classList.contains('link-hit')) return;
    if (S.refSelection?.type === 'edge') {
      S.refSelection = null;
      for (const se of S.scene.edges.values()) edgeClass(se, false, 'selected');
      renderReferences();
    }
  });
}

// ------------------------------------------------------------------ activity (live mode)

function activityOf(id) {
  let a = S.activity.get(id);
  if (!a) S.activity.set(id, a = { samples: [], lastFrame: null, lastPulse: -Infinity, pulseAt: null, entities: null });
  return a;
}

/**
 * Activity on the graph is quiet on purpose: a node that ran or changed in the last two seconds gets a brighter outline
 * (its rate is in its label), and something rare gets one soft pulse. Nothing flows along the lines.
 */
function restyleActivity(now) {
  for (const item of S.scene.nodes.values()) {
    const active = S.mode === 'live' && S.nodes.has(item.id) && rateOf(item.id, now) > 0;
    item.g.classList.toggle('active', active);
  }
}

/** A brief brightening; never more than 3 per second per element, and none with reduced motion. */
function pulse(id, now) {
  if (reducedMotion.matches) return;
  const a = activityOf(id);
  if (now - a.lastPulse < PULSE_GAP_MS) return;
  a.lastPulse = now;
  a.pulseAt = now;
}

/** Live activity: rates (runs and changes per second), durations and entity counts, from each message. */
function onLiveActivity(msg) {
  const now = performance.now();
  for (const [name, runs] of Object.entries(msg.runs ?? {})) {
    const a = activityOf(name);
    a.samples.push({ t: now, n: runs, ms: (msg.durations?.[name] ?? 0) * runs });
    a.lastFrame = msg.frame;
    if (msg.entities?.[name] != null) a.entities = msg.entities[name];
    if (rateOf(name, now) < RARE_RATE) pulse(name, now);
  }
  for (const [variable, count] of Object.entries(msg.variableChanges ?? {})) {
    const a = activityOf(variable);
    a.samples.push({ t: now, n: count });
    a.lastFrame = msg.frame;
    if (rateOf(variable, now) < RARE_RATE) pulse(variable, now);
  }
  for (const [variable, count] of Object.entries(msg.happenings ?? {})) activityOf('write:' + variable).samples.push({ t: now, n: count });
  restyleActivity(now);
}

/** The single animation loop: node pulse decay, camera glide, and the panels' slow refreshes. */
function tick(now) {
  for (const item of S.scene.nodes.values()) {
    const a = S.activity.get(item.id);
    if (!a || a.pulseAt == null) continue;
    const v = 1 - (now - a.pulseAt) / PULSE_MS;
    if (v <= 0) { a.pulseAt = null; item.pulse.setAttribute('opacity', 0); }
    else item.pulse.setAttribute('opacity', (v * 0.6).toFixed(2));
  }
  if (S.tween) stepTween(now);
  if (now - S.lastRestyle > 250) {
    S.lastRestyle = now;
    restyleActivity(now);
    updateLabels();
  }
  if (now - (S.lastListRefresh ?? 0) > 1000) { S.lastListRefresh = now; refreshVariableCells(); }
  tickInspector(now);
  tickOverview(now);
  requestAnimationFrame(tick);
}

// ------------------------------------------------------------------ frame detail

/**
 * Shows one frame's detail (who ran, in order) below the strip. The graph itself always shows the program as it is now:
 * paused, playing back or live, it reflects the frame on screen, so there is no separate frame view.
 */
async function selectFrame(frame, { quiet = false } = {}) {
  let trace;
  try {
    trace = await api(`/api/frames/${frame}`);
  } catch {
    if (!quiet) showToast(`Frame ${frame} has left the history`);
    return;
  }
  S.selectedFrame = frame;
  S.latestTrace = trace;
  renderDetail(trace);
  drawStrip();
}

function backToLive() {
  S.selectedFrame = null;
  if (S.latestTrace) renderDetail(S.latestTrace);
  drawStrip();
}

/** Hovering a frame-detail segment highlights that listener and its reads and writes. */
function focusListener(name, on) {
  itemOf(name)?.g.classList.toggle('focus', on);
  for (const se of S.scene.edges.values()) {
    const e = se.edge;
    if (e.to === name && isInto(e)) edgeClass(se, on, 'focus-read');
    if (e.from === name && e.kind === 'write') edgeClass(se, on, 'focus-write');
  }
}

async function refreshLatestDetail(frame) {
  const now = performance.now();
  if (frame < 0 || F.holding || now - S.lastDetailFetch < DETAIL_REFRESH_MS || S.latestTrace?.frame === frame) return;
  S.lastDetailFetch = now;
  try {
    S.latestTrace = await api(`/api/frames/${frame}`);
    renderDetail(S.latestTrace);
  } catch { /* the frame left the buffer; try again next time */ }
}

// ------------------------------------------------------------------ pins and search

let searchActive = 0;

/** The graph search's matcher: names containing the query, variables first, then prefix matches, then by name. Shared with quick-open. */
function rankByName(query, items, { name, kind, limit = 30 }) {
  const q = query.trim().toLowerCase();
  const rank = (item) => (VARIABLE_KINDS.has(kind(item)) ? 0 : 1) * 10 + (name(item).toLowerCase().startsWith(q) ? 0 : 1);
  return items.filter((item) => !q || name(item).toLowerCase().includes(q))
    .sort((a, b) => rank(a) - rank(b) || name(a).localeCompare(name(b))).slice(0, limit);
}

function searchResults(query) {
  if (!query.trim() || !S.graph) return [];
  return rankByName(query, S.graph.nodes, { name: (n) => n.id, kind: (n) => n.kind });
}

function showSearch() {
  const list = $('search-results');
  const results = searchResults($('search').value);
  searchActive = Math.min(searchActive, Math.max(0, results.length - 1));
  list.hidden = results.length === 0;
  list.replaceChildren(...results.map((n, i) => {
    const li = document.createElement('li');
    if (i === searchActive) li.className = 'active';
    const name = document.createElement('span');
    name.textContent = n.id;
    const kind = document.createElement('span');
    kind.className = 'kind';
    kind.textContent = KIND_LABEL[n.kind] + (n.type ? ` · ${n.type}` : '');
    li.append(name, kind);
    li.onmousedown = (e) => { e.preventDefault(); chooseResult(n); };
    return li;
  }));
}

function chooseResult(n) {
  if (VARIABLE_KINDS.has(n.kind)) {
    select(n.id);
  } else if (LISTENER_KINDS.has(n.kind)) {
    select(n.id);
  } else if (n.fragment) {
    openFragment(n.fragment);
  }
  $('search').value = '';
  showSearch();
}

function initSearch() {
  const input = $('search');
  input.addEventListener('input', () => { searchActive = 0; showSearch(); });
  input.addEventListener('blur', () => { $('search-results').hidden = true; });
  input.addEventListener('focus', showSearch);
  input.addEventListener('keydown', (e) => {
    const results = searchResults(input.value);
    if (e.key === 'ArrowDown') { searchActive = Math.min(searchActive + 1, results.length - 1); showSearch(); e.preventDefault(); }
    else if (e.key === 'ArrowUp') { searchActive = Math.max(searchActive - 1, 0); showSearch(); e.preventDefault(); }
    else if (e.key === 'Enter' && searchEntity(input.value)) { input.value = ''; showSearch(); }
    else if (e.key === 'Enter' && results[searchActive]) chooseResult(results[searchActive]);
    else if (e.key === 'Escape') { input.value = ''; showSearch(); }
  });
}

// ------------------------------------------------------------------ node clicks and side panel tabs

function onNodeClick(id) {
  // Clicking a node inspects it: it becomes the center of the view and its code opens. While browsing
  // references, clicking a variable updates them without leaving the tab.
  const browsing = isVariable(id) && !$('tab-references').hidden;
  select(id, { openCode: !browsing });
  if (!isVariable(id) && !S.nodes.get(id)?.fragment && !id.startsWith('group:')) showToast(`${id} is built in: there is no code to open`);
}

/**
 * Shows one panel of the side column: the overview, the list of variables and reactions, the inspector or the code (and
 * the source lines behind a line in the graph, opened from there).
 */
function switchTab(name) {
  S.panel = name;
  for (const panel of ['overview', 'variables', 'inspect', 'code', 'references']) $(`tab-${panel}`).hidden = panel !== name;
  for (const b of document.querySelectorAll('.side-nav [data-tab]')) b.setAttribute('aria-selected', String(b.dataset.tab === name));
  if (name === 'variables') renderVariables();
  if (name === 'inspect') renderInspector();
  if (name === 'overview') renderOverview();
  if (name === 'code') ed?.layout?.();
}

function selectVariable(id) {
  S.refSelection = { type: 'variable', id };
  for (const se of S.scene.edges.values()) edgeClass(se, false, 'selected');
  renderReferences();
}

function selectEdge(key) {
  S.refSelection = { type: 'edge', key };
  for (const se of S.scene.edges.values()) edgeClass(se, se.edge.key === key, 'selected');
  renderReferences();
  switchTab('references');
}

const TAG_LABEL = { read: 'read', write: 'write', trigger: 'trigger', next: 'next trigger', defines: 'defines', spawnInit: 'spawn-init', set: 'set', add: 'add' };

/** How a source line uses the variable (7.4): an on-set or on-change trigger, a read, a set, an add, or a spawn-init. */
const siteTag = (e, loc) => (loc.spawnInit || e.kind === 'spawnInit' ? 'spawnInit' : e.kind === 'write' ? (e.mark ?? 'set') : e.kind);

function referenceLine(loc, tag) {
  const row = document.createElement('div');
  row.className = 'ref-line';
  const t = document.createElement('span');
  t.className = `tag ${tag}`;
  t.textContent = TAG_LABEL[tag];
  const no = document.createElement('span');
  no.className = 'line-no';
  no.textContent = `${loc.line}`;
  const code = document.createElement('code');
  code.textContent = loc.text;
  row.append(t, no, code);
  row.title = `${loc.fragment}.cs, line ${loc.line}: click to open`;
  row.onclick = () => openFragment(loc.fragment, loc.line);
  return row;
}

function referenceGroup(fn, lines) {
  const frag = document.createDocumentFragment();
  const h = document.createElement('h5');
  h.textContent = displayName(fn);
  const kind = document.createElement('span');
  kind.className = 'kind';
  kind.textContent = KIND_LABEL[S.nodes.get(fn)?.kind] ?? '';
  h.append(kind);
  const fragment = S.nodes.get(fn)?.fragment;
  if (fragment) h.onclick = () => openFragment(fragment, 1);
  frag.append(h);
  for (const [loc, tag] of lines.sort((a, b) => a[0].line - b[0].line || a[0].column - b[0].column || a[1].localeCompare(b[1])))
    frag.append(referenceLine(loc, tag));
  return frag;
}

/** Sourcetrail-style: every source line behind the selected variable, or behind one edge. */
function renderReferences() {
  const head = $('references-head');
  const list = $('references');
  const sel = S.refSelection;
  if (!sel || !S.graph) { list.replaceChildren(); return; }
  head.className = 'panel-head';
  if (sel.type === 'edge') {
    const e = S.edgesByKey.get(sel.key);
    if (!e) { list.replaceChildren(); head.textContent = 'That connection no longer exists.'; return; }
    head.textContent = `${displayName(e.from)} → ${displayName(e.to)} ·${TAG_LABEL[e.kind] ?? e.kind}`;
    const fn = isVariable(e.from) ? e.to : e.from;
    list.replaceChildren(referenceGroup(fn, (e.locations ?? []).map((l) => [l, siteTag(e, l)])));
    return;
  }
  const id = sel.id;
  const node = S.nodes.get(id);
  if (!node) { list.replaceChildren(); return; }
  const groups = new Map();
  for (const e of S.edges) {
    if (e.from !== id && e.to !== id) continue;
    const fn = e.from === id ? e.to : e.from;
    if (!groups.has(fn)) groups.set(fn, []);
    for (const loc of e.locations ?? []) groups.get(fn).push([loc, siteTag(e, loc)]);
  }
  const total = [...groups.values()].reduce((s, l) => s + l.length, 0);
  head.textContent = `${id} · ${KIND_LABEL[node.kind]}${node.type ? ' ' + node.type : ''} · ${total} line${total === 1 ? '' : 's'} in ${groups.size} place${groups.size === 1 ? '' : 's'}`;
  const parts = [...groups.keys()]
    .sort((a, b) => (S.orderIndex.get(a) ?? 1e9) - (S.orderIndex.get(b) ?? 1e9) || a.localeCompare(b))
    .map((fn) => referenceGroup(fn, groups.get(fn)));
  list.replaceChildren(...parts);
}

/** What a node is, in a word or two: input, output, per entity, defined, watch, view; reactions by kind. */
function kindText(n) {
  if (!VARIABLE_KINDS.has(n.kind)) return KIND_LABEL[n.kind];
  return roleText(n);
}

/** The list's "show only" chips: everything, or one sort of variable. */
const LIST_FILTERS = [
  ['all', 'All', () => true],
  ['input', 'Inputs', (n) => n.world === 'input'],
  ['output', 'Outputs', (n) => n.world === 'output'],
  ['entity', 'Per entity', (n) => n.perEntity],
  ['defined', 'Defined', (n) => n.defined],
  ['watch', 'Watches', (n) => n.watch],
  ['view', 'Views', (n) => n.view],
];

/**
 * The list of variables and reactions, ranked by default by how often each changes: a variable's changes per second, a
 * reaction's runs per second. Rows keep their order while you read them; values and rates update in place every second.
 */
function renderVariables() {
  if ($('tab-variables').hidden || !S.graph) return;
  const now = performance.now();
  const filter = $('variables-filter').value.trim().toLowerCase();
  const only = LIST_FILTERS.find(([key]) => key === (S.listOnly ?? 'all')) ?? LIST_FILTERS[0];
  $('list-chips').replaceChildren(...LIST_FILTERS.filter(([key, , test]) => key === 'all' || S.graph.nodes.some((n) => VARIABLE_KINDS.has(n.kind) && test(n))).map(([key, label]) => {
    const b = el('button', 'chip-button' + (key === only[0] ? ' on' : ''), label);
    b.onclick = () => { S.listOnly = key; renderVariables(); };
    return b;
  }));
  const wanted = (n) => (VARIABLE_KINDS.has(n.kind) ? S.listShow.variables && only[2](n) : n.graphKind === 'reaction' && S.listShow.reactions && only[0] === 'all');
  const rows = S.graph.nodes
    .filter((n) => wanted(n) && (n.id.toLowerCase().includes(filter) || displayName(n.id).toLowerCase().includes(filter)))
    .map((n) => listRow(n, now));
  const { key, dir } = S.varSort;
  // Rows keep the order they had until the sort, filter or shown kinds change, so a click never lands on a row that moved.
  const orderKey = `${key}|${dir}|${filter}|${S.listShow.variables}|${S.listShow.reactions}|${only[0]}|${S.graph.nodes.length}`;
  const kept = S.listOrder?.key === orderKey ? S.listOrder.rank : null;
  if (kept && rows.every((r) => kept.has(r.name))) rows.sort((a, b) => kept.get(a.name) - kept.get(b.name));
  else {
    rows.sort((a, b) => {
      const x = key === 'name' ? a.label : a[key], y = key === 'name' ? b.label : b[key];
      return (typeof x === 'number' ? x - y : String(x).localeCompare(String(y), undefined, { numeric: true })) * dir || a.label.localeCompare(b.label);
    });
    S.listOrder = { key: orderKey, rank: new Map(rows.map((r, i) => [r.name, i])) };
  }
  for (const th of document.querySelectorAll('#variables th'))
    th.setAttribute('aria-sort', th.dataset.sort === key ? (dir > 0 ? 'ascending' : 'descending') : 'none');
  for (const b of document.querySelectorAll('[data-list]')) b.setAttribute('aria-pressed', String(S.listShow[b.dataset.list]));
  $('variables').tBodies[0].replaceChildren(...rows.map((r) => {
    const tr = document.createElement('tr');
    tr.dataset.name = r.name;
    if (S.selected === r.name) tr.className = 'selected';
    if (r.reaction) tr.classList.add('reaction-row');
    tr.title = r.reaction ? `Click to open ${r.label}'s code` : `Click to inspect ${r.name}`;
    for (const [value, cls] of [[r.label, 'mono name'], [r.value, 'mono value'], [formatRate(r.rate), 'num rate'], [r.kind, 'kind'], [r.type, r.reaction ? 'type' : 'mono type'], [r.writers, 'num'], [r.readers, 'num']]) {
      const td = document.createElement('td');
      td.textContent = value;
      td.className = cls;
      tr.append(td);
    }
    tr.onclick = () => select(r.name);
    return tr;
  }));
}

function listRow(n, now) {
  return VARIABLE_KINDS.has(n.kind)
    ? {
      name: n.id, label: n.id, reaction: false,
      kind: kindText(n),
      type: n.type ?? '',
      value: n.kind === 'component' ? nodeLabel(S.values[n.id], true) : formatValue(S.values[n.id], 48),
      rate: rateOf(n.id, now),
      writers: S.edges.filter((e) => e.to === n.id && (e.kind === 'write' || e.kind === 'spawnInit' || e.kind === 'defines')).length,
      readers: S.edges.filter((e) => e.from === n.id && isInto(e)).length,
    }
    : {
      name: n.id, label: displayName(n.id), reaction: true,
      kind: KIND_LABEL[n.kind],
      type: n.label ?? '',
      value: '',
      rate: rateOf(n.id, now),
      writers: S.edges.filter((e) => e.to === n.id && isInto(e)).length,
      readers: S.edges.filter((e) => e.from === n.id && (e.kind === 'write' || e.kind === 'spawnInit')).length,
    };
}

/** Values and rates move on; the rows stay where they are. */
function refreshVariableCells() {
  if ($('tab-variables').hidden || !S.graph) return;
  const now = performance.now();
  for (const tr of $('variables').tBodies[0].rows) {
    const n = S.nodes.get(tr.dataset.name);
    if (!n) continue;
    const r = listRow({ ...n, id: tr.dataset.name, graphKind: n.graphKind }, now);
    const value = tr.querySelector('td.value'), rate = tr.querySelector('td.rate');
    if (value && value.textContent !== String(r.value)) value.textContent = r.value;
    if (rate && rate.textContent !== formatRate(r.rate)) rate.textContent = formatRate(r.rate);
  }
}

function initSidePanel() {
  for (const b of document.querySelectorAll('.side-nav [data-tab]')) b.onclick = () => switchTab(b.dataset.tab);
  for (const b of document.querySelectorAll('[data-list]')) {
    b.onclick = () => {
      const next = { ...S.listShow, [b.dataset.list]: !S.listShow[b.dataset.list] };
      if (!next.variables && !next.reactions) { showToast('List at least variables or reactions'); return; }
      S.listShow = next;
      try { localStorage.setItem('ripple-list-show', JSON.stringify(next)); } catch { /* storage unavailable */ }
      renderVariables();
    };
  }
  $('variables-filter').addEventListener('input', () => renderVariables());
  for (const th of document.querySelectorAll('#variables th')) {
    th.onclick = () => {
      const key = th.dataset.sort;
      if (!key) return;
      const textual = key === 'name' || key === 'kind' || key === 'type' || key === 'value';
      S.varSort = { key, dir: S.varSort.key === key ? -S.varSort.dir : (textual ? 1 : -1) };
      renderVariables();
    };
  }
}

// ------------------------------------------------------------------ code editor

function createEditor() {
  return new Promise((resolve) => {
    const fallback = () => {
      const area = document.createElement('textarea');
      area.style.cssText = 'width:100%;height:100%;background:var(--bg);color:var(--text);border:0;padding:8px;font:12px var(--mono);resize:none';
      $('editor').replaceChildren(area);
      area.addEventListener('input', updateDirty);
      area.addEventListener('keydown', (e) => { if ((e.ctrlKey || e.metaKey) && e.key === 's') { e.preventDefault(); save(); } });
      resolve({
        getValue: () => area.value,
        setValue: (v) => { area.value = v; },
        setMarkers: () => {},
        reveal: (line) => {
          const offset = area.value.split('\n').slice(0, line - 1).join('\n').length + (line > 1 ? 1 : 0);
          area.focus();
          area.setSelectionRange(offset, offset);
        },
      });
    };
    if (typeof require === 'undefined') return fallback();
    window.MonacoEnvironment = {
      getWorkerUrl: () => `data:text/javascript;charset=utf-8,${encodeURIComponent(
        `self.MonacoEnvironment={baseUrl:'${MONACO}/'};importScripts('${MONACO}/vs/base/worker/workerMain.js');`)}`,
    };
    require.config({ paths: { vs: `${MONACO}/vs` } });
    const timer = setTimeout(fallback, 8000);
    require(['vs/editor/editor.main'], () => {
      clearTimeout(timer);
      const light = matchMedia('(prefers-color-scheme: light)');
      const theme = () => (typeof codeTheme === 'function' ? codeTheme(light.matches) : light.matches ? 'vs' : 'vs-dark');
      const editor = monaco.editor.create($('editor'), {
        value: '', language: 'csharp', theme: theme(), automaticLayout: true,
        minimap: { enabled: false }, fontSize: 12, scrollBeyondLastLine: false, tabSize: 4,
        'semanticHighlighting.enabled': true,
      });
      light.addEventListener('change', () => monaco.editor.setTheme(theme()));
      editor.addCommand(monaco.KeyMod.CtrlCmd | monaco.KeyCode.KeyS, save);
      editor.onDidChangeModelContent(updateDirty);
      resolve({
        monaco: editor,
        getValue: () => editor.getValue(),
        setValue: (v) => editor.setValue(v),
        setMarkers: (diags) => monaco.editor.setModelMarkers(editor.getModel(), 'ripple', diags.map(markerOf)),
        reveal: (line) => { editor.revealLineInCenter(line); editor.setPosition({ lineNumber: line, column: 1 }); editor.focus(); },
      });
      if (typeof initCodeIntelligence === 'function') initCodeIntelligence(editor);
    }, fallback);
  });
}

/** A Monaco marker for a diagnostic, over its real span when it has one (whole first line otherwise). */
function markerOf(d) {
  const line = Math.max(1, d.line || 1);
  const hasEnd = d.endLine > 0 && (d.endLine > d.line || d.endColumn > d.column);
  return {
    severity: d.severity === 'error' ? monaco.MarkerSeverity.Error : monaco.MarkerSeverity.Warning,
    message: `${d.code}: ${d.message}`,
    code: d.code,
    startLineNumber: line, startColumn: Math.max(1, d.column || 1),
    // A diagnostic with no span (a whole-fragment one, such as a cycle) covers the first line, so it can carry quick fixes.
    endLineNumber: hasEnd ? d.endLine : line, endColumn: hasEnd ? d.endColumn : 1000,
  };
}

function updateDirty() {
  if (!S.open || !ed) return;
  const dirty = ed.getValue() !== S.open.loaded;
  if (dirty) setSaveStatus('● modified', '');
  else if ($('save-status').textContent === '● modified') setSaveStatus('', '');
}

function setSaveStatus(text, cls) {
  const el = $('save-status');
  el.textContent = text;
  el.className = `save-status ${cls}`;
}

async function openFragment(name, line, { show = true } = {}) {
  if (!ed) return;
  if (!closeSlice()) return;
  if (S.open && S.open.name !== name && ed.getValue() !== S.open.loaded && !confirm(`Discard unsaved changes to ${S.open.name}?`)) return;
  if (!S.open || S.open.name !== name) {
    const data = await api(`/api/fragments/${encodeURIComponent(name)}`);
    S.open = { name, loaded: data.text };
    ed.setValue(data.text);
    setSaveStatus('', '');
  }
  if (show) switchTab('code');
  const kind = S.graph.fragments.find((f) => f.name === name)?.kind ?? '';
  const title = $('fragment-title');
  title.className = '';
  title.textContent = name;
  const k = document.createElement('span');
  k.className = 'kind';
  k.textContent = KIND_LABEL[kind] || kind;
  title.append(k);
  $('save').disabled = false;
  $('delete').disabled = false;
  applyMarkers();
  for (const item of S.scene.nodes.values()) item.g.classList.toggle('open', S.nodes.get(item.id)?.fragment === name);
  const head = document.querySelector('.editor-head');
  head.classList.remove('flash');
  void head.offsetWidth; // restart the animation
  head.classList.add('flash');
  if (line) ed.reveal(line);
}

/** After a reload, picks up edits made outside the editor; unsaved edits are never overwritten. */
async function refreshOpenFragment() {
  if (SLICE.variable) {
    if (S.nodes.has(SLICE.variable)) await openSlice(SLICE.variable, { refresh: true });
    return;
  }
  if (!S.open || !ed) return;
  let text;
  try {
    text = (await api(`/api/fragments/${encodeURIComponent(S.open.name)}`)).text;
  } catch {
    setSaveStatus('Deleted on disk', 'err');
    return;
  }
  if (text === S.open.loaded) return;
  if (ed.getValue() === S.open.loaded) {
    S.open.loaded = text;
    ed.setValue(text);
    setSaveStatus('Reloaded from disk', 'ok');
  } else {
    setSaveStatus('Changed on disk · saving will overwrite it', 'err');
  }
}

function applyMarkers() {
  if (SLICE.variable) applySliceMarkers();
  if (!ed || !S.open) return;
  // While the buffer differs from disk, the live check's markers (owner ripple-live) stand in for the saved ones.
  const unsaved = typeof LANG !== 'undefined' && LANG.check && ed.getValue() !== S.open.loaded;
  ed.setMarkers(unsaved ? [] : S.diagnostics.filter((d) => d.fragment === S.open.name));
}

async function save() {
  if (SLICE.variable) return saveSlice();
  if (!S.open) return;
  if (typeof formatBeforeSave === 'function') await formatBeforeSave(); // format on save, when it is on (C11)
  const text = ed.getValue();
  setSaveStatus('Saving…', '');
  S.pendingFocus = S.open.name;
  try {
    const result = await api(`/api/fragments/${encodeURIComponent(S.open.name)}`, { method: 'PUT', body: JSON.stringify({ text }) });
    S.open.loaded = text;
    if (result.renamedTo) {
      // A reaction's file follows its key (REACTIONS_SPEC 10): the open fragment now has its new name.
      S.open.name = result.renamedTo;
      S.pendingFocus = result.renamedTo;
      $('fragment-title').firstChild.textContent = result.renamedTo;
    }
    setSaveStatus(result.success ? (result.renamedTo ? `Saved as ${result.renamedTo} · reloaded ✓` : 'Saved · reloaded ✓')
      : 'Errors · the program keeps running the previous code', result.success ? 'ok' : 'err');
    setDiagnostics(result.diagnostics);
    await loadGraph(S.open.name);
    if (typeof clearLiveCheck === 'function') clearLiveCheck(); // the reload's diagnostics replace the unsaved ones
  } catch (err) {
    setSaveStatus(`Save failed: ${err.message}`, 'err');
  }
}

// ---- insert: new code from a template, one fragment (file) per declaration

const defaultValue = (type) => ({ int: '0', long: '0', float: '0f', double: '0.0', bool: 'false', string: '""', Vector2: 'Vector2.Zero' })[type] ?? 'default';

// The declaration templates: the Insert panel fills them in as plain text, and completion in an empty fragment offers
// them as snippets whose type and name are tab stops (CODE_EDITING_SPEC C4). One table for both.
const PLAIN = { type: (t) => t, name: (n) => n, body: () => '' };
const SNIPPET = { type: (t) => `\${1:${t}}`, name: (n) => `\${2:${n}}`, body: (indent) => `${indent}$0\n` };

const INSERT_KINDS = {
  function: {
    label: 'Reaction', trigger: true, reaction: true,
    hint: 'Runs when its one trigger fires: on every write of a variable (Written<T>), or when one changes. Per-frame logic runs on every write of DeltaTime. Name it by what it does; there is one block per trigger, so a trigger that has one opens it.',
    code: (n, t, params, p = PLAIN, trigger = EVERY_FRAME) => `void ${p.name(n)}(${trigger})\n{\n${p.body('    ')}}\n`,
  },
  perEntity: {
    label: 'Per-entity reaction', trigger: true, params: true, reaction: true,
    hint: 'Runs when its trigger fires, once for every entity that has all the per-entity variables it takes.',
    code: (n, t, params, p = PLAIN, trigger = EVERY_FRAME) => `void ${p.name(n)}(${[trigger, ...params].join(', ')})\n{\n${p.body('    ')}}\n`,
  },
  definition: {
    label: 'Definition', type: 'bool',
    hint: 'A variable computed from others: it always equals its expression of their current values, and nothing writes it.',
    code: (n, t, params, p = PLAIN) => `${p.type(t)} ${p.name(n)} => default;\n`,
  },
  drawing: {
    label: 'Drawing', params: true, keyed: true, inOnly: true,
    hint: 'A part of Screen: what to draw, for each entity with the per-entity variables it takes. The world shows the sum of the parts.',
    code: (n, t, params, p = PLAIN) => params.length
      ? `DrawList Screen(${params.join(', ')}) => Circle(Vector2.Zero, 4, Color.White);\n`
      : `DrawList Screen => Text("${n}", 16, 16, 20, Color.White);\n`,
  },
  global: {
    label: 'Variable', type: 'int', hint: 'One value for the whole program. Reactions run when it is written or changes.',
    code: (n, t, params, p = PLAIN) => `${p.type(t)} ${p.name(n)} = ${defaultValue(t)};\n`,
  },
  component: {
    label: 'Per-entity variable', type: 'float', hint: 'A value per entity. Per-entity reactions taking it run for the entities that have it.',
    code: (n, t, params, p = PLAIN) => `Component<${p.type(t)}> ${p.name(n)};\n`,
  },
  helper: {
    label: 'Helper', type: 'float', hint: 'A pure function any code can call. It cannot read or write variables.',
    code: (n, t, params, p = PLAIN) => `${p.type(t)} ${p.name(n)}(${p.type(t)} value) => value;\n`,
  },
  type: {
    label: 'Type', hint: 'An immutable record for variables to hold.',
    code: (n, t, params, p = PLAIN) => `record ${p.name(n)}(int Value);\n`,
  },
};

/**
 * A reaction's key as its file name (REACTIONS_SPEC 4.2, 10): "on [Next ][Written ]X[ per A B][ with Entity]", from its
 * trigger parameter and the per-entity variables it takes. The analyzer has the last word; this finds the existing block.
 */
function reactionKeyName(trigger, params = [], entity = false) {
  const m = /^(?:(Next)<)?(?:(Written|Changed)<)?.*?>*\s+([A-Za-z_][A-Za-z0-9_]*)$/.exec(trigger.trim());
  if (!m) return null;
  const per = params.map((p) => p.trim().split(/\s+/).pop()).sort();
  return ['on', m[1], m[2] === 'Written' ? 'Written' : null, m[3]].filter(Boolean).join(' ')
    + (per.length ? ` per ${per.join(' ')}` : '') + (entity ? ' with Entity' : '');
}

/** The file a keyed insert goes to: a reaction's key, or Screen's part for its entity set. */
function keyedName(kind, params, trigger) {
  if (kind === 'drawing') {
    const per = params.map((p) => p.trim().split(/\s+/).pop()).sort();
    return per.length ? `Screen per ${per.join(' ')}` : 'Screen';
  }
  return reactionKeyName(trigger, params);
}

/** The usual trigger: every frame. */
const EVERY_FRAME = 'Written<float> DeltaTime';

/** The triggers a new function can have: every frame, then every variable, on change or on every write. */
function triggerChoices() {
  const vars = S.graph.nodes.filter((n) => VARIABLE_KINDS.has(n.kind) && n.world !== 'output' && n.type && !n.perEntity)
    .sort((a, b) => (a.world ? 1 : 0) - (b.world ? 1 : 0) || a.id.localeCompare(b.id));
  const choices = [[EVERY_FRAME, 'every frame (every write of DeltaTime)']];
  for (const v of vars) {
    choices.push([`${v.type} ${v.id}`, `when ${v.id} changes`]);
    if (!v.defined) choices.push([`Written<${v.type}> ${v.id}`, `on every write to ${v.id}`]); // nothing writes a defined variable
  }
  return choices;
}

const insert = { kind: 'function', params: new Map() }; // component -> 'in' | 'ref'

const INSERT_HOLD_MS = 300;
/** The kinds the hold menu lists, functions and variables first. */
const INSERT_MENU = ['function', 'perEntity', 'definition', 'global', 'component', 'drawing', 'helper', 'type'];

/**
 * Right-click on the graph background inserts new code: a quick right-click opens the insert panel for a function;
 * holding the right button opens a menu of what to insert (release over an entry, or click it). Right-click on a node
 * still pins it.
 */
function initInsertGesture(svg) {
  const menu = $('insert-menu');
  let hold = null;
  const close = () => { menu.hidden = true; for (const b of menu.children) b.classList.remove('hover'); };
  menu.replaceChildren(...INSERT_MENU.map((kind) => {
    const b = document.createElement('button');
    b.type = 'button';
    b.dataset.kind = kind;
    b.textContent = INSERT_KINDS[kind].label;
    b.title = INSERT_KINDS[kind].hint;
    b.onclick = () => { close(); openInsert(kind); };
    b.addEventListener('mouseup', (e) => { if (e.button === 2) { close(); openInsert(kind); } });
    b.addEventListener('contextmenu', (e) => e.preventDefault());
    return b;
  }));
  svg.addEventListener('mousedown', (e) => {
    if (e.button !== 2 || e.target.closest('.node')) return;
    e.preventDefault();
    const pane = $('graph-pane').getBoundingClientRect();
    hold = {
      timer: setTimeout(() => {
        hold.menu = true;
        menu.style.left = `${e.clientX - pane.left}px`;
        menu.style.top = `${e.clientY - pane.top}px`;
        menu.hidden = false;
      }, INSERT_HOLD_MS),
      menu: false,
    };
  });
  window.addEventListener('mouseup', (e) => {
    if (e.button !== 2 || !hold) return;
    clearTimeout(hold.timer);
    const quick = !hold.menu;
    hold = null;
    if (quick) openInsert('function');
    // Released elsewhere after holding: the menu stays open for a click.
  });
  window.addEventListener('mousedown', (e) => { if (!menu.hidden && !menu.contains(e.target)) close(); });
  window.addEventListener('keydown', (e) => { if (e.key === 'Escape' && !menu.hidden) close(); });
}

/** Opens the insert panel (for `kind`, if given). A selected component is offered as an input of a new per-entity function. */
function openInsert(kind) {
  if (!S.graph) return;
  if (kind && INSERT_KINDS[kind]) insert.kind = kind;
  const kinds = $('insert-kinds');
  kinds.replaceChildren(...Object.entries(INSERT_KINDS).map(([kind, k]) => {
    const b = document.createElement('button');
    b.type = 'button';
    b.dataset.kind = kind;
    b.textContent = k.label;
    b.setAttribute('role', 'radio');
    b.onclick = () => { setInsertKind(kind); $('insert-name').focus(); };
    return b;
  }));
  insert.params = new Map();
  if (S.nodes.get(S.selected)?.kind === 'component') insert.params.set(S.selected, 'in');
  $('insert-name').value = '';
  setInsertKind(insert.kind);
  $('insert').showModal();
  $('insert-name').focus();
}

function setInsertKind(kind) {
  insert.kind = kind;
  const k = INSERT_KINDS[kind];
  for (const b of $('insert-kinds').children) b.setAttribute('aria-checked', String(b.dataset.kind === kind));
  $('insert-hint').textContent = k.hint;
  $('insert-type-row').hidden = !k.type;
  if (k.type) $('insert-type').value = k.type;
  $('insert-params-row').hidden = !k.params;
  if (k.params) renderInsertParams();
  $('insert-trigger-row').hidden = !k.trigger;
  if (k.trigger) {
    const pick = $('insert-trigger');
    const keep = pick.value;
    pick.replaceChildren(...triggerChoices().map(([value, text]) => new Option(text, value)));
    pick.value = triggerChoices().some(([v]) => v === keep) ? keep : EVERY_FRAME;
  }
  updateInsertPreview();
}

function renderInsertParams() {
  const components = S.graph.nodes.filter((n) => n.kind === 'component').sort((a, b) => a.id.localeCompare(b.id));
  $('insert-params').replaceChildren(...components.map((c) => {
    const row = document.createElement('label');
    row.className = 'insert-param';
    const pick = document.createElement('select');
    for (const [value, text] of INSERT_KINDS[insert.kind].inOnly ? [['', '—'], ['in', 'in']] : [['', '—'], ['in', 'in'], ['ref', 'ref']]) pick.append(new Option(text, value));
    pick.value = insert.params.get(c.id) ?? '';
    pick.onchange = () => { if (pick.value) insert.params.set(c.id, pick.value); else insert.params.delete(c.id); updateInsertPreview(); };
    const name = document.createElement('span');
    name.textContent = `${c.id}${c.type ? ` (${c.type})` : ''}`;
    row.append(pick, name);
    return row;
  }));
}

/** The name problem, if any: a C# identifier that no fragment or built-in already uses. */
function insertNameProblem(name) {
  if (!name) return 'Give it a name.';
  if (!/^[A-Za-z_][A-Za-z0-9_]*$/.test(name)) return 'A name is a C# identifier: letters, digits and _, not starting with a digit.';
  if (S.nodes.has(name) || (S.graph.fragments ?? []).some((f) => (f.name ?? f) === name)) return `${name} already exists.`;
  return null;
}

function insertParams() {
  const typeOf = (id) => S.nodes.get(id)?.type ?? 'float';
  return [...insert.params].map(([id, mode]) => `${mode} ${typeOf(id)} ${id}`);
}

function insertCode() {
  const k = INSERT_KINDS[insert.kind];
  const name = $('insert-name').value.trim() || 'Name';
  const type = $('insert-type').value.trim() || k.type;
  return k.code(name, type, insertParams(), PLAIN, $('insert-trigger').value || EVERY_FRAME);
}

/** A keyed insert's file name: reactions and Screen's parts are named by the toolchain, never by the user (10). */
function insertKeyedName() {
  const k = INSERT_KINDS[insert.kind];
  return k.keyed ? keyedName(insert.kind, insertParams(), $('insert-trigger').value || EVERY_FRAME) : null;
}

function updateInsertPreview() {
  $('insert-preview').textContent = insertCode();
  const keyed = insertKeyedName();
  $('insert-name').disabled = !!keyed && insert.kind !== 'drawing';
  if (keyed && insert.kind !== 'drawing') $('insert-name').value = keyed;
  const name = $('insert-name').value.trim();
  $('insert-error').textContent = keyed
    ? (S.graph.fragments ?? []).some((f) => (f.name ?? f) === keyed) ? `${keyed} exists: Insert opens it.` : ''
    : name ? insertNameProblem(name) ?? '' : '';
  const existing = INSERT_KINDS[insert.kind].reaction ? existingBlock(reactionKeyName($('insert-trigger').value || EVERY_FRAME, insertParams())) : null;
  if (existing) $('insert-error').textContent = `${displayName(existing.id)} already runs ${existing.label}: Insert opens it.`;
}

/** Writes the new fragment, reloads, and selects it with its code open. A key that has its block already opens it. */
async function submitInsert(event) {
  event.preventDefault();
  const keyed = insertKeyedName();
  let name = keyed ?? $('insert-name').value.trim();
  if (keyed && (S.graph.fragments ?? []).some((f) => (f.name ?? f) === keyed)) {
    $('insert').close();
    await openFragment(keyed);
    showToast(`Opened the existing block for ${keyed}`);
    return;
  }
  // One block per trigger and entity set, whatever it is called: a reaction whose key has a block opens that block.
  const existing = INSERT_KINDS[insert.kind].reaction ? existingBlock(reactionKeyName($('insert-trigger').value || EVERY_FRAME, insertParams())) : null;
  if (existing) {
    $('insert').close();
    await openFragment(existing.fragment);
    showToast(`${displayName(existing.id)} already runs ${existing.label}: opened it`);
    return;
  }
  const problem = keyed ? null : insertNameProblem(name);
  if (problem) { $('insert-error').textContent = problem; $('insert-name').focus(); return; }
  try {
    const result = await api('/api/fragments', { method: 'POST', body: JSON.stringify({ name, text: insertCode() }) });
    if (result.renamedTo) name = result.renamedTo; // the analyzer's key wins
  } catch (err) {
    $('insert-error').textContent = err.message;
    return;
  }
  $('insert').close();
  await loadGraph();
  const node = S.graph.nodes.find((n) => n.fragment === name);
  if (node) select(node.id, { openCode: true });
  else await openFragment(name); // types, helpers and Screen's parts are not nodes of the graph
  showToast(`Inserted ${name}`);
}

function initInsert() {
  $('new-fragment').onclick = () => openInsert();
  $('insert-form').onsubmit = submitInsert;
  $('insert-cancel').onclick = () => $('insert').close();
  $('insert-name').oninput = updateInsertPreview;
  $('insert-type').oninput = updateInsertPreview;
  $('insert-trigger').onchange = updateInsertPreview;
}

async function deleteFragment() {
  if (!S.open || !confirm(`Delete fragment ${S.open.name}? This removes ${S.open.name}.cs from disk.`)) return;
  try {
    await api(`/api/fragments/${encodeURIComponent(S.open.name)}`, { method: 'DELETE' });
    S.open = null;
    ed.setValue('');
    $('fragment-title').textContent = 'No fragment open';
    $('fragment-title').className = 'muted';
    $('save').disabled = true;
    $('delete').disabled = true;
    setSaveStatus('', '');
    await loadGraph();
  } catch (err) {
    alert(err.message);
  }
}

// ------------------------------------------------------------------ diagnostics

function setDiagnostics(list, { silent } = {}) {
  const json = JSON.stringify(list);
  if (json === S.diagnosticsJson) return;
  S.diagnosticsJson = json;
  const errorsBefore = [...errorFragments()].sort().join();
  S.diagnostics = list;
  const ul = $('diagnostics');
  const errors = list.filter((d) => d.severity === 'error').length;
  const warnings = list.filter((d) => d.severity === 'warning').length;
  $('diag-count').textContent = `${errors} error${errors === 1 ? '' : 's'}, ${warnings} warning${warnings === 1 ? '' : 's'}`;
  if (list.length === 0) {
    const li = document.createElement('li');
    li.className = 'empty';
    li.textContent = 'No problems.';
    ul.replaceChildren(li);
  } else {
    ul.replaceChildren(...list.map((d) => {
      const li = document.createElement('li');
      li.className = d.severity;
      const where = d.fragment ? `${d.fragment}${d.line ? `:${d.line}` : ''} ` : '';
      li.textContent = `${d.severity === 'error' ? '✖' : '⚠'} ${d.code} ${where}${d.message}`;
      if (d.fragment) li.onclick = () => openFragment(d.fragment, d.line);
      return li;
    }));
  }
  applyMarkers();
  if (!silent && [...errorFragments()].sort().join() !== errorsBefore) render();
}

// ------------------------------------------------------------------ frame controls

function initControls() {
  $('clear').onclick = overview;
  initInsert();
  for (const button of document.querySelectorAll('[data-show]')) button.onclick = () => setShow(button.dataset.show, button.getAttribute('aria-pressed') !== 'true');
  for (const button of document.querySelectorAll('[data-show]')) button.setAttribute('aria-pressed', String(S.show[button.dataset.show]));
  document.body.classList.toggle('show-variables', S.show.variables);
  document.body.classList.toggle('show-functions', S.show.functions);
  const group = $('group-hubs');
  group.setAttribute('aria-pressed', String(S.groupHubs));
  group.onclick = () => {
    S.groupHubs = !S.groupHubs;
    try { localStorage.setItem('ripple-group-hubs', String(S.groupHubs)); } catch { /* storage unavailable */ }
    group.setAttribute('aria-pressed', String(S.groupHubs));
    S.plan = null;
    S.columns = null;
    render();
  };
  initSideLayout();
  $('save').onclick = save;
  $('delete').onclick = deleteFragment;
  // Flow navigation: arrows move the selection, +/- widen or narrow the window of columns (not while typing).
  window.addEventListener('keydown', (e) => {
    if (e.ctrlKey || e.metaKey || e.altKey) return;
    const typing = e.target.closest?.('input, textarea, select, [contenteditable], .monaco-editor');
    if (typing || $('insert').open) return; // not while typing or in the insert panel
    const arrows = { ArrowLeft: 'left', ArrowRight: 'right', ArrowUp: 'up', ArrowDown: 'down' };
    if (arrows[e.key]) { e.preventDefault(); navigate(arrows[e.key]); }
    else if (e.key === '+' || e.key === '=') { e.preventDefault(); changeDegree(-1); }
    else if (e.key === '-' || e.key === '_') { e.preventDefault(); changeDegree(1); }
    else if (e.key === 'p' || e.key === 'P') { e.preventDefault(); togglePin(S.selected); }
  });
}

// ------------------------------------------------------------------ live connection

function connect() {
  ws = new WebSocket(`${location.protocol === 'https:' ? 'wss' : 'ws'}://${location.host}/api/live`);
  ws.onopen = () => $('conn').classList.add('on');
  ws.onclose = () => { $('conn').classList.remove('on'); setTimeout(connect, 1000); };
  ws.onmessage = (event) => {
    const msg = JSON.parse(event.data);
    if (msg.type === 'hello') {
      onHistoryStatus(msg);
    } else if (msg.type === 'graphChanged') {
      loadGraph();
      fetchHistory(true);
    } else if (msg.type === 'live') {
      S.frame = msg.frame;
      S.values = msg.aggregates ?? {};
      onLiveActivity(msg);
      onHistoryLive(msg);
      followPick(msg.selection);
      setDiagnostics(msg.diagnostics);
      updateLabels();
      refreshLatestDetail(msg.frame);
    }
  };
}

// ------------------------------------------------------------------ start

async function main() {
  initPanZoom();
  initSearch();
  initSidePanel();
  initInspector();
  initWatches();
  initFramePanel();
  initOverview();
  initControls();
  initViewHistory();
  initStrip();
  initHistory();
  matchMedia('(prefers-color-scheme: light)').addEventListener('change', () => drawStrip());
  await loadGraph();
  switchTab('overview');
  connect();
  requestAnimationFrame(tick);
  ed = await createEditor();
  // A variable selected before the editor was ready shows its code now.
  if (S.selected && isVariable(S.selected) && !S.open && !SLICE.variable) openSlice(S.selected);
}

main().catch((err) => {
  document.body.insertAdjacentHTML('afterbegin', `<div style="padding:8px;background:#5a1d1d;color:#fff">Editor failed to start: ${err.message}</div>`);
});

// ------------------------------------------------------------------ derived groups and creating code from the graph

/** One chip per derived group (REACTIONS_SPEC 8.4): click to fold the group into one stacked node, again to expand it. */
function renderGroupChips() {
  const box = $('groups');
  if (!box || !S.graph) return;
  box.replaceChildren(...(S.graph.groups ?? []).map((g) => {
    const b = document.createElement('button');
    b.type = 'button';
    b.className = 'group-chip';
    b.textContent = `▣ ${g.component}`;
    b.setAttribute('aria-pressed', String(S.folded.has(g.component)));
    b.title = `${S.folded.has(g.component) ? 'Expand' : 'Fold'} the ${g.component} group: ${g.members.map(displayName).join(', ')}`;
    b.onclick = () => toggleFold(g.component);
    return b;
  }));
}

function toggleFold(component) {
  if (S.folded.has(component)) S.folded.delete(component);
  else S.folded.add(component);
  try { localStorage.setItem('ripple-folded', JSON.stringify([...S.folded])); } catch { /* storage unavailable */ }
  S.columns = null;
  if (S.selected && [...S.folded].some((c) => c === S.selected || S.nodes.get(`group:${c}`)?.members.includes(S.selected)))
    S.selected = `group:${[...S.folded].find((c) => c === S.selected || S.nodes.get(`group:${c}`)?.members.includes(S.selected))}`;
  else if (S.selected?.startsWith('group:') && !S.folded.has(S.selected.slice(6))) S.selected = S.selected.slice(6);
  renderGroupChips();
  render();
}

/**
 * The right button went down on a block: released quickly it toggles the pin; held for INSERT_HOLD_MS it opens the
 * block's menu (release over an entry, or click it).
 */
function startNodeHold(id, event) {
  let menuOpen = false;
  const timer = setTimeout(() => { menuOpen = true; showNodeMenu(id, event); }, INSERT_HOLD_MS);
  const up = (e) => {
    if (e.button !== 2) return;
    window.removeEventListener('mouseup', up, true);
    clearTimeout(timer);
    if (!menuOpen) togglePin(id);
  };
  window.addEventListener('mouseup', up, true);
}

/**
 * Holding right-click on a node: pin it, and create code from it (REACTIONS_SPEC 9.1): react to a variable's changes or to
 * every write, or define it. A reaction's block is found by its key, so an existing one is opened, never duplicated.
 */
function showNodeMenu(id, event) {
  const menu = $('node-menu');
  const node = S.nodes.get(id);
  const items = [[S.pinned.has(id) ? 'Unpin' : 'Pin on screen', () => togglePin(id)]];
  if (id.startsWith('group:')) items.push(['Expand group', () => toggleFold(id.slice(6))]);
  else if (VARIABLE_KINDS.has(node?.kind)) {
    const label = node.perEntity ? ', per entity' : '';
    items.push([`React to changes${label}`, () => reactTo(id, 'change')]);
    if (!node.defined) items.push([`React to every write${label}`, () => reactTo(id, 'write')]);
    if (node.defined) items.push(['Open its definition', () => openFragment(node.fragment)]);
    else if (!node.world && !S.edges.some((e) => e.to === id && e.kind === 'write')) items.push(['Define this', () => defineThis(id)]);
    if (S.nodes.has(`group:${id}`)) items.push([S.folded.has(id) ? 'Expand group' : 'Fold group', () => toggleFold(id)]);
  } else if (node?.fragment) items.push(['Open code', () => openFragment(node.fragment)]);
  menu.replaceChildren(...items.map(([text, act]) => {
    const b = document.createElement('button');
    b.type = 'button';
    b.textContent = text;
    b.onclick = () => { menu.hidden = true; act(); };
    b.addEventListener('mouseup', (e) => { if (e.button === 2) { menu.hidden = true; act(); } }); // released over it after holding
    b.addEventListener('contextmenu', (e) => e.preventDefault());
    return b;
  }));
  const pane = $('graph-pane').getBoundingClientRect();
  menu.style.left = `${event.clientX - pane.left}px`;
  menu.style.top = `${event.clientY - pane.top}px`;
  menu.hidden = false;
  const close = (e) => { if (!menu.contains(e.target)) { menu.hidden = true; window.removeEventListener('mousedown', close, true); } };
  window.addEventListener('mousedown', close, true);
}

/**
 * Opens the reaction to a variable's changes ('change') or writes ('write'): the existing block for that key, whatever
 * it is called, or a new one, named by what it will do (D101).
 */
async function reactTo(id, mode) {
  const v = S.nodes.get(id);
  const type = v.type ?? 'int';
  const trigger = mode === 'write' ? `Written<${type}> ${id}` : `${type} ${id}`;
  const params = v.perEntity ? ['Entity e', trigger] : [trigger];
  const key = reactionKeyName(trigger) + (v.perEntity ? ' with Entity' : '');
  const existing = existingBlock(key);
  if (existing) {
    await openFragment(existing.fragment);
    showToast(`Opened the existing block for this trigger: ${displayName(existing.id)}`);
    return;
  }
  const suggestion = mode === 'write' ? `On${id}Written` : `On${id}Changed`;
  const name = (prompt(`Name the new reaction to ${mode === 'write' ? `every write of ${id}` : `changes of ${id}`} by what it will do:`, suggestion) ?? '').trim();
  if (!name) return;
  const problem = insertNameProblem(name);
  if (problem) { showToast(problem); return; }
  try {
    const result = await api('/api/fragments', { method: 'POST', body: JSON.stringify({ name, text: `void ${name}(${params.join(', ')})\n{\n    \n}\n` }) });
    await loadGraph();
    await openFragment(result.renamedTo ?? name, 3);
    showToast(`New reaction: ${result.renamedTo ?? name}`);
  } catch (err) { showToast(`Could not create it: ${err.message}`); }
}

/** The reaction with this key, if there is one: one block per key, whatever its name (REACTIONS_SPEC 4.2). */
const existingBlock = (key) => S.graph.nodes.find((n) => n.graphKind === 'reaction' && (n.key === key || n.id === key));

/** Turns a variable nothing writes into a definition: its declaration becomes an expression to fill in (unsaved). */
async function defineThis(id) {
  const v = S.nodes.get(id);
  if (!v?.fragment) return;
  await openFragment(v.fragment);
  const text = v.perEntity ? `${v.type} ${id}(in Vector2 Position) => default;\n` : `${v.type} ${id} => default;\n`;
  ed.setValue(text);
  updateDirty();
  setSaveStatus('Write its definition, then save', '');
}

/** A host picked an entity (POST /api/select, e.g. clicked in the game): inspect it. Picks made before this page opened are skipped. */
function followPick(pick) {
  const seq = pick?.seq ?? 0;
  if (S.pickSeq === undefined) { S.pickSeq = seq; return; }
  if (seq === S.pickSeq) return;
  S.pickSeq = seq;
  inspect({ kind: 'entity', id: pick.entity });
}

/**
 * The side panel's width (drag its left edge; double-click to reset) and the Code tab's Problems list (click its
 * header to fold it). Both are remembered.
 */
function initSideLayout() {
  const side = $('side');
  const store = (key, value) => { try { value == null ? localStorage.removeItem(key) : localStorage.setItem(key, value); } catch { /* storage unavailable */ } };
  const read = (key) => { try { return localStorage.getItem(key); } catch { return null; } };
  const setWidth = (px) => {
    if (px == null) { side.style.width = ''; side.style.maxWidth = ''; return; }
    side.style.width = `${px}px`;
    side.style.maxWidth = 'none';
  };
  const clamp = (px) => Math.max(340, Math.min(window.innerWidth - 240, px));
  const saved = Number(read('ripple-side-w'));
  if (saved > 0) setWidth(clamp(saved));

  const handle = $('side-resize');
  handle.addEventListener('mousedown', (e) => {
    if (e.button !== 0) return;
    e.preventDefault();
    const startX = e.clientX, start = side.getBoundingClientRect().width;
    handle.classList.add('dragging');
    document.body.classList.add('resizing-side');
    const move = (m) => setWidth(clamp(start + (startX - m.clientX)));
    const up = () => {
      window.removeEventListener('mousemove', move);
      window.removeEventListener('mouseup', up);
      handle.classList.remove('dragging');
      document.body.classList.remove('resizing-side');
      store('ripple-side-w', String(Math.round(side.getBoundingClientRect().width)));
    };
    window.addEventListener('mousemove', move);
    window.addEventListener('mouseup', up);
  });
  handle.addEventListener('dblclick', () => { setWidth(null); store('ripple-side-w', null); });
  window.addEventListener('resize', () => { if (side.style.width) setWidth(clamp(parseFloat(side.style.width))); });

  const tab = $('tab-code');
  const head = $('diag-head');
  const fold = (folded) => {
    tab.classList.toggle('problems-folded', folded);
    head.setAttribute('aria-expanded', String(!folded));
  };
  fold(read('ripple-problems-folded') === '1');
  head.addEventListener('click', () => {
    const folded = !tab.classList.contains('problems-folded');
    fold(folded);
    store('ripple-problems-folded', folded ? '1' : null);
  });
}
