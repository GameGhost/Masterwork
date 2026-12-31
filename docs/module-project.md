# Module project file and module checks

A module's **project file** holds its design-time configuration: which **module checks** it runs and how
strictly, and which markdown files are packed with it. A module check is one rule run over a module's
source, such as "numbered keys only in runs". The engine never reads the project file, and the packer never
packs it, so it's specified here rather than in the MWS spec (`docs/mws-format-latest.md`).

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
| `pack` | no | A map with `include:`, a list of the markdown files to pack, by path or pattern. See [Markdown and packing](#markdown-and-packing). |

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
| `pack:` that isn't a mapping, or `include:` that isn't a list of paths | error; nothing is packed until it's fixed |
| A check id no check has | warning; the entry is ignored |
| An unknown field, at the top, in a check's map or in `pack:` | warning; the field is ignored |

## Markdown and packing

A module can keep **module notes** beside its source: markdown for its designers, about the module or
about one passage. Any `*.md` in the module is one, apart from the licence and notice files below.
They're found rather than listed, and `notes/` is the usual folder but not a required one. A note about one
passage sits next to it under the same name,
`passages/Hall.md` for `passages/Hall.mws.yaml`, and [the `rename` command](renames.md) moves it with
the passage.

The packer leaves every `*.md` out of the bundle, in any folder, except `LICENSE.md`, `LICENCE.md` and
`NOTICE.md` at the root. `pack:` adds others:

```yaml
pack:
  include:
  - 'docs/credits.md'      # a path
  - 'docs/thanks/*.md'     # or a pattern
```

- Paths are relative to the module, with `/` separators, and case doesn't matter.
- `*` and `?` match within one folder or file name. `**` matches across folders, so `docs/**/*.md` is every
  `.md` under `docs/`. A folder's name alone matches nothing.
- `include:` only adds markdown. `.source/`, the project file, passage tests and capture lists are never packed,
  whatever a pattern matches.
- An entry that matches nothing isn't reported, so check the bundle after adding one.

Asset packs and voice packs have no project file, so they follow the convention only. A standalone bundle takes
no markdown from its asset packs.

## The checks

| Id | Default | Options | Finds |
|---|---|---|---|
| `undeclared-variable` | error | none | A variable reference that isn't a declared session variable, or a let or loop variable in scope, a text map that isn't declared or is read with the wrong brackets, and an expression that doesn't parse. |
| `variable-type` | error | none | A value that doesn't fit its declared type, a word outside a choice's values, a `switch` that misses one, or a key that may not be one of the map's or text map's. |
| `stored-text` | error | none | Text from restext or a text map in a session variable or a comparison, and a choice value shown to players. |
| `text-map` | error | none | A text map that leaves a value out, leads back to itself or draws at random, and a let or loop variable with a text map's name. |
| `unused-text-map` | warning | none | A text map that nothing reads. |
| `in-place-popup-write` | warning | none | A popup that stays on its passage and writes a session variable. |
| `snapshot-label-fallback` | warning | none | A timeline entry with no label, on a passage with no title. |
| `fragment-join` | warning | none | Two pieces of text that meet with no space between them, or with one before a full stop or comma. |
| `literal-text` | warning | none | Text players read that's written in the YAML rather than in restext. |
| `unreachable-passage` | warning | none | A passage that nothing leads to from the module's start. |
| `duplicate-seed-key` | error | none | A seed key used by more than one random call. |
| `stale-preview` | warning | none | A generated preview comment that points at the wrong restext line or shows the wrong text. |
| `orphan-note` | warning | none | A markdown note in the passages folder that matches no passage. |
| `passage-id-key-form` | error | none | A passage ID that isn't a valid restext key. |
| `passage-file-name` | error | none | A passage file not named `<PassageId>.mws.yaml`. |
| `passage-key-role` | warning | none | A passage key whose passage ID isn't followed by a role word. |
| `numbered-key` | warning | none | A numbered key that isn't a run member or a random-pool member. |
| `run-numbering` | warning | none | A run whose numbers aren't two digits from `01`, have gaps or repeats, or aren't in reading order. |
| `variable-camel-case` | warning | none | A declared variable, type or field that isn't camelCase, or a choice value that is neither camelCase nor one capital letter. |
| `variable-type-marker` | warning | none | A declared variable, type or field that ends in a type marker. |
| `text-map-pascal-case` | warning | none | A text map whose name isn't PascalCase. |

The last eight are the **naming checks**, which enforce the naming convention in
[`docs/naming-convention.md`](naming-convention.md). The two passage checks default to `error`. The
other six default to `warning`, so a new module gets the feedback without being blocked, and a module
raises them to `error` once its names follow the convention.

Three kinds of finding come from the checking itself rather than a check. A project file can't
configure them and a passage can't suppress them:

| Id | Severity | What it finds |
|---|---|---|
| `project-file` | as above | A problem with the project file. |
| `suppress` | warning | A passage's `suppress:` that names no check, or isn't a list. |
| `source` | error | A passage, layout, variables file or manifest that isn't valid YAML, or whose document isn't a mapping; or an invalid type, variable or text map declaration, which stops the module from loading. |

### `undeclared-variable`

Every variable reference must be a declared session variable or a let or loop variable in scope.
Only identifiers that read a variable count, so a function name, a record literal's field name or a
property after a `.` never does.

- **Declared** means named under `variables:` (or the legacy `standard_variables:`) in
  `_variables.yaml` or a file in `variables/`, of the module or of an asset pack given with it. The
  reserved `_` variables the system shares, today only `_ProgressRound`, count as declared even where
  a module doesn't declare them.
- An `assign` or `input` `var:` must name a declared session variable. A let of the same name
  doesn't count: the engine writes the session. A path (`harvest[currentSeason]`) starts with the
  variable's name, and the names in its brackets are read like any others.
- A `switch`'s `on:` and a `foreach`'s `in:` must be a plain variable name, since the engine looks
  them up as one: a path or a longer expression there is a finding.
- A `lets:` entry must name a let or loop variable in scope.
- **Scope** follows the spec: a let is in scope from its `let` node to the end of the passage or
  layout, outside the branch that sets it too. A loop variable is in scope only inside its
  `foreach`'s `do:`. A link's or popup's own fields (`label`, `okay`, `cancel`) are read in the
  passage's scope. Its `header`, `content`, `onclick` and `onclose` are read after them, in that
  order, and its `target` and `snapshot` label last; a let they set stays inside the link or popup. A passage's `title`,
  `subtitle` and `audio` are evaluated after its nodes, so they see every let.
- A **text map** is read with double brackets, `BuildingName[[building]]`, and must be declared under
  `textMaps:` in one of the same files. Reading one with single brackets or none, reading anything else with
  double ones, and assigning to one are findings.
- **A text map's own texts**, and the restext they lead to, read only session variables, text maps and icons. Such a
  finding names the text map, and no passage can suppress it.
- A layout is read more strictly than the engine runs it: it sees only its own lets, not those of the
  passage or popup it's drawn around, so it must not rely on one.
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

### `variable-type`

Every value has to fit the declared type of the variable it's stored in, and every word compared with a
choice has to be one of its values (`docs/mws-format-latest.md` §2). The check works out what each
expression can give, following lets, loop variables and both branches of a ternary, and reports:

- **A value that doesn't fit** its variable, field, item or entry: text in an `int`, a number in a
  `string`, `1` or `"yes"` in a `bool`. Input options count too.
- **A word outside `values:`**, assigned, compared or matched. `""`, an unset choice, is always allowed.
- **A choice stored in another** that lacks some of its values, and text not known to be one of the
  values, such as a plain `string` variable. A choice whose values are all among the other's fits.
- **A record** with an unknown field, or a record literal that leaves one out, stored or compared.
- **Too much nesting** through a variable: `{ a: someRecord }`, `[someArray]`.
- **A `switch` on a choice** with no `default:` that misses a value. An empty `default: []` says the
  rest do nothing.
- **A map key** that can't be shown to be of the key type. A value of that type can, or of a type whose
  values it includes, and so can a literal word. A plain `string` and `""` can't.
- **A text map's key** of another type than its `keyType`: a number for a choice, or another choice with
  values the text map's doesn't have. `""` is fine, since an unset choice reads the `default:`.
- **The v0.5 array names** (`string_array` and the others) in a module of v0.6 or later. Those of a module whose
  `format` is older are left alone.

A `default:` outside `values:` stops the module from loading, so it's a `source` error instead.

A `string` that is only ever given numbers is read as a number, whatever its declaration says. So is a
variable it's copied to, and both are reported. A value the check can't follow, such as one read from a
bare `record`, is never reported.

### `stored-text`

Session variables and logic never hold text from restext or a text map, and players never see a choice value ("Text in
logic" in `docs/mws-format-latest.md`; `docs/adr/0010-session-variables-hold-no-localized-text.md` says
why). The check reports:

- **Text stored**: a `restext://` reference, text from a text map, or a let that may hold either, assigned to a session variable
  or part of one, or used as an input option's `value:`.
- **Text compared**: the same with `==`, `!=`, `match:`, `countif()`, `contains()` or `except()`.
- **A choice value shown**: a variable with `values:` in a `{…}` placeholder of display text or
  `save_metadata`, directly or through a let or loop variable. Showing it through a text map is the way to put it right.

Both this check and `variable-type` read restext the way `undeclared-variable` does, and report a problem
in it at the restext entry.

### `text-map`

What a text map's declaration can get wrong and still load (`docs/mws-format-latest.md` §2 *Text Maps*). The
check reports:

- **A value left out**: a text map keyed by a choice, or by `bool`, with neither a text for every value nor a
  `default:`. One keyed by `int` is fine without either, since its keys have no end.
- **A loop**: texts that lead back to their own text map, through others or restext in any locale. It's reported
  once, at the first text map in it.
- **A random draw** in a text, which could give a different result each time it's read.
- **A let or loop variable** with a text map's name, ignoring case. The passage's `suppress:` covers this one.

### `unused-text-map`

Every text map is read somewhere: a passage, a layout, `save_metadata`, another text map or any restext value. One
that only its own texts read counts as unused. An asset pack's text maps aren't reported, even when the pack
is checked by itself, since the modules that use it read them.

### `in-place-popup-write`

Accepting a popup that goes nowhere makes no timeline entry, so what it writes is lost when players step
back and then forward again. The check reports a popup with no `target:` whose `content` or
`onclose` assigns a session variable, itself or through an `include_passage`, once, at the popup.

- A popup whose `onclose` always reaches a `goto` leaves its passage, so it's fine. One that only
  sometimes does isn't.
- A popup with no `okay:` is never accepted, but a link in it takes its writes along. It's reported when
  such a link doesn't always go somewhere.
- A popup or link inside the popup is read on its own.
- An `input` in the popup's content isn't reported, only an `assign`.

Do the writing at the passage's top level, in the block that shows the popup, as in the one-time popup
example in `docs/mws-format-latest.md` §6.

### `snapshot-label-fallback`

A timeline entry shows its own label, or else the title of the passage it lands on. With neither, players
see a passage ID. The check reports a link, popup or `goto` that makes an entry with no label on a passage
with no `title:`, at the node that decides where it goes.

- Whether there's an entry, and its label, are worked out as the engine does: a `goto` in an `onclick` or
  `onclose` replaces the link's or popup's target, and its `snapshot:` theirs if it has one. A `goto`
  anywhere else never makes an entry, and neither does a popup with no `okay:`.
- A computed target is followed to every passage it can name: the literals its expression can give, and
  those assigned anywhere in the module to a variable it reads.
- A passage that leads on with a `goto` of its own is followed to where players end up, since the entry
  is named after that.

### `fragment-join`

The engine adds nothing where two pieces of text meet, so a missing space shows ("has been
developedunder"). The check reads the passages and the restext together, in every locale, and reports:

- **no space between** two pieces, unless punctuation makes that right: a full stop, a closing quote or
  bracket, a dash;
- **a space before a full stop or comma**, except before an ellipsis or a decimal.

A finding is reported once, where the passage shows the second piece, with both keys and the locales it
breaks in. Doubled spaces aren't reported, since players never see them. The missing-space rule is skipped
for languages that don't put spaces between words, as the translation checks' `space-after-closer` is.

**What meets.** Neighbouring `text` nodes, plain links and popup buttons, with nothing between them but nodes that show
nothing there: a `let`, an `assign`, a `checkpoint` or a popup that opens by itself. Anything else starts
a new line, including text with an `align` or a `style`, a link or popup button with a `style` of its own,
and `include_passage`. In a `foreach`, one turn's text meets the next's; a loop with no turns isn't
considered.

- **A link or popup button counts as text.** The text beside it needs its own space: a button drops the spaces at the
  edges of its label, and any gap seen today comes from a stylesheet. Two of them with no text between
  aren't a join.
- **Text put in by a placeholder** counts when it's text: a `restext://` reference, or a `let` or `assign`
  earlier in the passage that holds one or a literal, however it was chosen or drawn. A player's name or a
  number is a value, so it's part of the string around it. So is a literal written in the string's own
  placeholder, such as `{count == 1 ? "" : "s"}`.
- Titles, buttons and timeline labels are read too, each on its own.
- A key that a locale doesn't have isn't read there.

**Paths.** The check follows each path through the passage's conditions and remembers what they
established, so two pieces that can't both show never meet. After `round >= 3`, `round < 3` is ruled out;
after `winner == firstPlayer`, so is `winner == secondPlayer`, since two variables compared with the same
value in turn are taken to differ. A `switch` with no `default:` has no other path when its cases cover
every declared value. What the check can't know is a rule that spans variables, such as "exactly one of these
is true": write the two conditions as one either/or. Suppress the check only when a rewrite isn't
reasonable. In a passage with thousands of live combinations of facts, it forgets them, which can add a
false finding, or miss one in text that a variable holds on only some of the paths.

### `literal-text`

Everything players read is in restext, where translators see it. The check reports a display field that
holds anything besides `restext://` references, `{…}` placeholders, `{icon:…}` icons and the formatting
marks `**` and `_`. A lone space, tab or full stop counts. An empty value is fine, and what's inside a
placeholder isn't read.

A text map's texts and `default:` are read the same way, and a finding there names the text map. The display fields are a passage's `title`, `subtitle` and `location` name; a `text`'s `value`; a
`snapshot` label; the `label`, `okay`, `cancel` and `title` of any node; an input option's `label`; and a
checkpoint's `display`.

### `unreachable-passage`

The check walks from the module's start, the manifest's `entry` (or, without one, the first passage tagged
`Begins-Here`), and reports every passage it doesn't reach, at its `passage_id`.

- It follows every `target:` of a link, popup, `goto` and `include_passage`, in every branch. Conditions
  aren't evaluated, so a passage behind one that's never true counts as reached. A layout's targets count
  too, whichever passages use it.
- A computed target is followed to every passage it can name: the literals its expression can give, through
  lets (those of a passage that includes it or that it includes too), loop variables, arrays and record fields, and whatever a session variable it reads is given by its
  default, an `assign` or an `input`'s options. Only the passages reached so far count as assigning.
- A target that can't be worked out, such as one joined from pieces of text or typed in by players, could
  lead anywhere. The check then reports that target and no passages. Write out the IDs it can go to.
  Suppressing the check in that passage hides the finding, and the module's unreachable passages stay
  unreported.
- A module with no start gets one finding, at the manifest.

Suppress the check in a passage that's kept on purpose.

### `duplicate-seed-key`

Random calls that share a seed key share its stream of draws, so adding or removing one changes what the
other gives. They don't get the same value. The check reports each `rand_between()` or `shuffled()` whose seed
key another call already uses, and names where. To use one result twice, draw it once and store it.

It counts calls as they're written, so a call in a `foreach`, or in a passage that several others include, is
one call however often it runs. So is a call in a restext value, in all its locales and wherever it's
referenced.

### `stale-preview`

The extractor and the [`previews` command](#regenerating-previews) put a comment above each restext reference
that shows its value and links to its line. The check reports one that points at the wrong line, shows the wrong text, or
isn't above a reference to that key. A reference with no preview isn't reported. Run the command to put them
right.

### `orphan-note`

A markdown file directly in the passages folder, or the overrides folder, is a note about the passage it's named
after. The check reports one that matches no passage, usually because the passage was renamed or deleted
by hand. A note matches when its name is the ID of a passage the module loads, case included, or the name of a
passage file beside it. Markdown anywhere else isn't checked, and neither is a module that keeps
its passages at its root, since its README sits there too. No passage can suppress a finding.

### The naming checks

The convention they enforce, and the parts of it they leave to review, are in
[`docs/naming-convention.md`](naming-convention.md). Each finding's message names the rule and links
to its section there.

**Passages.** Both passage checks report at the `passage_id`, and the passage's `suppress:` covers them.

- **`passage-id-key-form`**: an ID has only ASCII letters, digits and `_`, and doesn't start with a digit.
- **`passage-file-name`**: the file's name is the ID followed by `.mws.yaml`, case included.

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
  `Subtitle`, `Heading`, `Narrative`, `Directive`, `Click`, `Choice`, `Prompt`, `Button` or `Timeline`,
  spelled and capitalized exactly so. A key with a random-pool member's shape, `<PassageId>_<Pool>_<N>` (a pool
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

**Variables.** The first two of these checks read the session variables and types the module declares in
`_variables.yaml` and `variables/` (under `variables:`, `types:` or the legacy `standard_variables:`),
and report each at its declaration, so no passage can suppress them. Reserved variable names, which
start with `_`, aren't checked. Neither are lets and loop variables.

- **`variable-camel-case`**: a name is a lower-case ASCII letter followed by ASCII letters and
  digits. It may end in `_next`, `_next2`, `_next3` and so on, after a camelCase name or the ID of a
  passage the module loads (case kept), or in `_submitted` after a camelCase name.
  A type's or field's name has no such suffix. A choice's value, listed under `values:`, may also be one
  capital letter (`A`).
- **`variable-type-marker`**: a variable's, type's or field's name doesn't end in one of `txt`, `Txt`, `str`, `Str`, `String`,
  `arr`, `Arr`, `Array`, `Int`, `bool` or `Bool`, matched case-sensitively. The check looks past a
  `_next` or `_submitted` suffix, and past slot digits and a player letter in either order:
  `nameStrA`, `votesArray2` and `nameStr2A` are findings. A name that's only a marker followed by
  those (`strA`, a stat) isn't, and neither is a next-passage variable whose base is a passage ID.
  `Text` isn't a marker: in `playerCountText` it's the meaning.
- **`text-map-pascal-case`**: a text map's name, under `textMaps:` in the same files, is a capital ASCII
  letter followed by ASCII letters and digits. It's reported at the declaration too.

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
- Findings about a variable's or type's declaration are reported there, in `_variables.yaml`, so no passage can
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

## Regenerating previews

`previews` rewrites the preview comments in every passage, layout and variable file of the modules it's given, in place:

```powershell
dotnet run --project src\Masterwork.ModulePacker -- previews <module-dir> [<module-dir> ...]
```

```yaml
# ../en-US.restext:108 | "The hall"
value: 'restext://Hall_Title'
```

Each restext reference gets a current preview, whether or not it had one, and a preview that isn't above a
reference goes. They show the default locale's text, from its overrides file where that has the key. A
reference to a key the module doesn't have, such as an asset pack's, gets none. Nothing else in the file
changes, `.source` pointers and hand-written comments included, so the change is mechanical and a second run
changes nothing.

Run it after any change that adds, removes or edits restext lines. Exit codes: **0** done, **2** bad arguments or unreadable
input, in which case nothing is written.

## Writing a check

The checks live in `Masterwork.Authoring` (`Checks/`), which ships in the tools, never in the app.
A check implements `IModuleCheck`: an id in kebab case, a default severity, and `Run`, which reads a
`ModuleCheckContext` (the module as it loads, with each YAML node's line) and its options, and
returns `CheckIssue`s. An issue names the passage whose `suppress:` covers it, or none. Register the
check in `ModuleChecks.All` and document it under "The checks" above.

`ModuleChecker.Run` resolves the severities, runs the checks, applies the suppressions and returns
the findings. It reads and writes nothing on disk, so an editor can show the same findings as the
packer.
