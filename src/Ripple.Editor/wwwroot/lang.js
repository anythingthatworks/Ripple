// Ripple editor — code intelligence (CODE_EDITING_SPEC). Monaco providers over /api/lang/: completion, signature
// help, hovers, live diagnostics with a graph-change preview, navigation, semantic colors, a per-function summary line,
// paused values, rename, code actions and formatting. Loaded before app.js; initCodeIntelligence runs once Monaco is up.
// Every request carries the open fragment's whole unsaved text; nothing here writes a file except the rename and
// code-action apply actions, which the server carries out and follows with one reload.
'use strict';

const LANG = {
  editor: null,
  timeoutMs: 2000,
  failures: 0,
  unavailable: false,
  ready: false,
  check: null,           // the latest check of the open buffer
  checkTimer: null,
  lensStats: '',
  lensChanged: null,     // monaco Emitter for the summary lines
  hintsChanged: null,    // monaco Emitter for paused values
  pausedValues: {},
  formatOnSave: (() => { try { return localStorage.getItem('ripple-format-on-save') === '1'; } catch { return false; } })(),
};

const TOKEN_TYPES = ['globalVariable', 'component', 'event', 'builtin', 'listener', 'helper', 'rippleType'];
const TOKEN_MODIFIERS = ['write', 'previous'];

// ------------------------------------------------------------------ requests

/** The fragment a model shows: the open one for the editor's model, otherwise a ripple:/Name.cs peek model. */
function fragmentOfModel(model) {
  if (LANG.editor && model === LANG.editor.getModel()) return S.open?.name ?? null;
  const match = /^\/?([A-Za-z_][A-Za-z0-9_]*)\.cs$/.exec(model.uri.path);
  return model.uri.scheme === 'ripple' && match ? match[1] : null;
}

/**
 * POST /api/lang/{route} with the model's whole text. Cancelled when Monaco cancels, given up after 2 s. A failure
 * makes that feature do nothing for this request; errors go to the console, and after three failures in a row the
 * save-status area says the tools are unavailable until one succeeds (C12).
 */
async function lang(route, model, position, extra = {}, token) {
  const fragment = fragmentOfModel(model);
  if (!fragment) return null;
  const version = model.getAlternativeVersionId();
  const controller = new AbortController();
  const timer = setTimeout(() => controller.abort(), LANG.timeoutMs);
  const cancel = token?.onCancellationRequested?.(() => controller.abort());
  try {
    const response = await fetch(`/api/lang/${route}`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      signal: controller.signal,
      body: JSON.stringify({
        fragment, text: model.getValue(), version,
        line: position?.lineNumber ?? 1, column: position?.column ?? 1, ...extra,
      }),
    });
    if (!response.ok) throw new Error(`${route}: HTTP ${response.status}`);
    const result = await response.json();
    langSucceeded();
    return result;
  } catch (err) {
    if (token?.isCancellationRequested) return null; // Monaco no longer wants it: not a failure
    console.warn('Ripple code tools:', err.message ?? err);
    if (++LANG.failures >= 3 && !LANG.unavailable) {
      LANG.unavailable = true;
      setSaveStatus('Code tools unavailable', 'err');
    }
    return null;
  } finally {
    clearTimeout(timer);
    cancel?.dispose?.();
  }
}

function langSucceeded() {
  LANG.failures = 0;
  if (LANG.unavailable) {
    LANG.unavailable = false;
    if ($('save-status').textContent === 'Code tools unavailable') setSaveStatus('', '');
  }
}

/** Shows "Code tools starting…" until the server's warm-up finishes. */
async function waitForWarmUp() {
  for (let i = 0; i < 120 && !LANG.ready; i++) {
    try {
      const status = await (await fetch('/api/lang/status', { method: 'POST' })).json();
      LANG.ready = status.ready;
    } catch { /* the server is restarting */ }
    if (!LANG.ready && !$('save-status').textContent) setSaveStatus('Code tools starting…', '');
    if (!LANG.ready) await new Promise((r) => setTimeout(r, 500));
  }
  if ($('save-status').textContent === 'Code tools starting…') setSaveStatus('', '');
}

const toRange = (r) => new monaco.Range(r.line, r.column, r.endLine, r.endColumn);
const fromRange = (r) => ({ line: r.startLineNumber, column: r.startColumn, endLine: r.endLineNumber, endColumn: r.endColumn });
const fragmentUri = (name) => monaco.Uri.parse(`ripple:/${name}.cs`);

/** A read-only model of another fragment, for peek views and cross-file results; made on demand from its text. */
async function fragmentModel(name) {
  if (S.open?.name === name) return LANG.editor.getModel();
  const uri = fragmentUri(name);
  const existing = monaco.editor.getModel(uri);
  try {
    const text = (await api(`/api/fragments/${encodeURIComponent(name)}`)).text;
    if (existing) { if (existing.getValue() !== text) existing.setValue(text); return existing; }
    return monaco.editor.createModel(text, 'csharp', uri);
  } catch {
    return existing;
  }
}

