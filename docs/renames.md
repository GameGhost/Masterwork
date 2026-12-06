# Renames

`Masterwork.ModulePacker rename` changes variable names and restext keys across modules. It reads a
**rename map** of old names to new ones, edits every module file in place, and checks the result
against the modules as they were before writing anything. The work is done by the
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
```

- `keys:` and `variables:` map old names to new. A trailing comment on an entry is ignored.
- A key is renamed the same way in every module. A variable is either **flat** (renamed the same way
  everywhere) or **per-module**, mapping each module id (the manifest's `id`) to its new name. Never
  both.

A map is **rejected**, with a report and nothing written, if:

- two old names get the same new name within a module (flat entries apply to every module);
- a new name is a name the module already uses and the map doesn't rename away (variables and lets
  together, keys separately); a swap (`a: b` and `b: a`) is fine, and so is a variable named like a
  passage ID;
- a variable starting with `_` is renamed, except the generated `_rnd_`/`_rpl_` lets, which must
  keep their prefix;
- a module uses a per-module variable but has no entry of its own;
- an old key is also a variable name in a module (a key is replaced as a whole token everywhere, so
  it would rename the variable too).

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
| `var:` | `var: 'round'` on `assign`, `let`, `input` and `foreach` |
| `lets:` entries | `lets: ['_rnd_TakeSides_0']` |
| Expression fields: `expr`, `if`, `on`, `in` and any `${…}` value | `if: 'round >= 3'`, `target: '${nextPassage}'` |
| `{…}` placeholders in display text, in every locale's restext, and inside double-quoted string literals in expressions | `value: 'Round {round}'`, `expr: '"The {townname} paper"'` |
| Declaration keys in `_variables.yaml` and `variables/` | `round: 'int'` |
| `save_metadata` labels and values in the manifest | `value: '{townname}'` |

In an expression only identifiers the engine parses as variable references count: not function or
method names, `.property` names, record field names, or `{icon:…}` references. A passage ID that
shares a variable's name (`target: 'round'`) is left alone.

**Left alone, and reported:**

- An expression or placeholder the engine can't parse is never edited (for example the `global:name`
  Cradle leftovers). It's listed so a person can deal with it.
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
| `old-name` | An old name is still used: a variable at any of the sites above, or a key anywhere outside the history files. |
| `restext-reference` | A `restext://` reference that resolved in every locale before doesn't now. |
| `locale-keys` | A locale lacks a key another locale has, and didn't before. |

The last two report only what the rename broke: a problem a module already had isn't counted.

The behaviour check, replaying recorded playthroughs on the renamed modules, is separate: see
*Record/replay* (GameGhost/Masterwork#71).
