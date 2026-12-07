# Module project file and module checks

A module's **project file** holds its design-time configuration: for now, which **module checks** it
runs and how strictly. A module check is one rule run over a module's source, such as "numbered keys
only in runs". The engine never reads the project file, and the packer never packs it, so it's
specified here rather than in the MWS spec (`docs/mws-format-latest.md`).

## Where it lives

The project file sits at the module's root and is named after the module's directory:
`a-time-of-war/a-time-of-war.mwproj`. A module has exactly one `*.mwproj` at its root, or none. With
none, every check runs at its default severity. More than one is an error, and the checks then run
at their defaults until it's fixed. A `*.mwproj` anywhere else in the module isn't read.

The packer leaves every `*.mwproj` out of the bundle.

## Format

YAML, stamped with its format version:

```yaml
format: 'mwproj/0.1'
checks:
  numbered-key: error            # a severity
  variable-type-marker: off
  undeclared-variable:           # or a map with a severity, options, or both
    severity: warning
    options: {}
```

| Field | Required | Description |
|---|---|---|
| `format` | yes | Always `mwproj/0.1`. A file with any other value, or none, is an error and is otherwise ignored. |
| `checks` | no | Maps each check id to a severity, or to a map with `severity:` (optional, defaulting to the check's own), `options:` (a mapping, whose fields each check documents), or both. A check the file doesn't name runs at its default with no options. |

Severities are `off`, `warning` and `error`, written in lower case:

| Severity | Effect |
|---|---|
| `off` | The check doesn't run. |
| `warning` | Findings are reported. Packing goes ahead. |
| `error` | Findings are reported, and packing stops. |

There's no `info`: in packing it would behave exactly like `warning`.

What's wrong with the project file is reported as a `project-file` finding:

| Problem | Severity |
|---|---|
| More than one `*.mwproj`, YAML that doesn't parse, a missing or unknown `format`, or `checks:` that isn't a mapping | error; every check runs at its default |
| A severity that isn't `off`, `warning` or `error`, or `options:` that isn't a mapping | error; that check runs at its default |
| A check id no check has | warning; the entry is ignored |
| An unknown field, at the top or in a check's map | warning; the field is ignored |

## The checks

| Id | Default | Options | Finds |
|---|---|---|---|
| `undeclared-variable` | error | none | A variable reference that isn't a declared session variable, or a let or loop variable in scope, and an expression that doesn't parse. |
| `compare-by-key` | error | `literals`, `shared_keys` | Logic that compares a restext-sourced value by its text in one language rather than by key (the logic lint). |

The naming checks are added here as they land
([GameGhost/Masterwork-Modules#54](https://github.com/GameGhost/Masterwork-Modules/issues/54)).

Three kinds of finding come from the checking itself rather than a check. A project file can't
configure them and a passage can't suppress them:

| Id | Severity | What it finds |
|---|---|---|
| `project-file` | as above | A problem with the project file. |
| `suppress` | warning | A passage's `suppress:` that names no check, or isn't a list. |
| `source` | error | A passage, layout, variables file or manifest that isn't valid YAML, or whose document isn't a mapping. |

### `undeclared-variable`

Every variable reference must be a declared session variable or a let or loop variable in scope.
Only identifiers that read a variable count, so a function name, a record literal's field name or a
property after a `.` never does.

- **Declared** means named under `variables:` (or the legacy `standard_variables:`) in
  `_variables.yaml` or a file in `variables/`, of the module or of an asset pack given with it. The
  reserved `_` variables the system shares, today only `_ProgressRound`, count as declared even where
  a module doesn't declare them.
- An `assign` or `input` `var:` must name a declared session variable. A let of the same name
  doesn't count: the engine writes the session.
- A `lets:` entry must name a let or loop variable in scope.
- **Scope** follows the spec: a let is in scope from its `let` node to the end of the passage or
  layout, outside the branch that sets it too. A loop variable is in scope only inside its
  `foreach`'s `do:`. A link's or popup's own fields (`label`, `okay`, `cancel`) are read in the
  passage's scope. Its `header`, `content`, `onclick` and `onclose` are read after them, in that
  order, and its `target` last; a let they set stays inside the link or popup. A passage's `title`,
  `subtitle` and `audio` are evaluated after its nodes, so they see every let.
- Two places are read more strictly than the engine runs them, so a reference there must not rely
  on a let from elsewhere: an `onclick` or `onclose` sees only the lets set before its link or popup
  (the engine runs it after the whole passage has rendered), and a layout sees only its own lets.
- **Where references are read:** expression fields (`expr`, `if`, `on`, `in`), `${…}` values, the
  `{…}` placeholders of display text, placeholders inside a double-quoted string literal in an
  expression, and manifest `save_metadata` labels and values, where only session variables are in
  scope. A `restext://Key` reference is followed into that key's value in every locale, and its
  placeholders are read in the scope of the place that references it. Such a finding is reported at
  the module's restext entry, or where the module references the key when the value comes from an
  asset pack, and the referencing passage's `suppress:` covers it.
- An expression or placeholder that doesn't parse is a finding: the engine can't evaluate it either.
- A `type: 'unknown'` node, which holds Cradle source the extractor couldn't convert, is skipped, as
  the engine skips it.

### `compare-by-key`

The logic lint: a value that comes from restext and feeds logic must be compared by its
`restext://Key`, never by its text written inline (see "Comparing by key" in
`docs/mws-format-latest.md`). The check reads the `expr`, `if`, `target` and `match` fields of every
passage and layout the module loads, and reports:

1. A quoted literal in one of those fields, or a plain `target` or non-numeric `match` value, that
   equals a restext value of the module or its asset packs, in any locale. Reported where it's used.
2. Two distinct keys referenced from those fields that share a default-locale value but differ in
   another locale. Reported at the first key's default-locale entry, so no passage can suppress it.

Its options exempt legitimate hits, and each finding names the entry to add:

| Option | Description |
|---|---|
| `literals` | A list of literals that may equal a restext value, such as a free-input comparison (`townname == "Transylvania"`) or a passage id. |
| `shared_keys` | A list of key pairs, each a two-item list, that may share a default-locale value. The order within a pair doesn't matter. |

```yaml
checks:
  compare-by-key:
    options:
      literals:
      - 'Transylvania'
      shared_keys:
      - ['Number_Two_Lower', 'Setup_Number_Two']
```

These options replace the old `logic-lint.allowlist.yaml`, which is no longer read. A module that
still has one gets a finding telling it to move the entries here.

## What the checks see

Checks see the module as it loads, overrides applied first:

- A base passage that a passage of the same `passage_id` in the overrides folder replaces is never
  checked. The passage and override folders are the manifest's `passages` and `passages_override`,
  `passages/` and `passages-override/` by default. Without a passages folder, passages are read from
  the module root, as the app reads them.
- Each locale's restext is its `{locale}.restext` with `{locale}.overrides.restext` laid over it.
- Only files directly in `passages/`, `passages-override/`, `layouts/` and `variables/` count, as in
  the app. `.source/` is never checked.

## Suppressing a check in a passage

A passage can exempt itself from named checks with the optional header field `suppress:`, a list of
check ids:

```yaml
passage_id: '_9note'
suppress:
- passage-key-role     # authors' note: never shown in play
- numbered-key
- run-numbering
```

- It applies to the whole passage, never to a single node.
- It covers findings in that passage's nodes, plus findings for restext keys whose stem is that
  passage's ID.
- Findings about a variable are reported at its declaration in `_variables.yaml`, so no passage can
  suppress them.
- Only the passage as it loads counts: `suppress:` in a base passage an override replaces does
  nothing.
- An id that names no check is always reported, as a `suppress` warning. An id with nothing to
  suppress isn't reported.

Give each suppression a YAML comment saying why it's there. The engine ignores the field, and the
packer leaves it in place, since files are packed byte for byte and signed entry by entry.

## Running the checks

**Packing** with `module` or `standalone` runs the checks first. It prints each error in full and
the warnings as one count per check, and only an error stops it:

```text
Warning: 212 'numbered-key' finding(s) in renegade.a_time_of_war; run 'check' to list them.
Error: passages/00012-Hall.mws.yaml:14: undeclared-variable: ...
Not packed: 1 module check error(s) in renegade.a_time_of_war.
```

**`check`** runs them without packing and lists every finding:

```powershell
dotnet run --project src\Masterwork.ModulePacker -- check `
  <module-dir> <asset-pack-dir> --json report.json
```

```text
passages/00012-Hall.mws.yaml:14: error undeclared-variable: ...
en-US.restext:203: warning numbered-key: ...
renegade.a_time_of_war: 1 error, 1 warning.
```

Pass the asset packs the module depends on, as for packing. `--json <file>` also writes the findings
as JSON, and `--json -` writes the JSON to stdout and moves the list to stderr. Exit codes: **0** no
errors (warnings allowed), **1** at least one error, **2** bad arguments or unreadable input.

```json
{
  "module": "renegade.a_time_of_war",
  "passed": false,
  "counts": { "errors": 1, "warnings": 1 },
  "findings": [
    { "check": "undeclared-variable", "severity": "error", "file": "passages/00012-Hall.mws.yaml", "line": 14, "message": "..." }
  ]
}
```

`file` is relative to the module, with `/` separators, and empty for a finding about the module as a
whole. `line` is 1-based, or 0 when the finding has no one line.

## Writing a check

The checks live in `Masterwork.Authoring` (`Checks/`), which ships in the tools, never in the app.
A check implements `IModuleCheck`: an id in kebab case, a default severity, and `Run`, which reads a
`ModuleCheckContext` (the module as it loads, with each YAML node's line) and its options, and
returns `CheckIssue`s. An issue names the passage whose `suppress:` covers it, or none. Register the
check in `ModuleChecks.All` and document it under "The checks" above.

`ModuleChecker.Run` resolves the severities, runs the checks, applies the suppressions and returns
the findings. It reads and writes nothing on disk, so an editor can show the same findings as the
packer.
