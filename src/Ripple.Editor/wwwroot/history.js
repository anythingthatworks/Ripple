'use strict';

// History and the why chain (HISTORY_SPEC H3, H4, H6): the transport bar and its keys, the frame strip as a scrubber
// (playhead, stale frames, reload ticks, cut, divergence, loop bracket), and the Why tab. The graph itself always shows
// the program as it is now: paused, playing back slowly or live. Loaded before app.js, which calls initHistory(),
// onHistoryLive(msg) and the strip functions.

const SPEEDS = [1, 0.5, 0.25, 0.1];
const SPEED_LABEL = new Map([[1, '1×'], [0.5, '½×'], [0.25, '¼×'], [0.1, '⅒×']]);
const speedLabel = (s) => SPEED_LABEL.get(SPEEDS.find((x) => Math.abs(x - s) < 1e-3) ?? 1);
const HISTORY_POLL_MS = 300;

const H = {
  mode: 'live', cursor: -1, head: -1, oldest: 0, speed: 1, loop: null, divergence: null, endOfRecording: false,
  cut: null, codeVersion: 0,
  frames: [],                // [{ frame, durationMs, codeVersion, stale, diverged }], oldest first
  drag: null,
  seekQueued: null,
  seeking: false,
  lastFetch: 0,
  fetching: false,
  divergenceShown: '',
  iterationShown: '',
  why: null,                 // { variable, frame, entity, root: step, expanded: Map(id -> step) }
  whyPath: false,
};

// ------------------------------------------------------------------ transport

/** Sends a transport action; the reply carries the new mode, cursor, head, speed and loop. */
async function transport(action, extra = {}) {
  try {
    const status = await api('/api/control', { method: 'POST', body: JSON.stringify({ action, ...extra }) });
    onHistoryStatus(status);
    await fetchHistory(true);
    if (status.mode === 'paused') followCursor();
    return status;
  } catch (err) {
    showToast(err.message);
    return null;
  }
}

const playing = () => H.mode === 'live' || H.mode === 'playback' || H.mode === 'loop';

function togglePlay() { return transport(playing() ? 'pause' : 'resume'); }

function stepForward() { if (H.mode === 'paused') transport('step').then(() => setTimeout(() => fetchHistory(true).then(followCursor), 60)); }

function stepBack() { if (H.mode === 'paused') transport('stepBack'); }

function changeSpeed(delta) {
  const i = SPEEDS.findIndex((s) => Math.abs(s - H.speed) < 1e-3);
  const next = SPEEDS[Math.max(0, Math.min(SPEEDS.length - 1, (i < 0 ? 0 : i) + delta))];
  if (next !== H.speed) transport('speed', { scale: next });
}

function toggleLoop() {
  if (H.loop) { transport('loopOff'); return; }
  transport('loop'); // the whole saved timeline
}

/** Applies a status (control reply, live message or history): mode, cursor, head, speed, loop, divergence. */
function onHistoryStatus(s) {
  noticeWatch(s);
  if (!s || s.mode === undefined) return;
  const moved = s.cursor !== H.cursor || s.mode !== H.mode;
  H.mode = s.mode;
  H.cursor = s.cursor;
  H.head = s.head;
  H.oldest = s.oldest ?? H.oldest;
  H.speed = s.speed ?? H.speed;
  H.loop = s.loop ?? null;
  H.divergence = s.divergence ?? null;
  H.endOfRecording = !!s.endOfRecording;
  S.paused = H.mode === 'paused';
  renderTransport();
  if (H.divergence) {
    const key = `${H.divergence.frame}:${H.divergence.variables.join(',')}`;
    if (key !== H.divergenceShown) {
      H.divergenceShown = key;
      showToast(`The new code diverged at frame ${H.divergence.frame}: ${H.divergence.variables.join(', ')}`);
    }
  }
  const loopDiff = H.loop?.iterationDivergence;
  if (loopDiff) {
    const key = `${H.loop.iteration}:${loopDiff.frame}`;
    if (key !== H.iterationShown) {
      H.iterationShown = key;
      showToast(`Iteration ${H.loop.iteration - 1} diverged from ${H.loop.iteration - 2} at frame ${loopDiff.frame}: ${loopDiff.variables.join(', ')}`);
    }
  }
  if (moved) {
    renderVariablesHeading();
    if (typeof LANG !== 'undefined') LANG.hintsChanged?.fire();
  }
}

