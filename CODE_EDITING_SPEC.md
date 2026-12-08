# Ripple Editor — Code Intelligence

This spec adds IDE-grade code editing to the browser editor: autocomplete, hovers, signature help, diagnostics
while typing, navigation, rename, quick fixes and formatting. It also adds features that only make sense in Ripple,
such as completion that knows the language rules, hovers that show live values, and a preview of how an unsaved
edit will change the graph. It extends `SPEC.md` section 7 and `EDITOR_SPEC.md`, and supersedes them where they
conflict.

Record any deviation in `DECISIONS.md` and track progress in `PROGRESS.md`, as before. Each milestone ends with a
passing `dotnet build` and `dotnet test`.

---

## Ground rules

1. **No build step.** The page stays a static HTML/JS page with Monaco loaded from the CDN. Every feature is wired
   through Monaco's own provider API (`monaco.languages.register*Provider`). Do not add `monaco-languageclient`, a
   bundler, or any other front-end dependency.
2. **Roslyn does the C# work; Ripple adds the rules.** Use Roslyn's public IDE services wherever one exists. Write
   Ripple-specific logic only where Roslyn has nothing, or where the language rules change the answer.
3. **The language service knows nothing about HTTP.** It lives in its own project with a plain C# API. The editor
   server is a thin JSON adapter over it, so the same service can later sit behind an LSP server without changes.
4. **Typing never touches the program.** No language request writes a file, reloads, or changes `ProgramHost.Version`.
   Only the existing save, create and delete paths and the rename and quick-fix *apply* actions (C9, C10) write to
   disk, and each of those ends with exactly one reload.
5. **Calm by default.** Matching EDITOR_SPEC B2: no popups the user did not ask for besides standard completion and
   signature help, no flashing markers, and diagnostics appear only after a typing pause.

---

## C1. Goals

While editing a fragment, you should be able to:

- complete any name in scope, including program variables, helpers, types and built-ins, without being offered
  things the language rules would reject;
- see a function's parameters as you call it, and hover any name to see its type, its documentation and, for program
  declarations, its live state and where it is read and written;
- see errors and rule violations as you type, before saving, together with what the edit would do to the graph;
- jump to any declaration, find every use, and rename across the program without losing running state;
- fix common rule violations with one action.

---

## C2. Architecture

### New project: `src/Ripple.Language`

- References `Ripple.Core`, plus `Microsoft.CodeAnalysis.CSharp.Features` and `Microsoft.CodeAnalysis.CSharp.Workspaces`
  at **the same version as `Microsoft.CodeAnalysis.CSharp`** (currently 5.9.0). `Ripple.Editor` references it.
- Main type: `LanguageService`. It is created from a `ProgramHost` and calls `Rebuild` on every `ProgramHost.Reloaded`.

### Workspace

- One `AdhocWorkspace` built with `MefHostServices.Create(MefHostServices.DefaultAssemblies)`. It contains one project
  with the same parse options, compilation options and references as the analyzer (`RoslynSetup`).
- Documents: the prelude (`RoslynSetup.Prelude`), plus one document per fragment whose text is
  `Analyzer.WrapperPrefix + fragment text + Analyzer.WrapperSuffix`, exactly as the analyzer builds it. The
  completion list, hovers and errors then match what the analyzer and compiler see, and `ProgramBase` members
  (`DeltaTime`, `Spawn`, `Emit`, `Previous`, ...) are in scope automatically.
- **Position mapping.** Requests and responses use 1-based line and column within the fragment, like
  `RippleDiagnostic`. Fragment offset `o` maps to document offset `WrapperPrefix.Length + o`. Results that point into
  the prelude or the wrapper lines are dropped. Fragments may use CRLF line endings (the analyzer does not normalize
  them), so map using Roslyn's `SourceText.Lines` rather than counting `\n` by hand, and test it.

### Requests are stateless

- Every request carries the open fragment's **full unsaved text**. Fragments are small, so this is simpler and safer
  than a sync protocol. The service applies the text to an immutable snapshot of the current solution with
  `Solution.WithDocumentText` and answers from that snapshot. Nothing is stored between requests, so there is no
  server-side buffer state to drift.