// ------------------------------------------------------------------ completion

const COMPLETION_KINDS = () => ({
  keyword: monaco.languages.CompletionItemKind.Keyword, snippet: monaco.languages.CompletionItemKind.Snippet,
  method: monaco.languages.CompletionItemKind.Method, property: monaco.languages.CompletionItemKind.Property,
  field: monaco.languages.CompletionItemKind.Field, constant: monaco.languages.CompletionItemKind.Constant,
  local: monaco.languages.CompletionItemKind.Variable, parameter: monaco.languages.CompletionItemKind.Variable,
  class: monaco.languages.CompletionItemKind.Class, struct: monaco.languages.CompletionItemKind.Struct,
  enum: monaco.languages.CompletionItemKind.Enum, enumMember: monaco.languages.CompletionItemKind.EnumMember,
  interface: monaco.languages.CompletionItemKind.Interface, delegate: monaco.languages.CompletionItemKind.Function,
  event: monaco.languages.CompletionItemKind.Event, namespace: monaco.languages.CompletionItemKind.Module,
  typeParameter: monaco.languages.CompletionItemKind.TypeParameter, text: monaco.languages.CompletionItemKind.Text,
});

// Program variables get their own icons, one per kind.
const RIPPLE_KINDS = () => ({
  global: monaco.languages.CompletionItemKind.Variable, component: monaco.languages.CompletionItemKind.Field,
  event: monaco.languages.CompletionItemKind.Event, builtin: monaco.languages.CompletionItemKind.Constant,
});

/** The live aggregate the editor already has from /api/live, e.g. "· 1240", "· 37 entities", "· 2/s". */
function liveSuffix(name, kind) {
  const value = S.values?.[name];
  if (kind === 'event') {
    const rate = typeof eventRate === 'function' ? eventRate(name) : 0;
    return rate ? ` · ${formatRate(rate)}/s` : '';
  }
  if (kind === 'component' && typeof value === 'number') return ` · ${value} entit${value === 1 ? 'y' : 'ies'}`;
  if (value === undefined || value === null) return '';
  const text = typeof value === 'string' ? value : JSON.stringify(value);
  return ` · ${text.length > 24 ? `${text.slice(0, 23)}…` : text}`;
}

/** In an empty fragment: one snippet per declaration kind, the Insert panel's templates with the fragment's name. */
function declarationTemplates(model, position) {
  const name = fragmentOfModel(model) ?? 'Name';
  const range = new monaco.Range(position.lineNumber, 1, position.lineNumber, position.column);
  return Object.entries(INSERT_KINDS).map(([kind, k], i) => ({
    label: `${k.label}: ${name}`,
    kind: monaco.languages.CompletionItemKind.Snippet,
    detail: k.hint,
    insertText: k.code(name, k.type, [], SNIPPET),
    insertTextRules: monaco.languages.CompletionItemInsertTextRule.InsertAsSnippet,
    sortText: String(i).padStart(4, '0'),
    filterText: `${k.label} ${kind}`,
    range,
  }));
}

function completionProvider() {
  const kinds = COMPLETION_KINDS();
  const rippleKinds = RIPPLE_KINDS();
  return {
    triggerCharacters: ['.', '(', '[', ','],
    async provideCompletionItems(model, position, context, token) {
      if (model.getValue().trim() === '') return { suggestions: declarationTemplates(model, position) };
      const result = await lang('completion', model, position, {}, token);
      if (!result) return { suggestions: [] };
      return {
        incomplete: result.isIncomplete,
        suggestions: result.items.map((item) => ({
          label: item.label,
          kind: (item.rippleKind && rippleKinds[item.rippleKind]) ?? kinds[item.kind] ?? kinds.text,
          detail: item.rippleKind ? item.detail + liveSuffix(item.label, item.rippleKind) : item.detail,
          sortText: item.sortText,
          filterText: item.filterText,
          insertText: item.insertText,
          insertTextRules: item.isSnippet ? monaco.languages.CompletionItemInsertTextRule.InsertAsSnippet : undefined,
          range: toRange(item.range),
          commitCharacters: item.commitCharacters,
          rippleId: item.id,
        })),
      };
    },
    async resolveCompletionItem(item, token) {
      if (!item.rippleId || item.documentation) return item;
      const result = await lang('completion/resolve', LANG.editor.getModel(), null, { id: item.rippleId }, token);
      if (result?.documentation) item.documentation = { value: result.documentation };
      return item;
    },
  };
}

// ------------------------------------------------------------------ signature help and hover

