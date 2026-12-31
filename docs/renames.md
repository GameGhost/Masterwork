# Renames

`Masterwork.ModulePacker rename` changes the names of passages, variables, restext keys, declared types, their
fields and values, and text maps across modules, and deletes passages, variables, keys and text maps that nothing uses. It reads a **rename
map** of old names to new ones, edits every module file in place, and checks the result against the modules as they were before writing anything. The work is done by the
`Masterwork.Authoring` library, which plans a rename without touching disk. A future editor's
"rename" refactor would be a one-entry map shown as a preview.

```powershell
dotnet run --project src\Masterwork.ModulePacker -- rename `
  ..\Masterwork-Modules\renames `
  ..\Masterwork-Modules\a-time-of-war ..\Masterwork-Modules\cost-of-disease `
  ..\Masterwork-Modules\fear-of-the-unknown ..\Masterwork-Modules\my-fathers-work-template `
  ..\Masterwork-Modules\mwf-common-assets
```

| Argument | Effect |
|---|---|
| `<map.yaml>` or `<map-directory>` | One map, or every `*.yaml` in a directory applied in name order (`renames/01-template.yaml`, then `02-…`). Applying the whole directory brings a scratch extraction or `reconcile` output up to current names. |
| `<module-directory>…` | The modules to rename. Pass every module a map touches: a per-module entry is checked only against the modules given. |
| `--reverse` | Applies the maps backwards, last first, each inverted: current names back to old ones, to trace a name to the original script or a dated report. What a map deleted can't be brought back, so those entries are left out, and the report says so. |
| `--dry-run` | Plans and verifies, prints the report, and writes nothing. |

Exit codes: **0** applied (or, with `--dry-run`, would apply), **1** a map was rejected or failed
verification, **2** bad arguments or unreadable input, such as a malformed map. With exit 1 nothing
is written, not even by an earlier map in the directory.

## The rename map

```yaml
keys:
  TakeSides_004: TakeSides_Directive_01
  TakeSides_005: TakeSides_Directive_02
variables:
  rumblings: townHallVisitCount       # counts Town Hall visits; authors' list agrees
  _rnd_TakeSides_0: _rnd_startPlayer
  counter:                            # a different variable in each module
    renegade.a_time_of_war: blameVoteCount
    renegade.fear_of_the_unknown: extraCodesCount
  unusedCount: ~                      # deleted
passages:
  TakeSides: Gen1_TakeSides_R1_Hub
  Extra Code: ~                       # deleted
types:
  townsfolk: villager
fields:
  townsfolk.name: fullName          # type.field, the type by its old name
values:
  faction.rebels: separatists       # type.value, the type by its old name
textMaps:
  SideName: FactionName
  OldName: ~                        # deleted
```

- `keys:`, `variables:`, `passages:`, `types:`, `fields:`, `values:` and `textMaps:` map old names to new. All are
  optional. A trailing comment on an entry is ignored.