function renderTransport() {
  const paused = H.mode === 'paused';
  $('t-play').textContent = playing() ? 'Pause' : 'Play';
  $('t-play').title = playing() ? 'Pause (F8)' : (H.cursor < H.head ? 'Play the recording from here (F8)' : 'Play live (F8)');
  $('t-step').disabled = !paused;
  $('t-back').disabled = !paused || H.cursor <= H.oldest;
  $('t-oldest').disabled = H.head < 0 || H.cursor <= H.oldest;
  $('t-head').disabled = H.mode === 'live';
  $('t-loop').classList.toggle('on', !!H.loop);
  $('t-loop').textContent = H.loop ? 'End loop' : 'Loop';
  const speed = $('t-speed');
  if (Math.abs(Number(speed.value) - H.speed) > 1e-3) speed.value = String(SPEEDS.find((s) => Math.abs(s - H.speed) < 1e-3) ?? 1);

  const badge = $('mode-badge');
  const label = {
    live: H.speed === 1 ? '' : `LIVE ${speedLabel(H.speed)}`,
    paused: H.endOfRecording ? 'END OF RECORDING' : 'PAUSED',
    playback: `PLAYBACK ${speedLabel(H.speed)}`,
    loop: H.loop ? `LOOP ${H.loop.from}–${H.loop.to} · #${H.loop.iteration}` : 'LOOP',
  }[H.mode] ?? '';
  badge.textContent = label;
  badge.hidden = !label;
  badge.className = `badge mode-${H.mode}`;
  $('frame').textContent = H.cursor < 0 ? '—' : H.cursor === H.head ? `frame ${H.cursor}` : `frame ${H.cursor} of ${H.head}`;
}

/** While paused, the frame detail follows the cursor. */
function followCursor() {
  if (H.mode !== 'paused' || H.cursor < 0) return;
  if (S.selectedFrame !== H.cursor) selectFrame(H.cursor, { quiet: true });
}

function renderVariablesHeading() {
  const note = $('variables-at');
  if (!note) return;
  const past = H.mode !== 'live' && H.cursor >= 0 && H.cursor < H.head;
  note.hidden = !past && H.mode === 'live';
  note.textContent = past ? `Values at frame ${H.cursor} (${H.head - H.cursor} frame${H.head - H.cursor === 1 ? '' : 's'} before the head)` : `Values at frame ${H.cursor}`;
}

function initTransport() {
  $('t-oldest').onclick = () => transport('oldest');
  $('t-back').onclick = stepBack;
  $('t-play').onclick = togglePlay;
  $('t-step').onclick = stepForward;
  $('t-head').onclick = () => { transport('head'); backToLive(); };
  $('t-loop').onclick = toggleLoop;
  $('t-speed').onchange = () => transport('speed', { scale: Number($('t-speed').value) });

  // Capture phase: F8, F10 and Shift+F10 work even while the code editor has focus.
  window.addEventListener('keydown', (e) => {
    if (e.key === 'F8') { e.preventDefault(); e.stopPropagation(); togglePlay(); }
    else if (e.key === 'F10' && e.shiftKey) { e.preventDefault(); e.stopPropagation(); stepBack(); }
    else if (e.key === 'F10') { e.preventDefault(); e.stopPropagation(); stepForward(); }
  }, true);
  window.addEventListener('keydown', (e) => {
    if (e.ctrlKey || e.metaKey || e.altKey) return;
    const typing = e.target.closest?.('input, textarea, select, [contenteditable], .monaco-editor');
    if (typing || $('insert').open) return;
    if (e.key === 'Home') { e.preventDefault(); transport('oldest'); }
    else if (e.key === 'End') { e.preventDefault(); transport('head'); backToLive(); }
    else if (e.key === '[') { e.preventDefault(); changeSpeed(1); }
    else if (e.key === ']') { e.preventDefault(); changeSpeed(-1); }
    else if (e.key === 'l' || e.key === 'L') { e.preventDefault(); toggleLoop(); }
    else if (e.key === 'Escape' && H.loop) { e.preventDefault(); transport('loopOff'); }
    else if ((e.key === 'w' || e.key === 'W') && S.selected && isVariable(S.selected)) { e.preventDefault(); askWhy(S.selected); }
  });
  renderTransport();
}

