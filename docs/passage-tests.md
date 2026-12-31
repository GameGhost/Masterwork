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
- Any warning the engine logs. In a game it carries on past these; in a test they're a mistake to fix:
  - reading a map with an unset key (`playerName[mayor]` while `mayor` is `''`), which gives an empty value
  - an `include_passage` whose target doesn't exist, which includes nothing
  - an `input` for a variable or field that isn't declared, which takes text

## The play check

`playcheck` shows that modules play through without errors. It runs each module's passage tests, then
plays the module by random walks in every locale. Run it on every module before a release, and on a
module when finishing a round of changes to it.

```powershell
dotnet run -c Release --project src/Masterwork.ModulePacker -- playcheck ../Masterwork-Modules
dotnet run -c Release --project src/Masterwork.ModulePacker -- playcheck <module-directory> [asset-pack-directory ...]
```

Give it modules and the asset packs they depend on, or a folder that holds them. Voice packs are
ignored.

| Option | Effect |
|---|---|
| `--walks <n>` | Random walks per locale, default 200. More of them reach rarer passages. |
| `--max-steps <n>` | About how many choices one walk makes at most, default 400. It stops at the next new screen after that. |
| `--seed <n>` | Plays only the walk with this seed, and no passage tests, to repeat a failure. |

| Exit code | Meaning |
|---|---|
| 0 | Every module passed |
| 1 | Something failed |
| 2 | Bad arguments, or a file that can't be read, a passage test file with a mistake in it included |

### Walks

Walk `n` plays a new game with seed `n`, for the module's draws and for the walk's own choices. It
fills inputs as `record`'s walks do ([renames.md](renames.md)): the first option, the lowest number,
an unchecked box, and `P1`, `P2`, … for text.

Unlike `record`'s, it presses only what the app would let a player press. A popup without a label
opens by itself, an open popup covers what's behind it, and one without an `okay:` can't be accepted.
On each screen it takes everything once before it repeats anything, so it soon moves on. `record`
doesn't follow these rules, so the same seed gives a different walk there.

### What fails

| Failure | When |
|---|---|
| Passage test | As with `test` |
| Exception | The module throws, or passages go to each other without ever showing a screen. The walk ends there. |
| Engine warning | The engine logs a warning (see [What else fails a test](#what-else-fails-a-test)). The walk goes on. |
| Dead end | A screen has no way forward and isn't an ending. The walk ends there. |
| Locales part | The same walk takes other passages in another locale than in the first one |

**An ending is a link or popup that leads to `app::gameover`**, by its `target:` or a `goto` it runs. A
module has no other way to end a game. Any other screen has to lead to another one: by a link or an `okay:` with
a `target:`, or by a `goto` in an `onclick:` or `onclose:`, through whatever popups that takes. A
`goto` under a condition counts, but 200 choices on one screen without leaving it are a dead end too.

**Screens that only lead to each other** aren't a dead end by this rule. The report lists the seeds of
walks that ran out of choices without an ending, which is what such a loop looks like. They don't fail
the check, but look into each one.

Only what happens while playing counts. Problems found in loading the module, such as a missing
restext key or an unknown field, don't fail the play check. The module checks
([module-project.md](module-project.md)) read the source.

### The report

Each different failure is listed once, with the locales, how many walks ran into it, and the steps of
the shortest one from the start of a new game:

```text
renegade.fear_of_the_unknown: 1 failure in en-US, fr. 0 of 0 passage tests passed; 400 walks made 89756 choices, and 380 reached an ending.
  dead end at JunkPalaceMeet: nothing on the screen leads to another one
    In en-US, fr, on 20 of 400 walks. The shortest is seed 89 in en-US, after 145 steps:
      1. Setup_01_PlayerCountSelect: follow "2 Players" (link_0)
      …
      145. JunkPalaceSignIn: follow "P1" (link_0)
    Repeat: playcheck "fear-of-the-unknown" "mwf-common-assets" --seed 89
```

A step names the passage it's taken in, what is entered and pressed, and the action's ID in its
render. The `Repeat:` line plays the same walk again. That holds for the same module and tools: a
change to either can send the same seed another way.

Reachable passages that no walk or test reached are listed too, as information. Reachable means what
the `unreachable-passage` check means by it, so a passage behind a condition that is never true is
listed. Write a passage test for one that matters.
