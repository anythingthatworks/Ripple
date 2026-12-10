'use strict';

// ---- loops: the ways a variable comes back round to itself. Time runs the player's movement, which moves the player into
// the kill box, which kills the player, which resets Time: each loop is a chain of the graph's edges from the variable (or
// reaction) back to it, shortest first. By default only causes count (a trigger, a definition, a write: what makes
// something run or change); with reads on, a reaction that only reads a variable counts too (it uses the value next
// frame, but nothing runs because of it). Each step that waits for the next frame is marked, and the loop says how many
// frames one turn takes. Choosing a loop marks it on the graph; "Show on graph" widens the view until all of it is there.

const LOOPS = { target: null, reads: false, found: [], chosen: -1, truncated: false };

const LOOP_MAX_EDGES = 16;      // the longest loop looked for (8 variables and 8 reactions)
const LOOP_MAX_FOUND = 60;      // loops listed at most
const LOOP_BUDGET = 400000;     // search steps at most (a large program has very many long loops)

/** The edge kinds that make a loop: what causes runs and changes, and (optionally) reads. Stronger kinds first. */
const LOOP_RANK = { write: 0, defines: 1, trigger: 2, next: 3, read: 4 };

/** from -> Map(to -> edge): one edge per pair, the strongest. */
function loopAdjacency(reads) {
  const out = new Map();
  for (const e of S.edges) {
    const rank = LOOP_RANK[e.kind];
    if (rank === undefined || (e.kind === 'read' && !reads)) continue;
    if (e.spawnInit) continue;
    if (!out.has(e.from)) out.set(e.from, new Map());
    const to = out.get(e.from);
    const had = to.get(e.to);
    if (!had || LOOP_RANK[had.kind] > rank) to.set(e.to, e);
  }
  return out;
}

/** Every node that can reach `target` along the adjacency (the only ones a loop through it can pass). */
function reachesTarget(out, target) {
  const back = new Map();
  for (const [from, tos] of out) for (const to of tos.keys()) {
    if (!back.has(to)) back.set(to, []);
    back.get(to).push(from);
  }
  const seen = new Set([target]);
  const stack = [target];
  while (stack.length) for (const p of back.get(stack.pop()) ?? []) if (!seen.has(p)) { seen.add(p); stack.push(p); }
  return seen;
}

/**
 * The simple loops through `target`, shortest first: a depth-first search from it, deepened one edge at a time so short
 * loops are found before long ones, and stopped at LOOP_MAX_FOUND loops or LOOP_BUDGET steps.
 */
function findLoops(target, reads) {
  const out = loopAdjacency(reads);
  const can = reachesTarget(out, target);
  const found = [];
  let steps = 0;
  let truncated = false;
  for (let length = 1; length <= LOOP_MAX_EDGES && found.length < LOOP_MAX_FOUND && !truncated; length++) {
    const path = [target];
    const edges = [];
    const on = new Set([target]);
    const walk = (at) => {
      if (found.length >= LOOP_MAX_FOUND) return;
      if (++steps > LOOP_BUDGET) { truncated = true; return; }
      const next = out.get(at);
      if (!next) return;
      for (const [to, e] of next) {
        if (truncated || found.length >= LOOP_MAX_FOUND) return;
        if (to === target) {
          if (edges.length + 1 === length) found.push({ nodes: [...path], edges: [...edges, e] });
          continue;
        }
        if (on.has(to) || !can.has(to) || edges.length + 1 >= length) continue;
        path.push(to); edges.push(e); on.add(to);
        walk(to);
        path.pop(); edges.pop(); on.delete(to);
      }
    };
    walk(target);
  }
  if (found.length >= LOOP_MAX_FOUND) truncated = true;
  return { found, truncated };
}

/** Whether a step waits for the next frame: a read sees the start of the instant, a Next trigger runs next instant. */
const loopNextFrame = (e) => e.kind === 'read' || e.kind === 'next';