- Only one fragment is open at a time, so the open fragment is the only one whose text can differ from disk.
- Every request also carries the client's `version` (Monaco's `getAlternativeVersionId()`), and the response echoes
  it, so the client can discard stale responses. Responses also include `programVersion` (`ProgramHost.Version`).

### Concurrency and cost

- `Rebuild` builds the new solution off to the side and swaps one reference. Requests read whichever solution
  reference is current when they start, so reloads never block or corrupt a request.
- Every endpoint accepts cancellation: the client aborts the HTTP request when Monaco cancels, and the server
  passes `RequestAborted` through to Roslyn.
- Warm up in the background at startup (a throwaway completion and a hover on the first fragment), so the first real
  request is not slow. The page shows "Code tools starting…" in the save-status area until warm-up finishes.
- **Budgets** on the warm demo, measured in a test (C-tests below) and recorded in `DECISIONS.md`:

  | Request | p95 |
  |---|---|
  | completion | 150 ms |
  | hover, signature help | 100 ms |
  | check (C6, full Ripple analysis of the buffer) | 300 ms |

- Record the editor's size growth from the Features package in `DECISIONS.md`.

### Shared rule tables

The completion filters in C4 must agree with the analyzer. Move the analyzer's rule data into public helpers in
`Ripple.Core`, for example `ApiRules.IsDisallowed(ISymbol)` (RP015), `TypeRules.IsImmutable(ITypeSymbol)` (RP008) and
the set of constructs RP006 rejects. The analyzer and the language service then call the same code. Do not copy
the lists.

---

## C3. API

All routes are `POST` under `/api/lang/`, with JSON in and out. The common request fields are
`{ fragment, text, version, line, column }`. Fragment names are validated with the existing `FragmentName` regex;
a bad name gets 400 and an unknown fragment gets 404, matching `/api/fragments`. Ranges are
`{ line, column, endLine, endColumn }`, 1-based, with an exclusive end column.

| Route | Monaco provider | Returns |
|---|---|---|
| `completion` | `registerCompletionItemProvider` | `{ items: [{ id, label, kind, rippleKind?, detail, sortText, filterText, insertText, isSnippet, range, commitCharacters }], isIncomplete }` |
| `completion/resolve` | `resolveCompletionItem` | `{ documentation }` (markdown) for one item `id` |
| `signature` | `registerSignatureHelpProvider` (trigger `(` `,`; retrigger `)`) | `{ signatures: [{ label, documentation, parameters: [{ label, documentation }] }], activeSignature, activeParameter }` |
| `hover` | `registerHoverProvider` | `{ contents: [markdown], range }` |
| `check` | markers plus the preview strip (C6, C7) | `{ diagnostics, graphDelta }` |
| `definition` | `registerDefinitionProvider` and the editor opener (C8) | `[{ fragment, range }]` |
| `references` | `registerReferenceProvider` | `[{ fragment, range, text, access }]` |
| `tokens` | `registerDocumentSemanticTokensProvider` | Monaco's encoded semantic-token array plus the legend (C8) |
| `rename/prepare` | `resolveRenameLocation` | `{ range, placeholder }` or `{ error }` |
| `rename` | `provideRenameEdits` | `{ edits: [{ fragment, range, text }], fileRenames: [{ from, to }] }` preview; `apply: true` writes it (C9) |
| `codeActions` | `registerCodeActionProvider` | `[{ id, title, kind, diagnosticCode?, isPreferred }]` for a range |
| `codeActions/apply` | the code action's command | `{ edits, fileOps, reload }` (C10) |
| `format` | `registerDocumentFormattingEditProvider` | `{ edits }` |

`completion` keeps the full Roslyn item list for the latest request in a small server cache (the latest request only),
so that `resolve` can look items up by `id`.

---

## C4. Completion

**Engine.** Use Roslyn's `CompletionService.GetCompletionsAsync` and filter its items by the text already typed
before the cursor. Cap the list at 200 items. Compute each item's exact insertion with `GetChangeAsync`. If that blows
the 150 ms budget, fall back to the item span plus `DisplayText + DisplayTextSuffix` for providers that need no
special change, and record which ones in `DECISIONS.md`. Documentation comes lazily from `GetDescriptionAsync`
in `resolve`.

