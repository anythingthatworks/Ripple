'use strict';

// ---- the variable code view (CODE_EDITING_SPEC C15): every fragment that declares, defines or writes a variable, stacked in
// the Code tab, each in its own editor on the fragment's real model. Lines that don't bear on the variable are folded
// away; the lines that write it are marked, and so are kept lines that also write something else. Editing a section and
// saving writes that fragment, wherever the code lives.

const SLICE = { variable: null, sections: [] };

const ROLE_LABEL = { declaration: 'declared here', definition: 'defines it', writes: 'writes it' };

function sliceDirtyNames() {
  return SLICE.sections.filter((s) => s.editor.getValue() !== s.loaded).map((s) => s.name);
}

/** Whether a fragment has unsaved edits in the code view (peeks must not overwrite them). */
function sliceHolds(name) {
  return SLICE.sections.some((s) => s.name === name && s.editor.getValue() !== s.loaded);
}

/**
 * Shows a variable's code in the Code tab. Returns false when it can't (no Monaco) or the user keeps unsaved edits.
 * `refresh` re-reads the slice for the variable already shown, keeping sections with unsaved edits as they are.
 */
async function openSlice(variable, { show = false, refresh = false } = {}) {
  if (!ed?.monaco) return false;
  if (!refresh) {
    if (S.open && ed.getValue() !== S.open.loaded && !confirm(`Discard unsaved changes to ${S.open.name}?`)) return false;
    const dirty = sliceDirtyNames();
    if (dirty.length && SLICE.variable !== variable && !confirm(`Discard unsaved changes to ${dirty.join(', ')}?`)) return false;
  }
  let data;
  try {
    data = await api(`/api/slice/${encodeURIComponent(variable)}`);
  } catch {
    return false;
  }
  const texts = await Promise.all(data.sections.map((s) =>
    api(`/api/fragments/${encodeURIComponent(s.fragment)}`).then((r) => r.text, () => null)));

  const keepDirty = new Map(refresh ? SLICE.sections.filter((s) => s.editor.getValue() !== s.loaded).map((s) => [s.name, s]) : []);
  const scroll = refresh ? $('slice').scrollTop : 0;
  disposeSlice({ keepModels: [...keepDirty.keys()] });
  S.open = null;
  SLICE.variable = variable;

  const host = $('slice');
  host.replaceChildren();
  if (!data.sections.length) {
    const empty = document.createElement('div');
    empty.className = 'muted slice-empty';
    empty.textContent = `Nothing declares or writes ${variable}.`;
    host.append(empty);
  }
  data.sections.forEach((section, i) => {
    if (texts[i] == null) return;
    SLICE.sections.push(buildSection(host, section, texts[i], keepDirty.get(section.fragment)));
  });
  host.scrollTop = scroll;

  $('slice').hidden = false;
  document.querySelector('#tab-code .editor-wrap').hidden = true;
  const title = $('fragment-title');
  title.className = '';
  title.textContent = variable;
  const k = document.createElement('span');
  k.className = 'kind';
  const writers = new Set(data.sections.filter((s) => s.role === 'writes').map((s) => s.fragment)).size;
  k.textContent = `${writers} fragment${writers === 1 ? '' : 's'} write it`;
  title.append(k);
  $('save').disabled = false;
  $('delete').disabled = true;
  if (!refresh) setSaveStatus('', '');
  const fragments = new Set(SLICE.sections.map((s) => s.name));
  for (const item of S.scene.nodes.values()) item.g.classList.toggle('open', fragments.has(S.nodes.get(item.id)?.fragment));
  applySliceMarkers();
  if (show) switchTab('code');
  return true;
}