function signatureProvider() {
  return {
    signatureHelpTriggerCharacters: ['(', ','],
    signatureHelpRetriggerCharacters: [')'],
    async provideSignatureHelp(model, position, token) {
      const result = await lang('signature', model, position, {}, token);
      if (!result?.signatures?.length) return null;
      return {
        value: {
          signatures: result.signatures.map((s) => ({
            label: s.label,
            documentation: s.documentation ? { value: s.documentation } : undefined,
            parameters: s.parameters.map((p) => ({ label: p.label, documentation: p.documentation ? { value: p.documentation } : undefined })),
          })),
          activeSignature: result.activeSignature,
          activeParameter: result.activeParameter,
        },
        dispose() {},
      };
    },
  };
}

function hoverProvider() {
  return {
    async provideHover(model, position, token) {
      const result = await lang('hover', model, position, {}, token);
      if (!result?.contents?.length) return null;
      return {
        contents: result.contents.map((value) => ({ value, isTrusted: true })),
        range: result.range ? toRange(result.range) : undefined,
      };
    },
  };
}

// ------------------------------------------------------------------ diagnostics while typing and the graph preview

/** 400 ms after the last edit, checks the buffer: markers, "(unsaved)" diagnostics, the preview strip and ghost edges. */
function scheduleCheck() {
  clearTimeout(LANG.checkTimer);
  LANG.checkTimer = setTimeout(runCheck, 400);
}

async function runCheck() {
  const model = LANG.editor?.getModel();
  if (!model || !S.open) return;
  const version = model.getAlternativeVersionId();
  const result = await lang('check', model, null);
  if (!result || model.getAlternativeVersionId() !== version || result.version !== version) return; // stale
  LANG.check = { ...result, fragment: S.open.name };
  const unsaved = model.getValue() !== S.open.loaded;
  monaco.editor.setModelMarkers(model, 'ripple-live', unsaved ? result.diagnostics.map(markerOf) : []);
  if (unsaved) {
    // While the buffer differs from disk, its own markers replace the saved ones.
    monaco.editor.setModelMarkers(model, 'ripple', []);
  } else {
    applyMarkers();
  }
  renderUnsavedDiagnostics(unsaved ? result : null);
  renderPreviewStrip(unsaved ? result.graphDelta : null);
  S.proposed = unsaved && result.graphDelta ? result.graphDelta : null;
  drawProposedEdges();
  LANG.lensChanged?.fire();
  LANG.hintsChanged?.fire();
}

/** After a save the reload's diagnostics replace both sets, and the preview goes. */
function clearLiveCheck() {
  const model = LANG.editor?.getModel();
  if (model) monaco.editor.setModelMarkers(model, 'ripple-live', []);
  renderUnsavedDiagnostics(null);
  renderPreviewStrip(null);
  S.proposed = null;
  drawProposedEdges();
  scheduleCheck(); // refresh the summary lines and paused values for the saved text
}

function renderUnsavedDiagnostics(result) {
  const ul = $('unsaved-diagnostics');
  if (!ul) return;
  const entries = [];
  for (const d of result?.diagnostics ?? []) entries.push({ d, label: '(unsaved)' });
  for (const d of result?.otherDiagnostics ?? []) entries.push({ d, label: '(unsaved, elsewhere)' });
  ul.replaceChildren(...entries.map(({ d, label }) => {
    const li = document.createElement('li');
    li.className = d.severity;
    const where = d.fragment ? `${d.fragment}${d.line ? `:${d.line}` : ''} ` : '';
    li.textContent = `${d.severity === 'error' ? '✖' : '⚠'} ${d.code} ${where}${d.message} `;
    const tag = document.createElement('span');
    tag.className = 'unsaved-tag';
    tag.textContent = label;
    li.append(tag);
    // Diagnostics in other fragments are links, not markers.
    if (d.fragment && d.fragment !== S.open?.name) li.onclick = () => openFragment(d.fragment, d.line);
    else if (d.line) li.onclick = () => ed.reveal(d.line);
    return li;
  }));
  ul.hidden = entries.length === 0;
}