// ------------------------------------------------------------------ the frame strip: a scrubber

async function fetchHistory(force = false) {
  const now = performance.now();
  if (H.fetching || (!force && now - H.lastFetch < HISTORY_POLL_MS)) return;
  H.fetching = true;
  H.lastFetch = now;
  try {
    const h = await api('/api/history');
    H.frames = h.frames;
    H.cut = h.cut;
    H.codeVersion = h.codeVersion;
    onHistoryStatus(h);
    drawStrip();
  } catch { /* the next message tries again */ } finally {
    H.fetching = false;
  }
}

/** Live frames from the WebSocket extend the strip without a fetch; other modes fetch (frames get recomputed). */
function pushFrameDurations(list) {
  if (H.mode !== 'live') return;
  for (const f of list) {
    if (H.frames.length && f.frame <= H.frames[H.frames.length - 1].frame) continue;
    H.frames.push({ frame: f.frame, durationMs: f.durationMs, codeVersion: H.codeVersion, stale: false, diverged: false });
  }
  if (H.frames.length > STRIP_FRAMES) H.frames.splice(0, H.frames.length - STRIP_FRAMES);
}

/** Called for every live message: the status, then the strip. */
function onHistoryLive(msg) {
  const before = `${H.mode}:${H.cursor}:${H.head}`;
  onHistoryStatus(msg);
  const changed = before !== `${H.mode}:${H.cursor}:${H.head}`;
  if (H.mode === 'live') {
    if (changed && !before.startsWith('live:')) fetchHistory(true);
    pushFrameDurations(msg.frameDurations ?? []);
  } else if (H.mode === 'paused') {
    if (changed) fetchHistory(true).then(followCursor);   // e.g. playback reached the end, or a step from elsewhere
  } else {
    fetchHistory();                     // playback and loops recompute frames
    followCursorQuietly();
  }
  drawStrip();
}

/** During playback the frame detail tracks the cursor, at most a few times a second. */
function followCursorQuietly() {
  const now = performance.now();
  if (now - (H.lastFollow ?? 0) < 400) return;
  H.lastFollow = now;
  if (H.cursor >= 0 && S.selectedFrame !== H.cursor) selectFrame(H.cursor, { quiet: true });
}

function stripGeometry() {
  const canvas = $('strip');
  const width = canvas.clientWidth;
  const bar = width / STRIP_FRAMES;
  const frames = H.frames;
  const last = frames.length ? frames[frames.length - 1].frame : 0;
  // Frames sit right-aligned, one slot each: x of a frame number.
  const xOf = (frame) => width - (last - frame + 1) * bar;
  const frameAt = (x) => Math.round(last - (width - x) / bar + 0.5);
  return { canvas, width, height: canvas.clientHeight, bar, xOf, frameAt, first: frames.length ? frames[0].frame : 0, last };
}