function loopStepLabel(e) {
  switch (e.kind) {
    case 'trigger': return e.mark === 'write' ? 'runs on every set' : 'runs on change';
    case 'next': return 'runs next frame';
    case 'defines': return 'defines';
    case 'write': return e.mark === 'add' ? 'adds to' : 'sets';
    case 'read': return 'read next frame';
    default: return e.kind;
  }
}

/** Opens the panel on `id` (a variable or reaction), or on what is inspected, or asks which. */
function openLoops(id) {
  const target = id ?? (S.selected && S.nodes.has(S.selected) && !S.selected.startsWith('group:') ? S.selected : null);
  $('loops-panel').hidden = false;
  $('loops-button').setAttribute('aria-pressed', 'true');
  fillLoopTargets();
  if (target) runLoops(target);
  else {
    LOOPS.target = null;
    LOOPS.found = [];
    renderLoops();
    $('loops-target').focus();
  }
}

function closeLoops() {
  $('loops-panel').hidden = true;
  $('loops-button').setAttribute('aria-pressed', 'false');
  LOOPS.chosen = -1;
  markLoopOnGraph();
}

function fillLoopTargets() {
  const list = $('loops-names');
  const names = [...S.nodes.values()].filter((n) => !n.id.startsWith('group:'))
    .sort((a, b) => (isVariable(a.id) ? 0 : 1) - (isVariable(b.id) ? 0 : 1) || a.id.localeCompare(b.id));
  list.replaceChildren(...names.map((n) => {
    const o = document.createElement('option');
    o.value = n.id;
    o.label = isVariable(n.id) ? 'variable' : `reaction${n.label ? ': ' + n.label : ''}`;
    return o;
  }));
}

function runLoops(target) {
  $('loops-panel').classList.remove('collapsed');
  if (!S.nodes.has(target)) { showToast(`No variable or reaction called ${target}`); return; }
  LOOPS.target = target;
  $('loops-target').value = target;
  const { found, truncated } = findLoops(target, LOOPS.reads);
  LOOPS.found = found;
  LOOPS.truncated = truncated;
  LOOPS.chosen = found.length ? 0 : -1;
  renderLoops();
  markLoopOnGraph();
}

function renderLoops() {
  const body = $('loops-list');
  const summary = $('loops-summary');
  body.replaceChildren();
  if (!LOOPS.target) { summary.textContent = 'Choose a variable or reaction to see the loops through it.'; return; }
  const what = LOOPS.reads ? 'causes and reads' : 'causes';
  if (!LOOPS.found.length) {
    summary.textContent = `Nothing that ${displayName(LOOPS.target)} sets off comes back to it through ${what}`
      + (LOOPS.reads ? '.' : ' (turn on reads to count values used the next frame).');
    return;
  }
  summary.textContent = `${LOOPS.found.length}${LOOPS.truncated ? '+' : ''} loop${LOOPS.found.length === 1 ? '' : 's'} through `
    + `${displayName(LOOPS.target)} (${what}), shortest first${LOOPS.truncated ? '; the rest are longer' : ''}.`;
  const panel = $('loops-panel');
  const collapsed = panel.classList.contains('collapsed') && LOOPS.chosen >= 0;
  $('loops-expand').hidden = !collapsed;
  LOOPS.found.forEach((loop, i) => {
    if (collapsed && i !== LOOPS.chosen) return;
    const item = document.createElement('div');
    item.className = 'loop' + (i === LOOPS.chosen ? ' chosen' : '');
    const frames = loop.edges.filter(loopNextFrame).length;
    const head = document.createElement('div');
    head.className = 'loop-head';
    head.textContent = `${loop.nodes.length} ${loop.nodes.length === 1 ? 'step' : 'steps'} · `
      + (frames === 0 ? 'all in one frame' : `${frames} frame${frames === 1 ? '' : 's'} a turn`);
    const show = document.createElement('button');
    show.textContent = 'Show on graph';
    show.title = 'Inspect the start of this loop and widen the view until every step of it is on screen';
    show.onclick = (ev) => { ev.stopPropagation(); LOOPS.chosen = i; $('loops-panel').classList.add('collapsed'); renderLoops(); showLoopOnGraph(loop); };
    head.append(show);
    const chain = document.createElement('div');
    chain.className = 'loop-chain';
    loop.nodes.forEach((id, k) => {
      chain.append(loopChip(id));
      const e = loop.edges[k];
      const step = document.createElement('span');
      step.className = 'loop-step' + (loopNextFrame(e) ? ' next-frame' : '') + (e.kind === 'read' ? ' read' : '');
      step.textContent = `→ ${loopStepLabel(e)} →`;
      chain.append(step);
    });
    const back = loopChip(loop.nodes[0]);
    back.classList.add('again');
    back.title += ' (round again)';
    chain.append(back);
    item.append(head, chain);
    item.onclick = () => { LOOPS.chosen = i; renderLoops(); markLoopOnGraph(); };
    body.append(item);
  });
}