function buildSection(host, section, text, kept) {
  const name = section.fragment;
  const el = document.createElement('section');
  el.className = `slice-section role-${section.role}`;
  const head = document.createElement('div');
  head.className = 'slice-head';
  const link = document.createElement('a');
  link.href = '#';
  link.className = 'slice-name';
  link.textContent = name;
  link.title = 'Open the whole fragment';
  link.onclick = (e) => { e.preventDefault(); openFragment(name); };
  const fragmentKind = S.graph.fragments.find((f) => f.name === name)?.kind ?? '';
  const kind = document.createElement('span');
  kind.className = 'kind';
  kind.textContent = KIND_LABEL[fragmentKind] || fragmentKind;
  const role = document.createElement('span');
  role.className = 'slice-role';
  role.textContent = ROLE_LABEL[section.role] ?? section.role;
  head.append(link, kind, role);
  for (const owner of section.owners) {
    const node = S.nodes.get(owner);
    if (!node || node.fragment === name) { if (node?.label) head.append(muted(node.label)); continue; }
    head.append(muted(`via ${owner}`)); // a helper's lines, run by this reaction
  }
  if (section.shared.length) {
    const shared = document.createElement('span');
    shared.className = 'slice-shared-count';
    shared.textContent = `${section.shared.length} shared line${section.shared.length === 1 ? '' : 's'}`;
    shared.title = 'Lines here also write other variables: editing them changes those too';
    head.append(shared);
  }
  const status = document.createElement('span');
  status.className = 'slice-status';
  const spacer = document.createElement('span');
  spacer.className = 'spacer';
  const all = document.createElement('button');
  all.textContent = 'Show all';
  all.title = 'Unfold the lines that don\'t touch this variable';
  head.append(status, spacer, all);
  const box = document.createElement('div');
  box.className = 'slice-editor';
  el.append(head, box);
  host.append(el);

  const uri = fragmentUri(name);
  const model = monaco.editor.getModel(uri) ?? monaco.editor.createModel(text, 'csharp', uri);
  if (!kept && model.getValue() !== text) model.setValue(text);
  const editor = monaco.editor.create(box, {
    model, automaticLayout: true, minimap: { enabled: false }, fontSize: 12, tabSize: 4,
    scrollBeyondLastLine: false, 'semanticHighlighting.enabled': true, folding: false,
    scrollbar: { vertical: 'hidden', alwaysConsumeMouseWheel: false, handleMouseWheel: false },
    overviewRulerLanes: 0, renderLineHighlightOnlyWhenFocus: true,
  });
  const s = { name, section, editor, loaded: kept ? kept.loaded : text, status, folded: true, decorations: null };
  const fit = () => { box.style.height = `${Math.max(editor.getContentHeight(), 19)}px`; };
  editor.onDidContentSizeChange(fit);
  editor.onDidChangeModelContent(() => updateSliceDirty(s));
  editor.addCommand(monaco.KeyMod.CtrlCmd | monaco.KeyCode.KeyS, save);
  all.onclick = () => {
    s.folded = !s.folded;
    all.textContent = s.folded ? 'Show all' : 'Fold';
    applyFolds(s);
  };
  applyFolds(s);
  fit();
  updateSliceDirty(s);
  return s;
}

function muted(text) {
  const span = document.createElement('span');
  span.className = 'muted';
  span.textContent = text;
  return span;
}