function drawStrip() {
  const g = stripGeometry();
  const { canvas, width, height, bar, xOf } = g;
  if (!width || !height) return;
  const dpr = window.devicePixelRatio || 1;
  if (canvas.width !== Math.round(width * dpr) || canvas.height !== Math.round(height * dpr)) {
    canvas.width = Math.round(width * dpr);
    canvas.height = Math.round(height * dpr);
  }
  const ctx = canvas.getContext('2d');
  ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
  ctx.clearRect(0, 0, width, height);
  const top = 9;                        // room for markers above the bars
  const budgetY = top + (height - top) * 0.25;
  const colors = { ok: css('--budget-ok'), near: css('--budget-near'), over: css('--budget-over'), muted: css('--muted'),
    focus: css('--focus'), warn: css('--warn'), error: css('--error'), text: css('--text'), panel: css('--panel-2') };

  // The loop bracket behind the bars.
  for (const [range, fill] of [[H.loop, 'rgba(138,180,255,0.10)']]) {
    if (!range) continue;
    const x0 = xOf(range.from), x1 = xOf(range.to) + bar;
    ctx.fillStyle = fill;
    ctx.fillRect(x0, top, x1 - x0, height - top);
    if (range === H.loop) {
      ctx.strokeStyle = colors.focus;
      ctx.lineWidth = 1.5;
      ctx.beginPath();
      ctx.moveTo(x0 + 3, top + 1); ctx.lineTo(x0, top + 1); ctx.lineTo(x0, height - 1); ctx.lineTo(x0 + 3, height - 1);
      ctx.moveTo(x1 - 3, top + 1); ctx.lineTo(x1, top + 1); ctx.lineTo(x1, height - 1); ctx.lineTo(x1 - 3, height - 1);
      ctx.stroke();
    }
  }

  // Bars: frame time; ghosts for stale frames (computed by code that changed behind them), on a faint band so a stale
  // stretch reads at a glance even where the bars are short.
  let previousVersion = null;
  for (const f of H.frames) {
    const x = xOf(f.frame);
    if (f.stale) {
      ctx.fillStyle = 'rgba(133,140,153,0.13)';
      ctx.fillRect(x, top, Math.max(1, bar), height - top);
    }
    const h = Math.max(2, Math.min(height - top, (f.durationMs / TARGET_FRAME_MS) * (height - budgetY)));
    const color = f.durationMs > TARGET_FRAME_MS ? colors.over : f.durationMs > TARGET_FRAME_MS * 0.75 ? colors.near : colors.ok;
    const w = Math.max(1, bar - (bar > 2 ? 0.5 : 0));
    if (f.stale) {
      ctx.strokeStyle = colors.muted;
      ctx.globalAlpha = 0.55;
      ctx.lineWidth = 1;
      ctx.strokeRect(x + 0.5, height - h + 0.5, Math.max(0.5, w - 1), h - 1);
      ctx.globalAlpha = 1;
    } else {
      ctx.fillStyle = color;
      ctx.globalAlpha = f.frame > H.cursor ? 0.55 : 1;
      ctx.fillRect(x, height - h, w, h);
      ctx.globalAlpha = 1;
    }
    if (f.diverged) {
      ctx.fillStyle = colors.warn;
      ctx.fillRect(x, height - 3, Math.max(1, bar), 3);
    }
    // A reload: a tick with the new code version where it changes.
    if (previousVersion !== null && f.codeVersion !== previousVersion) {
      ctx.strokeStyle = colors.text;
      ctx.lineWidth = 1;
      ctx.beginPath();
      ctx.moveTo(x + 0.5, 0); ctx.lineTo(x + 0.5, top + 4);
      ctx.stroke();
      ctx.fillStyle = colors.text;
      ctx.font = '9px ui-monospace, Consolas, monospace';
      ctx.fillText(`v${f.codeVersion}`, x + 2, 8);
    }
    previousVersion = f.codeVersion;
  }

  // The take-over cut, the divergence point.
  if (H.cut != null && H.cut >= g.first && H.cut <= g.last) {
    const x = xOf(H.cut) + bar;
    ctx.strokeStyle = colors.focus;
    ctx.setLineDash([2, 2]);
    ctx.beginPath(); ctx.moveTo(x + 0.5, top); ctx.lineTo(x + 0.5, height); ctx.stroke();
    ctx.setLineDash([]);
  }
  if (H.divergence && H.divergence.frame >= g.first && H.divergence.frame <= g.last) {
    const x = xOf(H.divergence.frame) + bar / 2;
    ctx.fillStyle = colors.warn;
    ctx.beginPath(); ctx.moveTo(x - 5, 0); ctx.lineTo(x + 5, 0); ctx.lineTo(x, 7); ctx.closePath(); ctx.fill();
  }

  // Budget line.
  ctx.strokeStyle = colors.muted;
  ctx.setLineDash([3, 3]);
  ctx.lineWidth = 1;
  ctx.beginPath(); ctx.moveTo(0, budgetY + 0.5); ctx.lineTo(width, budgetY + 0.5); ctx.stroke();
  ctx.setLineDash([]);
  ctx.fillStyle = colors.muted;
  ctx.font = '10px ui-monospace, Consolas, monospace';
  ctx.fillText('16.7 ms', 4, budgetY - 3);

  // The playhead: the frame on screen.
  if (H.cursor >= 0 && H.frames.length) {
    const x = Math.round(xOf(H.cursor) + bar / 2) + 0.5;
    ctx.strokeStyle = colors.focus;
    ctx.lineWidth = 2;
    ctx.beginPath(); ctx.moveTo(x, top); ctx.lineTo(x, height); ctx.stroke();
    ctx.fillStyle = colors.focus;
    ctx.beginPath(); ctx.moveTo(x - 5, top - 6); ctx.lineTo(x + 5, top - 6); ctx.lineTo(x, top + 1); ctx.closePath(); ctx.fill();
  }
}