function loopChip(id) {
  const chip = document.createElement('button');
  chip.className = 'loop-node ' + (isVariable(id) ? 'variable' : 'reaction');
  chip.textContent = displayName(id);
  chip.title = `Inspect ${id}`;
  chip.onclick = (ev) => { ev.stopPropagation(); select(id, { openCode: false }); };
  return chip;
}

/** Marks the chosen loop's nodes and edges on the graph, where they are drawn. Called after every redraw. */
function markLoopOnGraph() {
  if (!S.scene) return;
  const loop = !$('loops-panel')?.hidden && LOOPS.chosen >= 0 ? LOOPS.found[LOOPS.chosen] : null;
  const ids = new Set(loop?.nodes ?? []);
  const keys = new Set((loop?.edges ?? []).map((e) => edgeKey(e)));
  for (const item of S.scene.nodes.values()) item.g.classList.toggle('in-loop', ids.has(item.id));
  for (const se of S.scene.edges.values()) edgeClass(se, keys.has(se.edge.key), 'in-loop');
}

/** Inspects the loop's first step and widens the view until every step is drawn (or the whole program is). */
function showLoopOnGraph(loop) {
  select(loop.nodes[0], { openCode: false });
  const has = (plan) => loop.nodes.every((id) => plan.nodes.has(id) || plan.nodes.has(junctionKey(id)));
  let plan = planView(S.degree, { layout: false });
  for (let d = S.degree + 1; !has(plan) && plan.canGrow && d < WHOLE_GRAPH; d++) plan = planView(d, { layout: false });
  if (!has(plan)) plan = planView(WHOLE_GRAPH, { layout: false });
  showDegree(planView(plan.degree));
  const missing = loop.nodes.filter((id) => !S.plan.nodes.has(id) && !S.plan.nodes.has(junctionKey(id)));
  if (missing.length) showToast(`${missing.map(displayName).join(', ')} not drawn: ${S.show.variables ? 'reactions' : 'variables'} are hidden`);
}

function initLoops() {
  $('loops-button').onclick = () => ($('loops-panel').hidden ? openLoops() : closeLoops());
  $('loops-close').onclick = closeLoops;
  const reads = $('loops-reads');
  reads.checked = LOOPS.reads;
  reads.onchange = () => { LOOPS.reads = reads.checked; if (LOOPS.target) runLoops(LOOPS.target); };
  const input = $('loops-target');
  input.onchange = () => { if (input.value.trim()) runLoops(input.value.trim()); };
  input.onkeydown = (ev) => { if (ev.key === 'Enter' && input.value.trim()) runLoops(input.value.trim()); if (ev.key === 'Escape') closeLoops(); };
  $('loops-expand').onclick = () => { $('loops-panel').classList.remove('collapsed'); renderLoops(); };
  $('loops-current').onclick = () => { if (S.selected) runLoops(S.selected); };
}