/** "If saved: + writes Lives (now 2 writers) · − reads Lives · becomes a sink", with each name a link (C7). */
function renderPreviewStrip(delta) {
  const strip = $('preview-strip');
  if (!strip) return;
  const empty = !delta || (delta.addedEdges.length === 0 && delta.removedEdges.length === 0 && !delta.kindChange
    && delta.newMultiWriters.length === 0 && delta.newCycles.length === 0 && delta.orderChanges === 0);
  strip.hidden = empty;
  if (empty) { strip.replaceChildren(); return; }
  const me = S.open?.name;
  const parts = [];
  const link = (name) => {
    const a = document.createElement('a');
    a.href = '#';
    a.textContent = name;
    a.onclick = (e) => { e.preventDefault(); select(name, { openCode: false }); };
    return a;
  };
  const writersAfter = (v) => {
    const now = S.edges.filter((e) => e.kind === 'write' && e.to === v).map((e) => e.from);
    const added = delta.addedEdges.filter((e) => e.kind === 'write' && e.to === v).map((e) => e.from);
    const removed = new Set(delta.removedEdges.filter((e) => e.kind === 'write' && e.to === v).map((e) => e.from));
    return new Set([...now.filter((w) => !removed.has(w)), ...added]).size;
  };
  const verb = { write: 'writes', read: 'reads', previousRead: 'reads last frame\'s' };
  for (const e of delta.addedEdges) {
    const mine = e.from === me || e.to === me;
    const subject = e.kind === 'write' ? e.to : e.from;
    const extra = e.kind === 'write' && writersAfter(e.to) > 1 ? ` (now ${writersAfter(e.to)} writers)` : '';
    parts.push(['+ ', `${mine ? '' : `${e.kind === 'write' ? e.from : e.to} `}${verb[e.kind]} `, link(subject), extra]);
  }
  for (const e of delta.removedEdges) {
    const mine = e.from === me || e.to === me;
    parts.push(['− ', `${mine ? '' : `${e.kind === 'write' ? e.from : e.to} `}${verb[e.kind]} `, link(e.kind === 'write' ? e.to : e.from)]);
  }
  if (delta.kindChange) parts.push([`becomes a ${delta.kindChange.to}`]);
  for (const v of delta.newMultiWriters.filter((v) => !delta.addedEdges.some((e) => e.kind === 'write' && e.to === v)))
    parts.push(['⚠ ', link(v), ' gets more than one writer']);
  for (const cycle of delta.newCycles) {
    const span = document.createElement('span');
    span.className = 'strip-cycle';
    span.append('cycle: ');
    cycle.forEach((name, i) => { if (i) span.append(' → '); span.append(link(name)); });
    span.append(' → ', link(cycle[0]));
    parts.push([span]);
  }
  if (delta.orderChanges) parts.push([`${delta.orderChanges} function${delta.orderChanges === 1 ? '' : 's'} change run order`]);
  strip.replaceChildren('If saved: ');
  parts.forEach((p, i) => { if (i) strip.append(' · '); strip.append(...p); });
}

/**
 * Ghost edges in the graph: added edges dotted in the write or read color, removed ones dimmed (C7). Only between
 * nodes already on screen; in the lines-only views an edge to a hidden variable or function is drawn through it.
 */
function drawProposedEdges() {
  const layer = $('edges');
  if (!layer) return;
  for (const el of layer.querySelectorAll('.proposed-ghost')) el.remove();
  for (const el of layer.querySelectorAll('.proposed-removed')) el.classList.remove('proposed-removed');
  const delta = S.proposed;
  if (!delta || !S.plan) return;

  const mode = S.plan.mode;
  const pairs = (e) => {
    if (mode === 'both') return [[e.from, e.to]];
    const isVar = (id) => S.nodes.get(id) && VARIABLE_KINDS.has(S.nodes.get(id).kind);
    const variable = isVar(e.from) ? e.from : e.to;
    const fn = variable === e.from ? e.to : e.from;
    if (mode === 'functions') {
      return e.kind === 'write'
        ? S.edges.filter((x) => x.from === variable && x.kind !== 'write').map((x) => [fn, x.to])
        : S.edges.filter((x) => x.to === variable && x.kind === 'write').map((x) => [x.from, fn]);
    }
    return e.kind === 'write'
      ? S.edges.filter((x) => x.to === fn && x.kind !== 'write' && x.kind !== 'call').map((x) => [x.from, variable])
      : S.edges.filter((x) => x.from === fn && x.kind === 'write').map((x) => [variable, x.to]);
  };
  const centre = (id) => {
    const item = itemOf(id);
    return item ? [item.x, item.y] : null;
  };
  for (const e of delta.addedEdges) {
    for (const [a, b] of pairs(e)) {
      const p = centre(a);
      const q = centre(b);
      if (!p || !q || a === b) continue;
      layer.append(svgEl('path', { class: `proposed-ghost ${e.kind === 'write' ? 'write' : 'read'}`, d: `M${p[0]},${p[1]} L${q[0]},${q[1]}` }));
    }
  }
  for (const e of delta.removedEdges) {
    const se = S.scene.edges.get(edgeKey(e));
    if (se) for (const el of se.els) el.classList.add('proposed-removed');
  }
}

// ------------------------------------------------------------------ navigation

function definitionProvider() {
  return {
    async provideDefinition(model, position, token) {
      const result = await lang('definition', model, position, {}, token);
      if (!result?.locations?.length) return null;
      const out = [];
      for (const loc of result.locations) {
        const target = await fragmentModel(loc.fragment);
        if (target) out.push({ uri: target.uri, range: toRange(loc.range) });
      }
      return out;
    },
  };
}