function frameInfo(frame) {
  const f = H.frames.find((x) => x.frame === frame);
  if (!f) return '';
  const parts = [`frame ${frame}`, `${f.durationMs.toFixed(3)} ms`, `code v${f.codeVersion}`];
  if (f.stale) parts.push('stale: computed by code that has changed since (play to recompute)');
  if (f.diverged) parts.push('differs from the old timeline');
  if (H.divergence?.frame === frame) parts.push(`diverged here: ${H.divergence.variables.join(', ')}` +
    (H.divergence.oneSided.length ? ` (only on one side: ${H.divergence.oneSided.join(', ')})` : ''));
  if (H.cut === frame) parts.push('the tape was cut here (take-over)');
  if (H.loop && frame >= H.loop.from && frame <= H.loop.to) parts.push(`in the loop ${H.loop.from}–${H.loop.to}`);
  return parts.join(' · ');
}

/** Seeks to a frame; while a seek is in flight, only the latest requested frame is sent next. */
async function seekTo(frame) {
  frame = Math.max(H.oldest, Math.min(H.head, frame));
  H.seekQueued = frame;
  if (H.seeking) return;
  H.seeking = true;
  try {
    while (H.seekQueued != null) {
      const target = H.seekQueued;
      H.seekQueued = null;
      if (target === H.cursor && H.mode === 'paused') continue;
      try {
        onHistoryStatus(await api('/api/control', { method: 'POST', body: JSON.stringify({ action: 'seek', frame: target }) }));
      } catch (err) { showToast(err.message); break; }
      drawStrip();
    }
  } finally {
    H.seeking = false;
  }
  if (!$('tab-entities').hidden) refreshEntity();
  await fetchHistory(true);
  followCursor();
}

/** Click a frame to show it; drag anywhere on the strip to scrub. */
function initStrip() {
  const canvas = $('strip');
  const frameAtEvent = (e) => {
    const g = stripGeometry();
    return Math.max(g.first, Math.min(g.last, g.frameAt(e.clientX - canvas.getBoundingClientRect().left)));
  };
  canvas.addEventListener('mousedown', (e) => {
    if (e.button !== 0 || !H.frames.length) return;
    H.drag = true;
    seekTo(frameAtEvent(e));
    e.preventDefault();
  });
  window.addEventListener('mousemove', (e) => {
    if (H.drag) seekTo(frameAtEvent(e));
    else if (e.target === canvas) canvas.title = frameInfo(frameAtEvent(e));
  });
  window.addEventListener('mouseup', (e) => {
    if (!H.drag) return;
    H.drag = null;
    seekTo(frameAtEvent(e));
  });
  new ResizeObserver(drawStrip).observe(canvas);
}

/** A value from the why API as a short text. */
function shortValue(v) {
  if (v && typeof v === 'object' && 'of' in v && 'item' in v) return `#${v.entity}'s item of ${v.of}: ${formatValue(v.item, 120)}`;
  if (v && typeof v === 'object' && 'table' in v) return `{${v.count} entit${v.count === 1 ? 'y' : 'ies'}}`;
  if (v && typeof v === 'object' && 'items' in v) return v.count === 0 ? '[]' : `[${v.count} item${v.count === 1 ? '' : 's'}]`;
  if (v && typeof v === 'object' && 'entities' in v) return `${v.entities} entities`;
  if (v && typeof v === 'object' && 'down' in v) return v.down.length ? v.down.join('+') : 'no keys';
  return formatValue(v);
}

// ------------------------------------------------------------------ the why chain (H6)

/** Asks why a variable (or one entity's value) is what it is at a frame (the cursor by default), in the Why tab. */
async function askWhy(variable, frame = H.cursor, entity = null) {
  if (frame == null || frame < 0) { showToast('Nothing has run yet'); return; }
  switchTab('why');
  H.why = { variable, frame, entity, root: null, expanded: new Map() };
  clearWhyPath();
  renderWhy();
  try {
    const { step } = await api('/api/why', { method: 'POST', body: JSON.stringify({ variable, frame, entity }) });
    if (H.why?.variable !== variable || H.why.frame !== frame) return;
    H.why.root = step;
    H.why.expanded.set(step.id, step);
  } catch (err) {
    H.why.error = err.message;
  }
  renderWhy();
}

