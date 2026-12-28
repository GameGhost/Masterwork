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
| `passage-key-role` | warning | none | A passage key whose passage ID isn't followed by a role word. |
| `numbered-key` | warning | none | A numbered key that isn't a run member or a random-pool member. |
| `run-numbering` | warning | none | A run whose numbers aren't two digits from `01`, have gaps or repeats, or aren't in reading order. |
| `variable-camel-case` | warning | none | A declared variable that isn't camelCase. |
| `variable-type-marker` | warning | none | A declared variable that ends in a type marker. |

The last five are the **naming checks**, which enforce the naming convention in
[`docs/naming-convention.md`](naming-convention.md). They default to `warning`, so a new module gets
the feedback without being blocked. A module raises them to `error` once its names follow the
convention.

Three kinds of finding come from the checking itself rather than a check. A project file can't
configure them and a passage can't suppress them:

| Id | Severity | What it finds |
|---|---|---|
| `project-file` | as above | A problem with the project file. |
| `suppress` | warning | A passage's `suppress:` that names no check, or isn't a list. |
| `source` | error | A passage, layout, variables file or manifest that isn't valid YAML, or whose document isn't a mapping; or an invalid type or variable declaration, which stops the module from loading. |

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
- An expression or placeholder that doesn't parse is a finding: the engine can't evaluate it either. That
  includes one that nests deeper than the format allows, such as `a.b.c`.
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

### The naming checks

The convention they enforce, and the parts of it they leave to review, are in
[`docs/naming-convention.md`](naming-convention.md). Each finding's message names the rule and links
to its section there.

**Keys.** The three key checks read every restext key of the module, in every locale, once each. A key
is reported at its entry in the default locale's restext, or in the first other locale (by name) when
the default locale doesn't have it. An asset pack's keys aren't checked. A key's **stem** is the
longest **key form** of a passage ID the module loads that the key equals or continues with `_`. A
passage ID's key form is the ID written as a key, as the extractor writes it: each character outside
`[A-Za-z0-9_]` becomes `_`, and an ID that starts with a digit gets a `_` in front, so
`ATOW-Preparations` → `ATOW_Preparations_Title` and `9Note` → `_9Note_Narrative`. An ID that's already
a valid key is its own key form. A key with a stem is a passage key of the passage with that ID, and
that passage's `suppress:` covers the key's findings; a finding names the passage by its real ID. A key
without one is a shared key, and no passage can suppress its findings.

When two loaded passage IDs have the same key form, the one already written as that key form owns its
keys (`A_B` over `A-B`); when neither is (`A-B` and `A B`), the first in ordinal order does (`A B`).
Only the owner's `suppress:` covers them, and the collision itself isn't reported.

- **`passage-key-role`**: a passage key's stem is followed by `_` and a role word: `Title`,
  `Subtitle`, `Heading`, `Narrative`, `Directive`, `Click`, `Choice`, `Prompt` or `Button`, spelled
  and capitalized exactly so. A key with a random-pool member's shape, `<PassageId>_<Pool>_<N>` (a pool
  name that starts with a letter and isn't a role word, and a number with no leading zero), needs no
  role word.
- **`numbered-key`**: a key that ends in a digit (after its stem, for a passage key) is either a run
  member, `<PassageId>_<Role>_<digits>` however its number is padded (`run-numbering` checks the
  number), or a random-pool member as above. A numbered shared key is always a finding.
- **`run-numbering`**: a run is the keys `<PassageId>_<Role>_<digits>` of one stem and role, and its
  messages name it as the key starts (`ATOW_Preparations_Narrative`), adding the passage's real ID
  when that differs. Each
  number has two digits; the lowest is `01`; there are no gaps and no two keys with the same number;
  and the keys the stem's passage references, taken in document order with each key at its first
  reference, have rising numbers. A key the passage doesn't reference is left out of the order.

**Variables.** The two variable checks read the session variables the module declares in
`_variables.yaml` and `variables/` (under `variables:` or the legacy `standard_variables:`), and
report each at its declaration, so no passage can suppress them. Reserved names, which start with `_`,
aren't checked. Neither are lets and loop variables.

- **`variable-camel-case`**: a name is a lower-case ASCII letter followed by ASCII letters and
  digits. It may end in `_next`, `_next2`, `_next3` and so on, after a camelCase name or the ID of a
  passage the module loads (case kept), or in `_submitted` after a camelCase name.
- **`variable-type-marker`**: a name doesn't end in one of `txt`, `Txt`, `str`, `Str`, `String`,
  `arr`, `Arr`, `Array`, `Int`, `bool` or `Bool`, matched case-sensitively. The check looks past a
  `_next` or `_submitted` suffix, and past slot digits and a player letter in either order:
  `nameStrA`, `votesArray2` and `nameStr2A` are findings. A name that's only a marker followed by
  those (`strA`, a stat) isn't, and neither is a next-passage variable whose base is a passage ID.
  `Text` isn't a marker: in `playerCountText` it's the meaning.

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
  passage's ID written as a key (`ATOW-Preparations` covers `ATOW_Preparations_Title`).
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