function referenceProvider() {
  return {
    async provideReferences(model, position, context, token) {
      const result = await lang('references', model, position, {}, token);
      if (!result) return [];
      const out = [];
      for (const r of result.references) {
        if (!context.includeDeclaration && r.access === 'declaration') continue;
        const target = await fragmentModel(r.fragment);
        if (target) out.push({ uri: target.uri, range: toRange(r.range) });
      }
      return out;
    },
  };
}

/** Shift+F12: program variables go to the References tab (grouped by function); everything else to the peek view. */
async function findReferences(editor) {
  const model = editor.getModel();
  const result = await lang('references', model, editor.getPosition());
  if (result?.variable) {
    selectVariable(result.variable);
    switchTab('references');
    return;
  }
  editor.trigger('ripple', 'editor.action.referenceSearch.trigger', null);
}

/** Opening another fragment's model (go to definition, a peek result) goes through openFragment, which keeps the unsaved-changes prompt. */
function editorOpener() {
  return {
    openCodeEditor(source, resource, selectionOrPosition) {
      const match = resource.scheme === 'ripple' && /^\/?([A-Za-z_][A-Za-z0-9_]*)\.cs$/.exec(resource.path);
      if (!match) return false;
      const line = selectionOrPosition?.startLineNumber ?? selectionOrPosition?.lineNumber;
      openFragment(match[1], line);
      return true;
    },
  };
}

/** Ctrl/Cmd+P: every declaration (variables, listeners, helpers, types), filtered as you type, with the graph search's ranking. */
function quickOpen() {
  const overlay = $('quick-open');
  const input = $('quick-open-input');
  const list = $('quick-open-list');
  let active = 0;
  const kindOf = new Map((S.graph?.fragments ?? []).map((f) => [f.name, f.kind]));
  // The graph search's matcher, over every fragment (types and helpers too, which are not graph search results).
  const results = () => rankByName(input.value, [...kindOf.keys()], { name: (n) => n, kind: (n) => kindOf.get(n), limit: 40 });
  const show = () => {
    const items = results();
    active = Math.min(active, Math.max(0, items.length - 1));
    list.replaceChildren(...items.map((name, i) => {
      const li = document.createElement('li');
      li.className = i === active ? 'active' : '';
      li.innerHTML = '';
      li.append(name);
      const kind = document.createElement('span');
      kind.className = 'kind';
      kind.textContent = KIND_LABEL[kindOf.get(name)] || kindOf.get(name) || '';
      li.append(kind);
      li.onmousedown = (e) => { e.preventDefault(); open(name); };
      return li;
    }));
    return items;
  };
  const close = () => { overlay.hidden = true; LANG.editor?.focus(); };
  const open = (name) => {
    close();
    openFragment(name);
    if (S.nodes.has(name)) select(name, { openCode: false });
  };
  input.value = '';
  overlay.hidden = false;
  input.focus();
  show();
  input.oninput = () => { active = 0; show(); };
  input.onkeydown = (e) => {
    const items = results();
    if (e.key === 'Escape') { e.preventDefault(); close(); }
    else if (e.key === 'ArrowDown') { e.preventDefault(); active = Math.min(items.length - 1, active + 1); show(); }
    else if (e.key === 'ArrowUp') { e.preventDefault(); active = Math.max(0, active - 1); show(); }
    else if (e.key === 'Enter' && items[active]) { e.preventDefault(); open(items[active]); }
  };
  overlay.onmousedown = (e) => { if (e.target === overlay) close(); };
}

/** Alt+G and the context menu: select the node of the name under the cursor in the graph. */
async function showInGraph(editor) {
  const word = editor.getModel().getWordAtPosition(editor.getPosition())?.word;
  let target = word && S.nodes.has(word) ? word : null;
  if (!target) {
    const result = await lang('definition', editor.getModel(), editor.getPosition());
    const fragment = result?.locations?.[0]?.fragment;
    if (fragment && S.nodes.has(fragment)) target = fragment;
  }
  if (!target) { showToast(word ? `${word} has no node in the graph` : 'Put the cursor on a name'); return; }
  // Helpers are not drawn in any view: show the function that calls this one instead.
  if (S.nodes.get(target).kind === 'helper') {
    const caller = S.edges.find((e) => e.kind === 'call' && e.to === target && LISTENER_KINDS.has(S.nodes.get(e.from)?.kind))?.from;
    if (!caller) { showToast(`${target} is a helper that no function calls`); return; }
    showToast(`${target} is a helper; showing ${caller}, which calls it`);
    target = caller;
  }
  select(target, { openCode: false });
}

// ------------------------------------------------------------------ semantic colors