const label = (variable, entity) => (entity != null ? `${variable}[#${entity}]` : variable);

function stepTitle(step) {
  const name = label(step.variable, step.entity);
  const change = step.by.kind === 'beforeHistory' || step.by.kind === 'initial'
    ? `= ${shortValue(step.after)}`
    : (typeof describeChange === 'function' && describeChange(step.before, step.after)) || `${shortValue(step.before)} → ${shortValue(step.after)}`;
  const who = {
    functions: `frame ${step.frame}`,
    definition: `its definition · frame ${step.frame}`,
    input: `the ${step.by.name === 'keyboard' ? 'keyboard' : 'world'} · frame ${step.frame}`,
    hostEdit: `a host edit · before frame ${step.frame}`,
    spawn: `set when its entity was spawned · frame ${step.frame}`,
    initial: 'its initial value',
    beforeHistory: `unchanged since frame ${step.frame}, the oldest in history`,
  }[step.by.kind] ?? step.by.kind;
  return `${name} ${change} · ${who}`;
}

function renderWhy() {
  const tree = $('why-tree');
  const q = H.why;
  $('why-path').disabled = !q?.root;
  if (!q) {
    $('why-question').textContent = 'Select a variable and press W, click "Why?" in a hover, the Variables tab or the frame detail.';
    tree.replaceChildren();
    return;
  }
  const value = q.root ? ` = ${shortValue(q.root.after)}` : '';
  $('why-question').textContent = `Why is ${label(q.variable, q.entity)}${value} at frame ${q.frame}?`;
  if (q.error) { tree.replaceChildren(Object.assign(document.createElement('div'), { className: 'why-error', textContent: q.error })); return; }
  if (!q.root) { tree.replaceChildren(Object.assign(document.createElement('div'), { className: 'muted', textContent: 'Working it out…' })); return; }
  tree.replaceChildren(stepElement(q.root, 0));
  if (H.whyPath) drawWhyPath();
}

/**
 * One step (TRIGGERS_SPEC 7.5): the settled value, each contribution with the happening or change that invoked its
 * function (expandable: why did that happen?) and the line that wrote it, then what those functions read.
 */
function stepElement(step, depth) {
  const box = document.createElement('div');
  box.className = `why-step kind-${step.by.kind}${step.conflict ? ' conflict' : ''}`;
  const row = document.createElement('div');
  row.className = 'why-row';
  row.textContent = stepTitle(step);
  row.title = step.summary + (step.by.kind === 'functions' ? '\nClick: show this frame' : '');
  row.onclick = () => { if (step.by.kind !== 'initial' && step.by.kind !== 'beforeHistory') seekTo(step.frame); };
  box.append(row);
  if (step.by.kind !== 'functions') {
    const note = document.createElement('div');
    note.className = 'why-summary';
    note.textContent = step.summary;
    box.append(note);
  }
  for (const c of step.contributions ?? []) box.append(contributionElement(step, c, depth));
  if (step.conflict) {
    const warn = document.createElement('div');
    warn.className = 'why-error';
    warn.textContent = '⚠ more than one reaction set it this frame; the last in schedule order won';
    box.append(warn);
  }
  if (step.reads?.length) {
    const list = document.createElement('div');
    list.className = 'why-reads';
    const head = document.createElement('div');
    head.className = 'muted';
    head.textContent = step.by.kind === 'definition' ? 'what it is defined from (settled, same frame):' : 'what they read (at the start of the frame):';
    list.append(head);
    for (const read of step.reads) list.append(questionElement(`${label(read.variable, read.entity)} = ${shortValue(read.value)}`, read.why, depth, 'Set by the world'));
    box.append(list);
  }
  return box;
}

