# Renames

`Masterwork.ModulePacker rename` changes the names of variables, restext keys, declared types and
their fields across modules. It reads a **rename map** of old names to new ones, edits every module file
in place, and checks the result against the modules as they were before writing anything. The work is done by the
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
| `--reverse` | Applies the maps backwards, last first, each inverted: current names back to old ones, to trace a name to the original script or a dated report. |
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
types:
  townsfolk: villager
fields:
  townsfolk.name: fullName          # type.field, the type by its old name
```

- `keys:`, `variables:`, `types:` and `fields:` map old names to new. All are
  optional. A trailing comment on an entry is ignored.
- A key, type or field is renamed the same way in every module. A variable is either **flat** (renamed
  the same way everywhere) or **per-module**, mapping each module id (the manifest's `id`) to its new name. Never
  both.

A map is **rejected**, with a report and nothing written, if:

- two old names get the same new name within a module (flat entries apply to every module);
- a new name is a name the module already uses and the map doesn't rename away (variables and lets
  together; keys, types and each type's fields separately); a swap (`a: b` and `b: a`) is fine, and so is
  a variable named like a passage ID;
- a variable starting with `_` is renamed, except the generated `_rnd_`/`_rpl_` lets, which must
  keep their prefix;
- a module uses a per-module variable but has no entry of its own;
- a type would take or change a built-in type's name;
- it has `types:` or `fields:`, and a module's declarations are invalid, one place reads the same field of
  two types that get different names, or a name can't be found in the file as written;
- an old key is also a variable, type or field name in a module (a key is replaced as a whole token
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
file in the module, such as an allowlist or a README.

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

**Types and fields** are renamed where they're declared, and where a value of the type is used:

| Name | Where |
|---|---|
| A type | Its key under `types:`, and any `type`, `itemType` or `keyType` that names it |
| A field | Its key under the type's `fields:`; `.name` in expressions, placeholders and `var:` paths; a record literal stored in or compared with a value of the type; the field a `match:`, `countif()` or `toSorted()` names |

A field's name alone doesn't say whose field it is, so each expression is read with the declared types,
following lets and loop variables. `villager.name: fullName` renames `elder.name` when `elder` is a
`villager`, and leaves another type's `name` alone.

**Passage tests** (`*.mwtest.yaml`) get their restext keys renamed like any other file, but not the
variables, fields and types in them. Change those by hand: a test that names an old one fails.

**Left alone, and reported:**

- An expression or placeholder the engine can't parse is never edited (for example the `global:name`
  Cradle leftovers). It's listed so a person can deal with it.
- A field with an old name, read from a value whose type isn't known, such as a bare `record`, is listed.
  So is one named by a `countif()` or `toSorted()` argument that comes from a variable, since its text is
  written somewhere else.
- Hand-written comments that mention an old variable name are listed, not rewritten, since a word
  like "round" in prose may not mean the variable. The generated restext previews
  (`# ../en-US.restext:108 | "…{tracker}…"`) are copies of restext values, so their placeholders are
  rewritten.

**`.source/`:** `drafts.*.json` and `en-US.common.restext` are rekeyed and their placeholders renamed,
since later runs read them. Everything else there is history and is never edited: the original
script, the dated reports and the term bases. The translate-verify cache sits outside the modules
and needs no rerun, because no text changes.

## Verification

Each map is checked before anything is written, against the modules as they were before it:

| Check | Fails when |
|---|---|
| `same-tree` | A value, once the map is applied to its old form, doesn't parse to the same tree as its new form. Every YAML scalar, restext value and draft string is compared, expressions and placeholders through the engine's own parser, independently of the code that made the edits. History files must be unchanged, and any other text file may differ only in keys. |
| `field-use` | With `types:` or `fields:` in the map, a place names a different field from the one it named before, or the same field of a different type. The tree comparison can't tell two types' fields apart. |
| `old-name` | An old name is still used: a variable at any of the sites above, or a key anywhere outside the history files. |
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

Traces aren't committed (`*.trace.gz` is gitignored). Record from the commit before the change, in a
worktree of the modules repo, then replay on the working tree. Use the same build of the tools for
both, since an engine change also shows up as a difference.

```powershell
git -C ..\Masterwork-Modules worktree add ..\modules-before HEAD
$before = '..\modules-before'
foreach ($m in 'a-time-of-war', 'cost-of-disease', 'fear-of-the-unknown', 'my-fathers-work-template') {
  dotnet run --project src\Masterwork.ModulePacker -- record "$before\$m" "$before\mwf-common-assets" --out "$env:TEMP\traces\$m.trace.gz"
}

# Apply the change to the working tree, e.g. the rename:
dotnet run --project src\Masterwork.ModulePacker -- rename ..\Masterwork-Modules\renames\03-board.yaml ...

foreach ($m in 'a-time-of-war', 'cost-of-disease', 'fear-of-the-unknown', 'my-fathers-work-template') {
  dotnet run --project src\Masterwork.ModulePacker -- replay "$env:TEMP\traces\$m.trace.gz" `
    "..\Masterwork-Modules\$m" ..\Masterwork-Modules\mwf-common-assets --map ..\Masterwork-Modules\renames\03-board.yaml
}
git -C ..\Masterwork-Modules worktree remove ..\modules-before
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
input's variable, a computed `${…}` target and a `snapshot:` label's placeholders (neither is
evaluated until the link is followed), an
unresolved `restext://` key and an error message. A field is printed back in the state and in paths,
where the declared types say whose it is, and in an error message when only one renamed field has that
name. Two variables that print as the same old name,
such as one a rename missed beside the one it renamed, are each shown with their current name:
`round (now round) = 1`.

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