**Ripple rules.** These filters run after Roslyn's. An item that is *removed* never appears. An item that is
*demoted* gets the lowest sort order and a one-line note in `detail` naming the rule.

| Context | Rule |
|---|---|
| Anywhere | Program variables get `rippleKind` (`global`, `component`, `event`, `builtin`) and their own icon. `detail` shows the type, e.g. `global int` or `component Vector2`. The client appends the live aggregate it already has from `/api/live`, e.g. `· 1240` or `· 37 entities` or `· 2/s`. |
| Anywhere | APIs that RP015 rejects are removed. |
| Anywhere | Keywords for constructs that RP006 rejects are removed. |
| Anywhere | Listeners are removed as call targets (RP020). Helpers are offered normally. |
| Inside a helper | Globals, components, events and state-changing built-ins (`Spawn`, `Destroy`, `Emit`) are removed (RP011). |
| Type position of a variable, component or event declaration | Mutable types are demoted with the note "not allowed for state (RP008)", and the immutable equivalent is promoted (`ImmutableList<T>` for `List<T>`, etc.). |
| In a listener that writes a variable | Drawing calls are demoted with the note "only in functions that write nothing (RP013)". |
| `Previous(` argument | Only program variables are offered. |
| Parameter list of a per-entity listener | Components are offered as snippets in two forms, `in T Name` and `ref T Name`. A leading `Entity e` is offered first when the list is empty. |

**Ordering.** The program's own declarations come first, then `ProgramBase` built-ins, then everything else. Roslyn's
match quality decides the order within each group.

**Declaration templates.** In an empty fragment, at top level, completion offers one snippet per declaration kind,
using the Insert panel's templates (D46). Move those templates into one table in `app.js` that both the panel and
completion use. Placeholders are Monaco snippet tab stops, with the fragment's name prefilled as the declaration
name.

---

## C5. Signature help and hover

**Signature help.** Roslyn's signature-help service is internal, so implement it with the `SemanticModel`. Find the
innermost argument list containing the cursor, get the candidate methods from `GetSymbolInfo`/`GetMemberGroup`,
work out the active parameter from the argument index (named arguments match by name), and take the documentation
from the XML doc comments. This must cover helpers, built-ins, BCL methods, constructors and record constructors.

**Built-in documentation.** Turn on `GenerateDocumentationFile` in `Ripple.Builtins`, and give its
`MetadataReference` a `XmlDocumentationProvider` in `RoslynSetup`. The `///` comments that already exist on built-ins
then show up in hovers, completion and signature help.

**Hover.** Start with Roslyn's `QuickInfoService` (type, signature, documentation), then add a Ripple section for
program declarations:

| Hover target | Ripple section |
|---|---|
| Global | Current value (from `Runtime.VariableJson`), changes per second, writers and readers as links (C8), and a multi-writer warning if it has one. |
| Component | Entity count, value type, writers and readers. |
| Event | Emits per second, payload type, emitters and listeners. |
| Listener | Global or per-entity, sink or not; position in execution order ("runs 12th of 31"); reads and writes; runs per second and average duration from the trace buffer; entities processed last frame (per-entity). |
| Helper | Its callers. |
| `Previous(X)` | X's previous-frame value next to its current one. |

Live numbers are taken when the request is served. While the program is paused they are the paused frame's values,
and the hover says "paused at frame N".

---

## C6. Diagnostics while typing