function contributionElement(step, c, depth) {
  const item = document.createElement('div');
  item.className = `why-contribution ${c.kind}`;
  const head = document.createElement('div');
  head.className = 'why-contribution-row';
  const sign = c.kind === 'add' ? '+' : '=';
  head.textContent = `${sign} ${shortValue(c.value)} from ${c.label ?? c.function}`;
  head.title = `${c.label ?? c.function} ${c.kind === 'add' ? 'added' : 'set'} ${shortValue(c.value)} · click to open its code`;
  head.onmouseenter = () => focusListener(c.function, true);
  head.onmouseleave = () => focusListener(c.function, false);
  head.onclick = () => {
    const line = c.lines[0];
    if (line) openFragment(line.fragment, line.line);
    else { const f = S.nodes.get(c.function)?.fragment; if (f) openFragment(f); }
  };
  item.append(head);
  item.append(questionElement(c.trigger.description, c.trigger.why, depth, 'The world wrote it'));
  for (const line of c.lines) {
    const code = document.createElement('div');
    code.className = 'why-line';
    const no = document.createElement('span');
    no.className = 'line-no';
    no.textContent = `${line.fragment}:${line.line}`;
    const text = document.createElement('code');
    text.textContent = line.text;
    code.append(no, text);
    code.onclick = () => openFragment(line.fragment, line.line);
    item.append(code);
  }
  item.append(callsElement(step, c));
  return item;
}

function whyKey(q) { return `${q.variable}|${q.frame}|${q.entity ?? ''}`; }

/** A line that asks a further question when clicked (a trigger's happening or a read's value), and its answer below. */
function questionElement(text, why, depth, leaf) {
  const item = document.createElement('div');
  item.className = 'why-read';
  const row = document.createElement('div');
  row.className = 'why-read-row';
  const open = why ? H.why.expanded.get(whyKey(why)) : null;
  const toggle = document.createElement('span');
  toggle.className = 'why-toggle';
  toggle.textContent = !why ? '·' : open ? '▾' : '▸';
  const span = document.createElement('span');
  span.textContent = text;
  row.append(toggle, span);
  if (why) {
    row.classList.add('expandable');
    row.title = `Why? (${label(why.variable, why.entity)} at frame ${why.frame})`;
    row.onclick = async () => {
      const key = whyKey(why);
      if (H.why.expanded.has(key)) { H.why.expanded.delete(key); renderWhy(); return; }
      toggle.textContent = '…';
      try {
        const { step } = await api('/api/why', { method: 'POST', body: JSON.stringify(why) });
        H.why.expanded.set(key, step);
      } catch (err) { showToast(err.message); }
      renderWhy();
    };
  } else {
    row.title = leaf;
  }
  item.append(row);
  if (open && depth < 40) item.append(stepElement(open, depth + 1));
  return item;
}

/** The questions a step leads to: its contributions' triggers and its reads. */
const stepQuestions = (step) => [...(step.contributions ?? []).map((c) => c.trigger.why), ...(step.reads ?? []).map((r) => r.why)].filter(Boolean);

/** The expanded chain in order from the question back to its causes: [{ step, opened: [question] }]. */
function expandedChain() {
  const chain = [];
  const walk = (step, depth) => {
    if (!step || depth > 40) return;
    const opened = stepQuestions(step).filter((q) => H.why.expanded.has(whyKey(q)));
    chain.push({ step, opened });
    for (const q of opened) walk(H.why.expanded.get(whyKey(q)), depth + 1);
  };
  walk(H.why?.root, 0);
  return chain;
}

function clearWhyPath() {
  for (const el of document.querySelectorAll('#markers .why-label')) el.remove();
  for (const item of S.scene.nodes.values()) item.g.classList.remove('why-on');
  for (const se of S.scene.edges.values()) edgeClass(se, false, 'why-path');
}

/** Show path: the whole expanded chain on the graph: each contribution's write and trigger, with frame numbers. */
function drawWhyPath() {
  clearWhyPath();
  if (!H.whyPath || !H.why?.root) return;
  for (const { step } of expandedChain()) {
    itemOf(step.variable)?.g.classList.add('why-on');
    for (const c of step.contributions ?? []) {
      itemOf(c.function)?.g.classList.add('why-on');
      const writeKey = `${c.function}|${step.variable}|write`;
      const se = S.scene.edges.get(writeKey);
      if (se) edgeClass(se, true, 'why-path');
      for (const v of c.trigger.variables) {
        const trigger = S.scene.edges.get(`${v}|${c.function}|trigger`) ?? S.scene.edges.get(`${v}|${c.function}|next`);
        if (trigger) edgeClass(trigger, true, 'why-path');
      }
      whyLabel(writeKey, step.variable, `f${step.frame}`);
    }
  }
}