/** Hides the lines outside the kept ranges, marks the writes and the shared lines, and notes how much is hidden. */
function applyFolds(s) {
  const model = s.editor.getModel();
  const count = model.getLineCount();
  const keep = s.section.keep.map(([a, b]) => [Math.max(1, a), Math.min(count, b)]).filter(([a, b]) => a <= b);
  const hidden = [];
  let next = 1;
  for (const [a, b] of keep) {
    if (a > next) hidden.push([next, a - 1]);
    next = b + 1;
  }
  if (next <= count) hidden.push([next, count]);
  // Blank trailing lines aren't worth a note.
  const shown = s.folded ? hidden.filter(([a, b]) => model.getValueInRange(new monaco.Range(a, 1, b, model.getLineMaxColumn(b))).trim() !== '') : [];
  s.editor.setHiddenAreas(s.folded ? hidden.map(([a, b]) => new monaco.Range(a, 1, b, 1)) : []);

  const decorations = [];
  for (const [a, b] of shown) {
    const n = b - a + 1;
    const at = a > 1 ? a - 1 : b + 1;
    if (at > count) continue;
    decorations.push({
      range: new monaco.Range(at, 1, at, model.getLineMaxColumn(at)),
      options: { after: { content: `   ⋯ ${n} line${n === 1 ? '' : 's'} folded`, inlineClassName: 'slice-fold-note' } },
    });
  }
  for (const w of s.section.writes) {
    if (w.line > count) continue;
    decorations.push({
      range: new monaco.Range(w.line, 1, w.line, 1),
      options: { isWholeLine: true, className: 'slice-write-line', linesDecorationsClassName: 'slice-write-gutter',
        hoverMessage: { value: `Writes **${SLICE.variable}**${w.mark ? ` (${w.mark})` : ''}` } },
    });
  }
  for (const sh of s.section.shared) {
    if (sh.line > count) continue;
    decorations.push({
      range: new monaco.Range(sh.line, 1, sh.line, model.getLineMaxColumn(sh.line)),
      options: { linesDecorationsClassName: 'slice-shared-gutter',
        after: { content: `   ⇢ also writes ${sh.variables.join(', ')}`, inlineClassName: 'slice-shared-note' },
        hoverMessage: { value: `Also writes ${sh.variables.join(', ')}: editing this line changes them too` } },
    });
  }
  if (s.decorations) s.decorations.set(decorations);
  else s.decorations = s.editor.createDecorationsCollection(decorations);
}

function updateSliceDirty(s) {
  const dirty = s.editor.getValue() !== s.loaded;
  s.status.textContent = dirty ? '● modified' : '';
  const any = sliceDirtyNames().length;
  if (any) setSaveStatus(`● modified (${any})`, '');
  else if ($('save-status').textContent.startsWith('● modified')) setSaveStatus('', '');
}

function applySliceMarkers() {
  for (const s of SLICE.sections)
    monaco.editor.setModelMarkers(s.editor.getModel(), 'ripple', S.diagnostics.filter((d) => d.fragment === s.name).map(markerOf));
}

function disposeSlice({ keepModels = [] } = {}) {
  for (const s of SLICE.sections) {
    const model = s.editor.getModel();
    s.editor.dispose();
    // Models stay for peeks, except the ones nothing else should see stale.
    if (!keepModels.includes(s.name)) monaco.editor.setModelMarkers(model, 'ripple', []);
  }
  SLICE.sections = [];
}

/** Back to the single-fragment editor. Returns false if the user keeps unsaved edits. */
function closeSlice({ ask = true } = {}) {
  if (!SLICE.variable) return true;
  const dirty = sliceDirtyNames();
  if (ask && dirty.length && !confirm(`Discard unsaved changes to ${dirty.join(', ')}?`)) return false;
  for (const s of SLICE.sections) if (s.editor.getValue() !== s.loaded) s.editor.getModel().setValue(s.loaded);
  disposeSlice();
  SLICE.variable = null;
  $('slice').hidden = true;
  $('slice').replaceChildren();
  document.querySelector('#tab-code .editor-wrap').hidden = false;
  return true;
}

/** Saves every section with edits, each to its own fragment, then rereads the slice. */
async function saveSlice() {
  const dirty = SLICE.sections.filter((s) => s.editor.getValue() !== s.loaded);
  if (!dirty.length) return;
  const variable = SLICE.variable;
  setSaveStatus('Saving…', '');
  S.pendingFocus = variable;
  let ok = true;
  let last = null;
  try {
    for (const s of dirty) {
      const text = s.editor.getValue();
      last = await api(`/api/fragments/${encodeURIComponent(s.name)}`, { method: 'PUT', body: JSON.stringify({ text }) });
      s.loaded = text;
      ok &&= last.success;
    }
    const names = dirty.map((s) => s.name).join(', ');
    setSaveStatus(ok ? `Saved ${names} · reloaded ✓` : 'Errors · the program keeps running the previous code', ok ? 'ok' : 'err');
    if (last) setDiagnostics(last.diagnostics);
    await loadGraph(variable);
    if (SLICE.variable === variable) await openSlice(variable, { refresh: true });
  } catch (err) {
    setSaveStatus(`Save failed: ${err.message}`, 'err');
  }
}
