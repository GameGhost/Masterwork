# Passage tests

A **passage test** is a scripted check of a module's logic. It sets up the state and the random draws
it cares about, plays one or more passages by taking the links and popups they show, and checks what
is shown and stored along the way. Each test runs in every locale the module ships.

Write one when a change to a module's logic should stay changed: the test pins the corrected
behaviour. A change to text only needs no test, and there's no check of a passage's whole output.
For a change that must alter nothing at all, use `record` and `replay` instead
([renames.md](renames.md)).

## Running them

```powershell
dotnet run --project src/Masterwork.ModulePacker -- test <module-directory> [asset-pack-directory ...]
```

Pass the asset packs the module depends on. Every failure is listed with its file and line, the
locale, the test, the step, and what was found:

```text
tests/demo.mwtest.yaml:23: [fr] "The square remembers a visit to the well", step 4 (expect): demoWellVisitCount: expected 1, found 2
```

A test stops at its first step that fails. An `expect` lists everything wrong with it, not only the
first thing.

| Exit code | Meaning |
|---|---|
| 0 | Every test passed, or the module has none |
| 1 | A test failed |
| 2 | Bad arguments, or a file that can't be read, a passage test file with a mistake in it included |

## Files

Tests are in `*.mwtest.yaml` files anywhere in the module's directory, by convention in `tests/`:
`a-time-of-war/tests/peace.mwtest.yaml`. They're never packed.

```yaml
format: 'mwtest/0.1'
tests:
- name: 'The token count is drawn once'
  start: Peace2
  vars:
    mayor: 'A'
    playerName: { A: 'Ada', B: 'Ben' }
  draws:
    Peace2_Tokens: [3, 5]
  steps:
  - expect:
      vars: { peaceWeaponTokenCount: 3 }
      shows: [Peace2_Directive_TakeTokens]
  - follow: Peace2_Click_Market
  - follow: Common_Return
  - expect:
      passage: Peace2
      vars: { peaceWeaponTokenCount: 3 }
      hides: [Peace2_Directive_TakeTokens]
```

| Field | Required | Description |
|---|---|---|
| `format` | yes | Always `mwtest/0.1` |
| `tests` | no | The tests, each with the fields below |
| `name` | yes | What the test shows, unique in its file |
| `start` | yes | The passage the test starts on |
| `vars` | no | Variables to set before that passage renders. Any other starts at its declared default |
| `draws` | no | Random draws to pin, by seed key |
| `steps` | yes | What to do and check, in play order |

A field that isn't listed here is an error, so a misspelled one doesn't pass unnoticed.

## Values

`vars:` sets variables at the start and checks them in an `expect`. A value has to fit the variable's
declared type, and a choice has to be one of its `values:` or `''`, unset.

- **A record or map** takes some of its fields or entries: `playerName: { B: 'Ben' }`. Setting leaves
  the others at their defaults, and checking ignores them.
- **An array** is given whole: `players: ['A', 'C']`. An item that is a record can still give only
  some of its fields.
- **Text from the module** is written `restext://Key`, as in a passage, and is looked up in the locale
  the test is running in. Its placeholders aren't filled in.

## Draws

`draws:` pins a draw by its seed key, so a test doesn't depend on chance:

```yaml
draws:
  war_outcome: 4                      # rand_between: the number it gives
  first_player: ['B', 'A', 'C']       # shuffled: the order it gives
  dice: [2, 6]                        # rand_between: 2 the first time, then 6
  market: [['ore', 'silk'], ['silk', 'ore']]   # shuffled: one order, then another
```

- One result is used for every draw with that key. A list of results is used one per draw, and its
  last result also covers any later draw.
- **To show that a value isn't drawn again, pin two different results.** With one result, a second
  draw would give the same value and go unnoticed.
- A number has to be in the draw's range, and an order has to list every item once.
- A pinned key that nothing draws with fails the test, since it's probably misspelled.
- A draw that isn't pinned is always the same one, from a fixed seed. Pin any draw the test's result
  depends on.

## Steps

Each step does one thing.

| Step | Does |
|---|---|
| `follow` | Follows a link |
| `accept` | Accepts a popup, as pressing its okay does |
| `input` | Fills inputs, by the variables they set |
| `expect` | Checks what is shown and stored now |

There are no steps for the timeline. Stepping back re-renders a passage exactly, so a test of it could
only fail through an engine bug.

### Naming a link or popup

A link is named by the restext key of its label. So is a popup, or by the key of its `okay:` when it
has no label because it displays by itself.

```yaml
- follow: Demo_BackToSquare
- accept: Demo_Survey_Button
```

When the same label is shown twice, add what tells them apart:

```yaml
- follow: { key: Common_Continue, target: 'WarEnds' }
- follow: { key: Hub_Click_SignIn, with: { player: 'B' } }
```

| Field | Matches |
|---|---|
| `key` | The label's restext key |
| `target` | The link's or popup's `target:`, exactly as the passage writes it, a `${…}` one included |
| `with` | The value of any `let` or loop variable where the link or popup is written |

**`with:` is how to choose among links repeated by a `foreach`**: give the loop variable's value on
the turn that's meant. It stays the same in every locale and when the list changes order, which a
position or the shown label wouldn't. If the loop runs over records, some of their fields are enough:
`with: { warrior: { name: 'Ada' } }`.

`key` can be left out when the label has none, as with one that is only a player's name.

An action that isn't offered, or that matches more than one, fails the test and lists what was
offered. Three details:

- Everything the passage has rendered can be taken, including what's in a popup that hasn't been
  opened, or behind one that's open. There's no step for opening a popup.
- A popup that displays by itself is gone once it's accepted. One opened by its label can be accepted
  again.
- A popup with no `okay:` can't be accepted. Take the link or popup inside it.

### Filling inputs

```yaml
- input:
    playerCount: 3
    playerName: { A: 'Ada' }     # the input for playerName["A"]
- accept: Setup_Popup_Confirm
```

An input has to be shown, and the value has to be one it takes. The next `follow` or `accept` stores
it. An action fails while an input it needs is empty, because the app keeps its button disabled. As in
the app, a checkbox starts unchecked and a choice starts on the option its variable already holds.

### Expecting

| Field | Checks |
|---|---|
| `passage` | The passage now showing. `app::gameover` once the game has ended |
| `vars` | Variable values (see [Values](#values)) |
| `shows` | Restext keys whose text is shown |
| `hides` | Restext keys whose text isn't shown |
| `offers` | Links and popups that can be taken, named as in a step |

`shows` and `hides` look inside each text on the page: titles, text, labels, options, and the content of
every popup, opened or not. A popup that displayed by itself and has been accepted no longer counts.

- **`shows`** fills in the key's text for the locale from the current variables, and looks for that. A
  text that reads a `let` uses the value the passage left it with, so for a loop variable that's the
  last turn's.
- **`hides`** looks for the text whatever its placeholders were filled with, so it doesn't miss one shown
  on an earlier turn of a loop, or one whose variable has changed since. A text with no words outside its
  placeholders is filled in as for `shows`.

Give values in `with:` to look for the text with exactly those: another turn's value, that of a `let`
inside a popup, or that of a variable a popup changes before showing it.

```yaml
shows: [{ key: Ranking_Table_Row, with: { player: 'B' } }]
```

A key the module doesn't have, or whose text is blank, fails the test.

## What else fails a test

- An error in the module, such as an unknown passage or variable.
- Reading a map with an unset key (`playerName[mayor]` while `mayor` is `''`). In a game that gives an
  empty value and a warning, so a missing name doesn't stop play. In a test it's a mistake to fix.