- A key, type, field, value or text map is renamed the same way in every module. A variable or passage is either **flat** (renamed
  the same way everywhere) or **per-module**, mapping each module id (the manifest's `id`) to its new name. Never
  both.
- An old passage ID or value can hold anything, such as a space. A new one is a name like any other: ASCII letters, digits
  and `_`, not starting with a digit.
- Only the values of a declared type can be renamed. A choice declared inline on one variable has no type name to
  give them by.
- **`Old: ~` deletes** a key, variable, passage or text map (see [Deletions](#deletions)). In a per-module entry, `~` deletes
  it from that module only.
- A passage's keys and its `_next` variables are never worked out from its ID. List each one in the same map.
- Seed keys can't be renamed with a map: a new seed key changes what is drawn, so it isn't a mechanical change.

A map is **rejected**, with a report and nothing written, if:

- two old names get the same new name within a module (flat entries apply to every module);
- a new name is a name the module already uses and the map doesn't rename away (variables and lets
  together; keys, types, text maps, and each type's fields and values separately); a swap (`a: b` and `b: a`) is fine, and so is
  a variable named like a passage ID;
- a variable starting with `_` is renamed, except the generated `_rnd_`/`_rpl_` lets, which must
  keep their prefix;
- a module uses a per-module variable, or has a per-module passage, but has no entry of its own;
- a new passage ID is already used in the module as text (a string literal, for example) or declared as a choice
  value, since nothing could tell the two apart afterwards;
- an old passage ID that's used as text outside a target is also a declared choice value;
- two passages, or a passage and another file, would get the same file name, upper and lower case counted as the same;
- a name to delete is still used, or a passage to delete has a note beside it;
- a text map and a variable or let would have the same name, ignoring case;
- a value's new name is a passage's ID;
- a type would take or change a built-in type's name;
- it has `types:`, `fields:` or `values:`, and a module's declarations are invalid, one place names the same field
  or value of two types that get different names, or a name can't be found in the file as written;
- values of one type are stored in or compared with another's, and a word both have would get different names;
- an old key is also a variable, passage, type, field, value or text map name in a module (a key is replaced as a whole token
  everywhere, so it would rename the variable too).

A map is read both ways, so within a module each old name has one new name and each new name one
old name.

## What is renamed

Every file in the module is edited, `passages-override/` included, so a base passage and its
override agree. Edits are made in place at positions taken from the YAML parse. Nothing is
re-serialized, so comments, quoting and line order survive, and `en-US.restext` keeps its line
order (the `# ../en-US.restext:NNN` pointers stay valid). Byte order marks and line endings are kept.

**Keys** are replaced as whole tokens everywhere: restext files of every locale (overrides
included), `restext://` references in display and expression fields, comments, and any other text
file in the module, such as the project file or a README.

**Variables** are renamed only where a variable is named:

| Where | Example |
|---|---|
| `var:` | `var: 'round'` on `assign`, `let`, `input` and `foreach`, and in a path: `var: 'harvest[currentSeason]'` |
| `lets:` entries | `lets: ['_rnd_TakeSides_0']` |
| Expression fields: `expr`, `if`, `on`, `in` and any `${…}` value | `if: 'round >= 3'`, `target: '${nextPassage}'` |
| `{…}` placeholders in display text, in every locale's restext, and inside double-quoted string literals in expressions | `value: 'Round {round}'`, `expr: '"The {townname} paper"'` |
| Declaration keys in `_variables.yaml` and `variables/` | `round: 'int'` |
| `save_metadata` labels and values in the manifest | `value: '{townname}'` |

In an expression only identifiers the engine parses as variable references count: not function or
method names, `.property` names, record field names, or `{icon:…}` references. A passage ID that
shares a variable's name (`target: 'round'`) is left alone.

**Text maps** are renamed at their key under `textMaps:`, and wherever one is read, `{SideName[[side]]}`: every place
in the table above that takes an expression or a placeholder. Their own texts and `default:` are display text, so
the variables, keys and values in them are renamed too.

**Types, fields and values** are renamed where they're declared, and where a value of the type is used:

| Name | Where |
|---|---|
| A type | Its key under `types:`, and any `type`, `itemType` or `keyType` that names it, a text map's included |
| A field | Its key under the type's `fields:`; `.name` in expressions, placeholders and `var:` paths; a record literal stored in or compared with a value of the type; the field a `match:`, `countif()` or `toSorted()` names |
| A value | Its entry under the type's `values:`; a `default:` of the type; the keys of a text map keyed by it; a string literal, `match:` or `countif()` pattern stored in, compared with or used as a key of the type; an input option's `value:` |

A field's or value's name alone doesn't say whose it is, so each expression is read with the declared types,
following lets and loop variables. `villager.name: fullName` renames `elder.name` when `elder` is a
`villager`, and leaves another type's `name` alone. In the same way, `faction.rebels: separatists` renames
`"rebels"` where it's compared with a `faction`, and leaves the same word alone elsewhere.

**Passages** are renamed only where a passage is named:

| Where | Example |
|---|---|
| Its own `passage_id:`, and a `check_progress:` | `passage_id: 'TakeSides'` |
| Every literal `target:`, on a `goto` or `include_passage` too | `target: 'TakeSides'` |
| The manifest's `entry` | `entry: 'TakeSides'` |
| Text that equals the ID exactly: a string literal in an expression or placeholder, a `match:` pattern, an input option's `value:`, or a variable's `default:` | `expr: '"TakeSides"'` |
| Passage tests and capture lists: `start:`, `passage:`, `target:`, and values under `vars:`, `draws:`, `input:` and `with:` | `start: TakeSides` |

A computed target reaches a passage through text like that (`nextPassage = "TakeSides"`), but the same text could
mean something else. So **every one outside a `target:` is listed in the report**, with its place after the rename,
for a person to check. A seed key is left alone even when it equals a passage ID, and so is display text.

The passage's **file** becomes `<PassageId>.mws.yaml` in the folder it was in, and the names of moved files are
updated wherever they're mentioned: the `# ./00200-MonumentVote.mws.yaml` pointers after targets, and links in
markdown notes. An entry that keeps the ID (`Setup_Intro: Setup_Intro`) renames only the file. A **module note** beside a
passage, an `.md` named after the passage's ID or its file, is renamed with it.

**Passage tests** (`*.mwtest.yaml`) and lists of passages to capture (`*.mwcaptures.yaml`) get their restext
keys and passages renamed, but not the variables, fields, types and choice values in them. Change those by hand: a test
or capture that names an old one fails.

**Left alone, and reported:**

- An expression or placeholder the engine can't parse is never edited (for example the `global:name`
  Cradle leftovers). It's listed so a person can deal with it.
- A field with an old name, read from a value whose type isn't known, such as a bare `record`, is listed.
  So is one named by a `countif()` or `toSorted()` argument that comes from a variable, since its text is
  written somewhere else.
- Text that equals a choice's old value, but isn't known to be one, is listed.
- Hand-written comments that mention an old variable name or passage ID are listed, not rewritten, since a word
  like "round" in prose may not mean the variable. The generated restext previews
  (`# ../en-US.restext:108 | "…{tracker}…"`) are copies of restext values, so their placeholders are
  rewritten. A map that deletes keys moves the lines they point at, so run `previews` after it
  (`docs/module-project.md`).
- A line of a markdown or text file that mentions an old passage ID is listed too.

**`.source/`:** `drafts.*.json` and `en-US.common.restext` are rekeyed and their placeholders renamed,
since later runs read them. Everything else there is history and is never edited: the original
script, the dated reports and the term bases. The translate-verify cache sits outside the modules
and needs no rerun, because no text changes.

## Deletions

An entry with no new name deletes what it names:

| Entry | Deletes |
|---|---|
| `passages:` | The passage's file. A base passage and its override both go. |
| `keys:` | The key's line in every locale, and in `.source/`'s drafts and common restext, with the `# origin:` line above it. |
| `variables:` | The declaration. |
| `textMaps:` | The declaration, with its texts. A key only those texts used can go in the same map. |

**The map is rejected if anything it doesn't delete still uses the name**, and the report lists each use with its
file and line. Only what the same map deletes is left out of that, so one map deletes a passage together with the
keys and variables that only it uses. For a passage, text that equals its ID counts as a use. So does a deleted name in an expression that can't be read.
A name to delete that no module has is listed, since it may be misspelled.

A comment, or a line of a markdown or text file, isn't a use. Those that mention a deleted name are listed, as is a
comment directly above a deleted declaration, which stays because it may be about the ones after it.

**A passage with a module note beside it can't be deleted**, so a note is never lost unnoticed. Move the note or delete it first.

Only names go through a map. Remove an unreachable branch by hand, in its own commit.

## Verification

Each map is checked before anything is written, against the modules as they were before it:

| Check | Fails when |
|---|---|
| `same-tree` | A value, once the map is applied to its old form, doesn't parse to the same tree as its new form. Every YAML scalar, restext value and draft string is compared, expressions and placeholders through the engine's own parser, independently of the code that made the edits. History files must be unchanged, and any other text file may differ only in keys and the names of moved files. What the map deletes must be gone, and nothing else. |
| `field-use` | With `types:` or `fields:` in the map, a place names a different field from the one it named before, or the same field of a different type. The tree comparison can't tell two types' fields apart. |
| `value-use` | With `types:`, `fields:` or `values:` in the map, the same for the values of choices. |
| `old-name` | An old or deleted name is still used: a variable, text map or passage at any of the sites above, or a key anywhere outside the history files. |
| `restext-reference` | A `restext://` reference that resolved in every locale before doesn't now. |
| `locale-keys` | A locale lacks a key another locale has, and didn't before. |

The last two report only what the rename broke: a problem a module already had isn't counted.

These checks compare the text of the modules. Whether players still see the same thing is the
behaviour check's job, below.

## Behaviour check: record and replay

`record` plays a module and writes a **trace**: what the player saw and what the module stored at
every step. `replay` plays the same choices on the module after a change, and fails on any
difference. A rename must replay byte for byte. The library code lives in `Masterwork.Authoring`
(`Traces/`), so the module logic review can reuse it with its own expected differences.

### Workflow

In Masterwork-Modules, run `scripts/verify-mechanical.ps1 [base]` before committing a mechanical change. It
records each module as it was at the base commit, then replays the traces on the working tree with the rename maps
added since. Quote its result in the pull request.

To check one module by hand, record it before the change and replay it after. Use the same build of the tools for
both, since an engine change also shows up as a difference. Traces aren't committed (`*.trace.gz` is gitignored).

```powershell
dotnet run --project src\Masterwork.ModulePacker -- record <module-before> <asset-pack-before> --out <trace>
dotnet run --project src\Masterwork.ModulePacker -- replay <trace> <module> <asset-pack> --map <map.yaml>
```

For a rename, `--map` names the maps applied since the recording: a file, or a directory of maps
applied in name order, and it may repeat. Each module reads its own per-module entries.

### `record`

```
record <module-directory> [asset-pack-directory …] --out <trace> [--locale <locale> …] [--walks <n>] [--max-steps <n>]
```

| Option | Effect |
|---|---|
| `<asset-pack-directory>…` | The asset packs the module depends on, matched by manifest id. A missing dependency is an error; packs it doesn't depend on are ignored. |
| `--out` | The trace to write: gzipped JSON Lines. |
| `--locale` | Records only this locale; repeat for several. By default every locale the module ships (`en-US` and `fr` for the canonical modules). |
| `--walks` | Random walks per locale, default 25. |
| `--max-steps` | The most choices one walk makes, default 400. |

Per locale, the module is loaded the way the app loads an installed module (its manifest's `entry`,
restext falling back to the default locale's and then the asset packs'), and:

1. **Walk** `n` starts a session with master seed `n` and, at each step, takes a choice picked by a
   `Random(n)`: a link that goes somewhere or runs an `onclick`, or accepting a popup, including
   links and popups inside a popup. It stops at game over, when nothing can be chosen, when a choice
   throws (the error is recorded), or after `--max-steps` choices.
2. Before each choice, every showing input is filled by a fixed policy: the first option of a
   choice, the lowest allowed number (2 when there's no minimum), an unchecked box, and `P1`, `P2`, …
   for text, counted per walk.
3. **Every passage** is then rendered once from the initial state (seed 1), so passages no walk
   reached are still covered. It records output and state like a step, or the error if it throws.

At each step the trace holds the **output** and the **state**:

- **Output** is what the player sees: every property of the render, with one value per line. It
  leaves out the deferred logic a render carries, a link's `onclick` and a popup's `onclose` nodes,
  whose effect shows in the next step. A computed target and a `snapshot:` label are included as
  written, before they're evaluated. A popup's sandbox, rendered with its passage, is included as
  state.
- **State** is every session variable, one `name = value` line each, sorted by name.

The trace starts with a format version; a trace from another version must be recorded again.

### `replay`

```
replay <trace> <module-directory> [asset-pack-directory …] [--map <map.yaml|map-directory> …]
```

Each walk starts again with its seed and takes the recorded choices. Output and state must be
identical to the trace, as must every passage rendered alone. Names are printed back as the old ones
through the maps read backwards, last map first, wherever a name reaches the output: the state, an
input's variable, a passage's ID, a stored value that equals one, a computed `${…}` target and a `snapshot:` label's placeholders (neither is
evaluated until the link is followed), an
unresolved `restext://` key and an error message. A field is printed back in the state and in paths,
where the declared types say whose it is, and in an error message when only one renamed field has that
name. A choice's value is printed back the same way. Two variables that print as the same old name,
such as one a rename missed beside the one it renamed, are each shown with their current name:
`round (now round) = 1`.

What a map deletes is left out of the comparison: a deleted passage isn't rendered alone (one that is still in the module is a difference), and a deleted variable's
lines are dropped from the recorded state, a popup's sandbox included.

A walk is compared up to its first difference, since everything after it differs too. A recorded
choice the module no longer offers ends the walk as well. The report
gives that first difference for each walk, and each passage rendered alone that differs, with the
line and the properties enclosing it:

```
en-US, walk 1, step 12 (TakeSides): output differs at line 177, in Actions > - RenderedPopup > Sandbox:
    recorded: round = 1
    replayed: round (now round) = 1
```

Exit codes: **0** no differences, **1** differences, **2** bad arguments or unreadable input, such
as a trace recorded for another module.

### Expected differences

`TraceReplayer.Replay` takes an optional `ExpectedDifference`: given each difference, it says
whether the change meant it. An expected difference is counted in the report and the walk goes on
being compared. Renames pass none, and neither does the `replay` command.