- 400 ms after the last edit, the client calls `check` with the buffer. The server runs `Analyzer.Analyze` on a
  `ProgramSource.FromFragments` built from the on-disk fragments with the open one replaced by the buffer. It returns
  every Roslyn and Ripple diagnostic for the open fragment, plus any *new* diagnostics the edit causes in other
  fragments (for example a cycle, or a multi-writer warning on another fragment's variable).
- Cache the analysis by a hash of the buffer, so `check`, `tokens` and `codeActions` on the same text analyze only
  once.
- **Real spans.** Add optional `EndLine` and `EndColumn` to `RippleDiagnostic`, filled from the Roslyn location
  wherever there is one. Markers use them instead of today's "to column 1000" placeholder.
- Markers from `check` use owner `ripple-live`, and saved-state markers keep owner `ripple`. The diagnostics list under
  the editor labels unsaved-buffer entries "(unsaved)". After a save, the reload's diagnostics replace both sets.
- Diagnostics in other fragments appear in the list as links (C8), not as markers.

---

## C7. Graph-change preview

`check` also returns `graphDelta`: the current graph compared with the graph built from the buffer, limited to what
the edit changes.

```json
{
  "addedEdges":   [{ "from": "ScoreOnHit", "to": "Lives", "kind": "write" }],
  "removedEdges": [{ "from": "Lives", "to": "ScoreOnHit", "kind": "read" }],
  "kindChange":   { "from": "listener", "to": "sink" },
  "newMultiWriters": ["Lives"],
  "newCycles": [["ScoreOnHit", "Lives", "LoseLife", "Score"]],
  "orderChanges": 3
}
```

- **Strip.** When `graphDelta` is not empty, a one-line strip above the editor summarizes it, e.g.
  "If saved: + writes Lives (now 2 writers) · − reads Lives · becomes a sink". Each name is a link. A cycle is shown
  in the error color with its path. The strip is empty when the buffer matches what's on disk.
- **Ghost edges in the graph.** Added edges are drawn dotted in the write or read color, and removed edges are dimmed.
  This reuses the reload glow and ghost styles in their dotted "proposed" form. Ghosts disappear on save or revert.
  Only edges between nodes already on screen are drawn. The rest count toward the strip only.

---

## C8. Navigation and semantic colors

- **Go to definition** (F12, Ctrl/Cmd-click). For program declarations, open that fragment at the declaration through
  the existing `openFragment`, which keeps the unsaved-changes prompt. Register `monaco.editor.registerEditorOpener`
  so Monaco's cross-file navigation goes through `openFragment` instead of trying to open a model of its own. For
  locals and parameters, go to the declaration in the open fragment. BCL and built-in symbols are not navigable.
- **Find references** (Shift+F12). For program variables, switch to the References tab (EDITOR_SPEC B8), which
  already groups the lines by function. For everything else (helpers, types, record members, locals), use Roslyn's
  `SymbolFinder.FindReferencesAsync` and show the results in Monaco's peek view, using read-only models with URIs of
  the form `ripple:/Name.cs`, made on demand from the reference text.
- **Go to declaration by name** (Ctrl/Cmd+P). A quick-open list of every declaration (variables, listeners, helpers,
  types), filtered as you type. It reuses the graph search's matcher. Opening an entry opens its fragment and selects
  its node in the graph.
- **Show in graph** (context menu, Alt+G). Selects the node of the symbol under the cursor in the graph.
- **Semantic colors.** `tokens` classifies identifiers using Roslyn's `Classifier` plus the analysis's `EdgeSite`
  locations. Token types: `globalVariable`, `component`, `event`, `builtin`, `listener`, `helper`, `rippleType`.
  Modifiers: `write`, `previous`. Turn on `'semanticHighlighting.enabled': true` and add theme rules: writes use the
  graph's write color, reads use its read color, and previous-reads use the muted previous style. Every token also
  has a second cue besides color (EDITOR_SPEC B2.5): writes are bold and previous-reads are italic.

### Per-function summary line

`registerCodeLensProvider` puts one line above each listener's signature, e.g.
`reads Velocity, DeltaTime · writes Position · 60/s · 0.02 ms`. Reads and writes come from the latest `check` (so they
follow the buffer). Rate and duration come from `/api/live`. Clicking a name opens that variable's References.
Clicking the rate selects the listener's latest frame in the timeline. The client only re-renders the line when the
numbers change, at most twice a second.

### Live values while paused

While paused, `registerInlayHintsProvider` shows the current value after the first read of each global in the open
fragment (` = 1240`), taken from `/api/values`. Values longer than 24 characters are truncated with an ellipsis, and
the full value is in the hover. Nothing is shown while running.

---

## C9. Rename

- Works on program variables, listeners, helpers, types, enum members, record members, locals and parameters.
  `rename/prepare` refuses built-ins, BCL symbols, and anything outside the program, with a reason.
- Uses Roslyn's `Renamer.RenameSymbolAsync` on a solution that includes the buffer. Edits are mapped back to fragment
  ranges. Edits that land in the prelude or wrapper are a bug and make the rename fail.
- **Files.** A top-level declaration's file is renamed with it, since RP003 requires the names to match.
- **Validation.** The new name must be a C# identifier, must not be reserved (RP017), and must not collide with an
  existing declaration or fragment (RP021). Errors come back from `rename` without changing anything.
- **Preview, then apply.** Monaco's rename UI shows the edits. Accepting calls `rename` with `apply: true`. The server
  then writes the buffer and every changed fragment, renames files, and calls one reload. Write each file to a
  temporary name first and move it into place, so a crash cannot leave a half-renamed program on disk. The client
  then reloads the open fragment from the response.
- **Running state survives renames.** Hot reload matches state by name today, so a renamed global would be
  reinitialized. Add `ProgramHost.Reload(IReadOnlyDictionary<string, string> renames)`, which moves the old name's
  value, table or event queue (and any `Previous` snapshot) to the new name before the swap. Renaming `Score` while
  the game runs keeps the score.

---

## C10. Quick fixes and refactorings

Code actions show up through Monaco's light bulb and Ctrl/Cmd+. on the diagnostic's range. Each fix is produced by a
small class in `Ripple.Language`, so each one can be tested on its own.

| Diagnostic | Fix |
|---|---|
| RP014 cycle | **Read *X* from the previous frame**: wrap the read that closes the cycle in `Previous(X)`. Use the variable and listener the cycle message already suggests (`Graph.cs`), located through the matching `EdgeSite`. For a per-entity listener reading through an `in` parameter, add `[Previous]` to the parameter instead. Preferred fix. |
| RP008 mutable type | **Use *ImmutableList<T>*** (or `ImmutableArray`, `ImmutableDictionary`, `ImmutableHashSet` to match): change the declared type and convert the initializer (`new()` and `[]` become `[]`; `new List<T> { a, b }` becomes `[a, b]`). |
| RP003 file name mismatch | Two fixes: **Rename declaration to *FileName***, or **Rename file to *DeclName*** (through C9). |
| RP002 several declarations | **Move *Name* to its own fragment**: one action per extra declaration. |
| RP017 reserved name | **Rename…**: starts the rename UI. |
| CS0103 / CS0246 unknown name | **Change to *Closest*** for close program or built-in names (edit distance ≤ 2), worked out by Ripple. Do not wire up Roslyn's internal code-fix service. |

**Extract helper** (refactoring, on a selected expression in a listener or helper). Creates a new pure helper fragment
from the expression. Every program variable the expression reads becomes a parameter, since helpers cannot read
state (RP011). The selection is replaced with a call that passes those variables. The helper's name is asked for
inline and validated like a rename. The fix is checked by analyzing the result. If the extracted program has new
diagnostics, the action is not offered.

**Apply.** Fixes and refactorings that change only the open fragment return edits for the client to apply as one undo
step, without saving. Fixes that create, delete or rename files apply on the server like a rename (temporary write,
one reload, `renames` passed through for state).

---

## C11. Formatting

- **Format Document** (Shift+Alt+F) runs Roslyn's `Formatter.FormatAsync` on the fragment's span only, never the
  wrapper, and returns the edits.
- **Format on save** is a checkbox next to the save status, off by default, remembered in `localStorage` (wrapped in
  try/catch).
- Formatting must not change the analysis. Test that formatting every demo fragment leaves the graph identical.

---

## C12. Fallback and failure

- When Monaco fails to load, the textarea fallback stays as it is, with none of these features.
- If any `/api/lang/` request fails or times out (2 s), its feature does nothing for that request. Errors go to the
  console, never to a toast. If three requests in a row fail, the save-status area shows "Code tools unavailable"
  until one succeeds.
- An exception inside the language service gives a 500 with `{ error }`. It never affects the running program or
  the reload path.

---

## C13. Out of scope

An LSP server and external editor integration (planned as follow-up work on the same `LanguageService`). Editing
several fragments side by side. AI completion. Breakpoints and stepping inside a listener (EDITOR_SPEC B10 still
applies). Roslyn's general code-fix and refactoring catalog, beyond the actions listed in C10.

---

## C14. Milestones

**L1 — Language service and completion.** `Ripple.Language`, workspace and mapping, shared rule tables,
`completion`, `completion/resolve`, `signature`, built-in XML docs, warm-up. Client providers and templates.
Tests (`LanguageServiceTests`):
- position mapping at the first and last line, with CRLF input;
- `Sco` completes `Score` with `rippleKind: "global"`;
- a local declared only in the unsaved buffer is offered;
- inside a helper, no global, component, event, `Spawn` or `Emit` is offered;
- an API that `AnalyzerTests` uses for RP015 is never offered;
- `Previous(` offers only variables;
- signature help's active parameter is right for positional and named arguments;
- the budget test on the warm demo.

`EditorTests`: the shape of every L1 route, 400 and 404 handling, and a check that no `/api/lang/` request changes
`ProgramHost.Version` or any file.

**L2 — Hover, live diagnostics, graph preview.** `hover`, `check`, `RippleDiagnostic` end positions, the preview strip
and ghost edges. Tests:
- hovering `Score` lists its type, writers and readers, and a value;
- hovering `Integrate` reports per-entity, reads and writes, and an order position;
- a buffer adding a second writer to `Lives` returns RP010 and a `graphDelta` with `newMultiWriters: ["Lives"]`;
- a buffer creating a cycle returns RP014 and `newCycles`, without touching disk or reloading;
- an unchanged buffer returns an empty `graphDelta`.

**L3 — Navigation and semantic colors.** `definition`, `references`, `tokens`, the editor opener, quick-open, Show in
graph, summary lines and inlay hints. Tests:
- definition of a helper call returns the helper's fragment and range;
- references to a record member span several fragments;
- `tokens` marks the left side of `Score += ...` as `globalVariable` with `write`, and `Previous(Score)` with
  `previous`.

**L4 — Rename, quick fixes, formatting.** `rename/prepare`, `rename`, `ProgramHost.Reload(renames)`, `codeActions`,
`codeActions/apply`, `format`, format on save. Tests:
- renaming `Score` during a headless run keeps its value and renames `Score.cs`;
- collision and reserved-name renames are refused with nothing written;
- every fix in C10, applied to its `AnalyzerTests` fixture, removes the diagnostic and adds none;
- formatting every demo fragment leaves the graph unchanged.

**L5 — Extract helper and verification.** The extract-helper refactoring, its test (extracting an expression that
reads `DeltaTime` yields a helper with a `deltaTime` parameter, and the program analyzes cleanly), README and
PROGRESS updates. Verify in a browser against the running demo, with screenshots:
- completion in `ShipControl` shows `Velocity` with its live entity count;
- typing a second write to `Lives` shows RP010 and the strip within half a second, without the game reloading;
- renaming `Score` while playing keeps the score;
- the RP014 quick fix on a fixture breaks the cycle.

## C15. A variable's code

Selecting a variable puts its code in the Code tab: one section per fragment that declares it, defines it, or writes it,
each headed by the fragment's name (click it to open the whole file), its kind, and what runs it. Each section is an
editor on the fragment's own model, so completion, hover and go-to-definition work as usual.

A section shows only what bears on the variable; the rest is folded (`⋯ 12 lines folded`; *Show all* unfolds). For each
write it keeps:
- the statement that writes, marked in the gutter;
- the member's signature (the trigger) and its braces;
- the headers of the ifs, loops and switches around the write;
- the guards before it in the same blocks (`if (…) return;`, `continue`, `break`);
- every earlier statement that declares or assigns a local the kept lines read, repeated until nothing new is kept.

A kept line that also writes another variable is flagged (`⇢ also writes X`): editing it changes that too.

Saving (Ctrl+S or Save) writes every edited section to its own fragment, wherever the code lives, then rereads the
view. Selecting a reaction or opening a fragment goes back to the single-file editor, asking first about unsaved edits.

The slice comes from `GET /api/slice/{variable}`: `{variable, sections: [{fragment, role, owners, keep, writes,
shared}]}`, where `role` is declaration, definition or writes, `keep` is the shown line ranges, and `owners` the
reactions whose writes these are (a helper's lines name the reaction that runs them). It is syntactic, from the
analysis's trees: locals are matched by name.

The side panel's left edge drags it wider or narrower (double-click resets it); clicking the Problems header folds the
list away. Both are remembered.