function tokensProvider() {
  return {
    getLegend: () => ({ tokenTypes: TOKEN_TYPES, tokenModifiers: TOKEN_MODIFIERS }),
    async provideDocumentSemanticTokens(model, lastResultId, token) {
      const result = await lang('tokens', model, null, {}, token);
      return result ? { data: new Uint32Array(result.data) } : null;
    },
    releaseDocumentSemanticTokens() {},
  };
}

/** Editor themes whose semantic colors follow the graph: writes in the write color and bold, previous-reads muted and italic. */
function codeTheme(light) {
  const color = (name) => (css(name) || '#888888').replace('#', '');
  const base = light ? 'vs' : 'vs-dark';
  const name = light ? 'ripple-light' : 'ripple-dark';
  monaco.editor.defineTheme(name, {
    base, inherit: true,
    rules: [
      { token: 'globalVariable', foreground: color('--read') },
      { token: 'component', foreground: color('--read') },
      { token: 'event', foreground: color('--read'), fontStyle: 'underline' },
      { token: 'builtin', foreground: color('--muted') },
      { token: 'listener', foreground: color('--text') },
      { token: 'helper', foreground: color('--text') },
      { token: 'rippleType', foreground: color('--ok') },
      { token: 'globalVariable.write', foreground: color('--write'), fontStyle: 'bold' },
      { token: 'component.write', foreground: color('--write'), fontStyle: 'bold' },
      { token: 'event.write', foreground: color('--write'), fontStyle: 'bold underline' },
      { token: 'globalVariable.previous', foreground: color('--prev'), fontStyle: 'italic' },
      { token: 'component.previous', foreground: color('--prev'), fontStyle: 'italic' },
      { token: 'event.previous', foreground: color('--prev'), fontStyle: 'italic' },
    ],
    colors: {},
  });
  return name;
}

// ------------------------------------------------------------------ per-function summary line and paused values

function listenerStats(name) {
  const runs = (typeof rateOf === 'function' ? rateOf(name) : 0) || 0;
  const ms = typeof averageMs === 'function' ? averageMs(name) : null; // null when it has not run lately
  if (!runs && ms == null) return 'idle';
  return ms == null ? `${formatRate(runs)}/s` : `${formatRate(runs)}/s · ${ms < 0.01 ? ms.toFixed(3) : ms.toFixed(2)} ms`;
}

/** One line above each listener: reads … · writes … · rate · duration. Names open their References; the rate selects the listener's latest frame. */
function codeLensProvider(editor) {
  const openVariable = editor.addCommand(0, (accessor, name) => { selectVariable(name); switchTab('references'); }, '');
  // The rate: the latest frame in which this listener ran, in the timeline's frame view.
  const latestFrame = editor.addCommand(0, (accessor, name) => {
    const frame = S.activity.get(name)?.lastFrame ?? S.frame;
    select(name, { openCode: false });
    if (frame != null) selectFrame(frame);
  }, '');
  LANG.lensChanged = new monaco.Emitter();
  return {
    onDidChange: LANG.lensChanged.event,
    provideCodeLenses(model) {
      const check = LANG.check;
      if (model !== editor.getModel() || !check || check.fragment !== S.open?.name) return { lenses: [], dispose() {} };
      const lenses = [];
      for (const l of check.listeners) {
        const range = new monaco.Range(l.line, 1, l.line, 1);
        const add = (title, id, args) => lenses.push({ range, command: { id, title, arguments: args } });
        l.reads.forEach((v, i) => add(i === 0 ? `reads ${v}` : v, openVariable, [v]));
        if (l.reads.length === 0) add('reads nothing', '', []);
        l.writes.forEach((v, i) => add(i === 0 ? `writes ${v}` : v, openVariable, [v]));
        if (l.writes.length === 0) add('writes nothing (draws)', '', []);
        add(listenerStats(l.name), latestFrame, [l.name]);
      }
      return { lenses, dispose() {} };
    },
  };
}

/** Re-renders the summary lines when their numbers change, at most twice a second. */
function watchLensStats() {
  setInterval(() => {
    const check = LANG.check;
    if (!check) return;
    const stats = check.listeners.map((l) => listenerStats(l.name)).join('|');
    if (stats !== LANG.lensStats) {
      LANG.lensStats = stats;
      LANG.lensChanged?.fire();
    }
  }, 500);
}