function whyLabel(key, variable, text) {
  let point = null;
  const path = S.scene.edges.get(key)?.els.find((el) => el.getTotalLength);
  if (path) point = path.getPointAtLength(path.getTotalLength() / 2);
  else if (itemOf(variable)) { const item = itemOf(variable); point = { x: item.x, y: item.y - item.h / 2 - 8 }; }
  if (!point) return;
  const g = svgEl('g', { class: 'why-label', transform: `translate(${point.x.toFixed(1)},${point.y.toFixed(1)})` });
  const t = svgEl('text', { x: 0, y: 3, 'text-anchor': 'middle' });
  t.textContent = text;
  g.append(svgEl('rect', { x: -text.length * 3.3 - 4, y: -8, width: text.length * 6.6 + 8, height: 14, rx: 3 }), t);
  $('markers').append(g);
}

function initWhy() {
  $('why-path').onclick = () => {
    H.whyPath = !H.whyPath;
    $('why-path').classList.toggle('on', H.whyPath);
    if (H.whyPath) drawWhyPath(); else clearWhyPath();
  };
  $('why-ask').onclick = () => { if (S.selected && isVariable(S.selected)) askWhy(S.selected); else showToast('Select a variable first'); };
  renderWhy();
}

/** Called by app.js after every redraw of the graph: the overlays come back. */
function redrawHistoryOverlays() {
  if (H.whyPath) drawWhyPath();
  const inspected = S.selected && isVariable(S.selected);
  const button = $('why-ask');
  if (button) {
    button.hidden = !inspected;
    button.textContent = inspected ? `Why is ${S.selected} this value?` : 'Why?';
  }
}

function initHistory() {
  initTransport();
  initWhy();
  fetchHistory(true);
}

// ------------------------------------------------------------------ inside a reaction run: its helper calls

/**
 * "Inside": the helper calls a contribution's run made, from a replay of its frame with every call recorded. For a
 * question about one entity, only the calls that involve it (with what they called and what called them).
 */
function callsElement(step, c) {
  const box = document.createElement('details');
  box.className = 'why-calls';
  const summary = document.createElement('summary');
  summary.textContent = 'inside: the helper calls it made';
  summary.title = `Replays frame ${step.frame} with every helper call recorded`;
  box.append(summary);
  box.addEventListener('toggle', async () => {
    if (!box.open || box.dataset.loaded) return;
    box.dataset.loaded = '1';
    const invocation = c.kind === 'define' ? `define ${step.variable}` : `${c.function}#${c.invocation}`;
    const note = document.createElement('div');
    note.className = 'muted';
    note.textContent = `replaying frame ${step.frame}…`;
    box.append(note);
    try {
      const q = `invocation=${encodeURIComponent(invocation)}${step.entity != null ? `&entity=${step.entity}` : ''}`;
      const data = await api(`/api/frames/${step.frame}/calls?${q}`);
      note.textContent = data.total === 0 ? 'no helper calls'
        : `${data.total} call${data.total === 1 ? '' : 's'}${data.related ? ` involving #${data.entity}` : ''}${data.truncated ? ' (cut short)' : ''}`;
      const filter = document.createElement('input');
      filter.type = 'search';
      filter.placeholder = 'filter calls…';
      filter.className = 'calls-filter';
      const list = document.createElement('div');
      list.className = 'calls-list';
      const base = Math.min(...data.calls.map((x) => x.depth));
      const draw = () => {
        const f = filter.value.trim().toLowerCase();
        const rows = data.calls.filter((x) => !f || `${x.fn}(${x.args}) ${x.result ?? ''}`.toLowerCase().includes(f)).slice(0, 800);
        list.replaceChildren(...rows.map((x) => {
          const row = document.createElement('div');
          row.className = 'call-row mono';
          row.style.paddingLeft = `${(x.depth - base) * 12}px`;
          const fn = document.createElement('b');
          fn.textContent = x.fn;
          const res = x.result === '' ? '' : ` → ${x.result ?? '…'}`;
          row.append(fn, document.createTextNode(`(${x.args})${res}`));
          row.title = `${x.fn}(${x.args})${res}`;
          row.onclick = () => { const h = S.nodes.get(x.fn)?.fragment ?? x.fn; openFragment(h); };
          return row;
        }));
      };
      filter.addEventListener('input', draw);
      box.append(filter, list);
      draw();
    } catch (e) { note.textContent = e.message; }
  });
  return box;
}