/** While paused: " = 1240" after the first read of each global in the open fragment, from /api/values. */
function inlayHintsProvider(editor) {
  LANG.hintsChanged = new monaco.Emitter();
  return {
    onDidChangeInlayHints: LANG.hintsChanged.event,
    async provideInlayHints(model) {
      const check = LANG.check;
      if (!S.paused || model !== editor.getModel() || !check?.globalReads?.length) return { hints: [], dispose() {} };
      const names = [...new Set(check.globalReads.map((r) => r.variable))];
      let values = {};
      try { values = (await api(`/api/values?names=${names.map(encodeURIComponent).join(',')}`)).values; } catch { /* not running */ }
      const hints = check.globalReads.filter((r) => r.variable in values).map((r) => {
        const full = JSON.stringify(values[r.variable]);
        const shown = full.length > 24 ? `${full.slice(0, 23)}…` : full;
        return {
          position: { lineNumber: r.line, column: r.endColumn },
          label: ` = ${shown}`,
          tooltip: full.length > 24 ? full : undefined,
          paddingLeft: false,
        };
      });
      return { hints, dispose() {} };
    },
  };
}

// ------------------------------------------------------------------ rename

/** F2: Monaco's rename box; accepting applies the rename on the server (files, one reload, running state kept). */
function renameProvider(editor) {
  return {
    async resolveRenameLocation(model, position, token) {
      const result = await lang('rename/prepare', model, position, {}, token);
      if (!result) return { rejectReason: 'Rename is unavailable right now.', range: undefined, text: '' };
      if (result.error) return { rejectReason: result.error, range: undefined, text: '' };
      return { range: toRange(result.range), text: result.placeholder };
    },
    async provideRenameEdits(model, position, newName, token) {
      if (model !== editor.getModel()) return { rejectReason: 'Rename from the open fragment.', edits: [] };
      const result = await lang('rename', model, position, { newName, apply: true }, token);
      if (!result) return { rejectReason: 'Rename failed.', edits: [] };
      if (result.error) return { rejectReason: result.error, edits: [] };
      await afterServerChange(result);
      const moved = result.fileRenames?.length ? ` (${result.fileRenames.map((r) => `${r.from}.cs → ${r.to}.cs`).join(', ')})` : '';
      showToast(`Renamed to ${newName}${moved}`);
      return { edits: [] }; // the server already changed the files; the editor reloads the open one
    },
  };
}

/** After the server wrote files and reloaded: show the new text of the open fragment and the new graph. */
async function afterServerChange(result) {
  if (result.open) {
    S.open = { name: result.open.fragment, loaded: result.open.text };
    ed.setValue(result.open.text);
  }
  if (result.reload) {
    setSaveStatus(result.reload.success ? 'Saved · reloaded ✓' : 'Errors · the program keeps running the previous code', result.reload.success ? 'ok' : 'err');
    setDiagnostics(result.reload.diagnostics);
  }
  S.pendingFocus = S.open?.name;
  await loadGraph(S.open?.name);
  if (S.open) await openFragment(S.open.name);
  clearLiveCheck();
}

// ------------------------------------------------------------------ code actions

function codeActionProvider(editor) {
  const apply = editor.addCommand(0, (accessor, id, range) => applyCodeAction(editor, id, range), '');
  return {
    async provideCodeActions(model, range, context, token) {
      if (model !== editor.getModel()) return { actions: [], dispose() {} };
      const result = await lang('codeActions', model, null, { range: fromRange(range) }, token);
      const actions = (result?.actions ?? []).map((a) => ({
        title: a.title,
        kind: a.kind,
        isPreferred: a.isPreferred,
        diagnostics: context.markers.filter((m) => !a.diagnosticCode || String(m.code ?? m.message).startsWith(a.diagnosticCode) || m.message.startsWith(a.diagnosticCode)),
        command: { id: apply, title: a.title, arguments: [a.id, fromRange(range)] },
      }));
      return { actions, dispose() {} };
    },
  };
}

async function applyCodeAction(editor, id, range) {
  const model = editor.getModel();
  let argument;
  if (id === 'extract-helper') {
    argument = await askName('Name of the new helper', 'Helper');
    if (!argument) return;
  }
  const result = await lang('codeActions/apply', model, null, { id, range, argument });
  if (!result) return;
  if (result.error) { showToast(result.error); return; }
  if (result.command?.startsWith('rename:')) {
    const [, line, column] = result.command.split(':').map(Number);
    editor.setPosition({ lineNumber: line, column });
    editor.focus();
    editor.trigger('ripple', 'editor.action.rename', null);
    return;
  }
  if (result.reload) {
    await afterServerChange(result);
    return;
  }
  // Edits to the open fragment only: one undo step, not saved.
  editor.pushUndoStop();
  editor.executeEdits('ripple-fix', result.edits.map((e) => ({ range: toRange(e.range), text: e.text })));
  editor.pushUndoStop();
}

/** A small inline box over the editor asking for a name, validated like a rename by the server. */
function askName(label, placeholder) {
  return new Promise((resolve) => {
    const box = $('name-box');
    const input = $('name-box-input');
    $('name-box-label').textContent = label;
    input.value = '';
    input.placeholder = placeholder;
    box.hidden = false;
    input.focus();
    const finish = (value) => { box.hidden = true; input.onkeydown = null; LANG.editor?.focus(); resolve(value); };
    input.onkeydown = (e) => {
      if (e.key === 'Enter') { e.preventDefault(); finish(input.value.trim() || null); }
      else if (e.key === 'Escape') { e.preventDefault(); finish(null); }
    };
    input.onblur = () => { if (!box.hidden) finish(null); };
  });
}

// ------------------------------------------------------------------ formatting

function formattingProvider() {
  return {
    async provideDocumentFormattingEdits(model, options, token) {
      const result = await lang('format', model, null, {}, token);
      return (result?.edits ?? []).map((e) => ({ range: toRange(e.range), text: e.text }));
    },
  };
}

/** With format on save on, formats the buffer (as one undo step) before it is saved. */
async function formatBeforeSave() {
  if (!LANG.formatOnSave || !LANG.editor) return;
  const result = await lang('format', LANG.editor.getModel(), null);
  if (!result?.edits?.length) return;
  LANG.editor.pushUndoStop();
  LANG.editor.executeEdits('ripple-format', result.edits.map((e) => ({ range: toRange(e.range), text: e.text })));
  LANG.editor.pushUndoStop();
}

function initFormatOnSave() {
  const box = $('format-on-save');
  if (!box) return;
  box.checked = LANG.formatOnSave;
  box.onchange = () => {
    LANG.formatOnSave = box.checked;
    try { localStorage.setItem('ripple-format-on-save', box.checked ? '1' : '0'); } catch { /* storage unavailable */ }
  };
}

// ------------------------------------------------------------------ setup

function initCodeIntelligence(editor) {
  LANG.editor = editor;
  const id = 'csharp';
  monaco.languages.registerCompletionItemProvider(id, completionProvider());
  monaco.languages.registerSignatureHelpProvider(id, signatureProvider());
  monaco.languages.registerHoverProvider(id, hoverProvider());
  monaco.languages.registerDefinitionProvider(id, definitionProvider());
  monaco.languages.registerReferenceProvider(id, referenceProvider());
  monaco.languages.registerDocumentSemanticTokensProvider(id, tokensProvider());
  monaco.languages.registerCodeLensProvider(id, codeLensProvider(editor));
  monaco.languages.registerInlayHintsProvider(id, inlayHintsProvider(editor));
  monaco.languages.registerRenameProvider(id, renameProvider(editor));
  monaco.languages.registerCodeActionProvider(id, codeActionProvider(editor));
  monaco.languages.registerDocumentFormattingEditProvider(id, formattingProvider());
  monaco.editor.registerEditorOpener?.(editorOpener());
  monaco.editor.registerLinkOpener?.({
    open(uri) {
      // ripple:/why/Score asks the why chain (history.js) at the frame on screen.
      const why = uri.scheme === 'ripple' && /^\/why\/([A-Za-z_][A-Za-z0-9_]*)$/.exec(uri.path);
      if (why && typeof askWhy === 'function') { askWhy(why[1]); return true; }
      const match =uri.scheme === 'ripple' && /^\/?([A-Za-z_][A-Za-z0-9_]*)\.cs$/.exec(uri.path);
      if (!match) return false;
      if (S.nodes.has(match[1])) select(match[1], { openCode: false });
      else openFragment(match[1]);
      return true;
    },
  });

  editor.addAction({
    id: 'ripple.findReferences', label: 'Find References',
    keybindings: [monaco.KeyMod.Shift | monaco.KeyCode.F12],
    contextMenuGroupId: 'navigation', contextMenuOrder: 2,
    run: () => findReferences(editor),
  });
  editor.addAction({
    id: 'ripple.showInGraph', label: 'Show in Graph',
    keybindings: [monaco.KeyMod.Alt | monaco.KeyCode.KeyG],
    contextMenuGroupId: 'navigation', contextMenuOrder: 3,
    run: () => showInGraph(editor),
  });
  editor.addAction({
    id: 'ripple.quickOpen', label: 'Go to Declaration by Name…',
    keybindings: [monaco.KeyMod.CtrlCmd | monaco.KeyCode.KeyP],
    run: () => quickOpen(),
  });
  // Ctrl/Cmd+P also works outside the editor.
  window.addEventListener('keydown', (e) => {
    if ((e.ctrlKey || e.metaKey) && !e.shiftKey && !e.altKey && e.key.toLowerCase() === 'p' && !editor.hasTextFocus()) {
      e.preventDefault();
      quickOpen();
    }
  });

  editor.onDidChangeModelContent(scheduleCheck);
  editor.onDidChangeModel?.(scheduleCheck);
  watchLensStats();
  initFormatOnSave();
  waitForWarmUp();
  scheduleCheck();
}
