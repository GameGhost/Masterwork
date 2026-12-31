# Naming convention for passages, restext keys, variables, types, text maps and seed keys

How to name a module's passages, restext keys, variables, types, logic values, text maps and seed keys, so an editor or
translator can tell what each is for without tracing the logic. The naming checks (`docs/module-project.md`) enforce the
mechanical parts of it. The rest is left to review: see
[What the checks enforce](#what-the-checks-enforce).

## Passages

A passage's file is named after its ID, `<PassageId>.mws.yaml`, and all of them sit in one flat `passages/`
folder. To find a passage, open the file with its ID.

An ID is a valid restext key: ASCII letters, digits and `_`, not starting with a digit. The passage's keys, seed keys
and next-passage variables all start with it.

### Coarse to fine

An ID is PascalCase segments joined by `_`, from the coarsest to the finest, so related passages sort
together. What the segments are is up to the game. *My Father's Work* uses
`<Part>_<Path>_<Round>_<Name>`:

- `Gen2_Hospital_R2_Hub`: the hub of the second round on Generation 2's Hospital path.
- `Gen1_TakeSides_R1_Hub`: the hub of Generation 1's first round.

A segment that says nothing about the passage is left out: one played in several rounds has no round.

### Chains

The passages of a chain are `<Chain>_<NN>_<Step>`. `NN` is the step's depth in the chain, in two digits from
`01`, and steps that are alternatives at the same depth share it:

```text
Duel_01_Rules
Duel_02_Denounce
Duel_03_Accept
Duel_03_Decline
Duel_04_Resolution
```

A step is named for its role in the chain. An event of one passage gets no number.

### One passage per player

Where each player has a passage of their own, its ID ends in the player letter, `_A` to `_D`, as keys do
([Per-player letters](#per-player-letters)).

### When names may change

Saves hold passage IDs and seed keys, so renaming either breaks saves. Once a module is released, rename them
only in a release that announces that older saves no longer work.

## Restext keys

A key has one of two shapes:

- A **passage key** belongs to one passage and starts with that passage's ID.
- A **shared key** isn't tied to one passage: it's used by several, or it names something that is.
  It starts with the string's role or the game noun it names.

### Passage keys

```text
<PassageId>_<Role>[_<Detail>]
```

The stem is the passage ID, case included, and never a description of what the
passage is about: `RumorCreep_Title`, not `TownRumor_Title`. A detail is optional and says what tells
this string apart from the passage's other strings of the same role: `RumorCreep_Click_Return`.

An ID that isn't a valid key, as one straight from the extractor may be, is written in its **key form**: each
character a key can't hold becomes `_`, and an ID that starts with a digit gets a `_` in front.
`ATOW-Preparations` gives `ATOW_Preparations_Title`, and `9Note` gives `_9Note_Narrative`. Rename such a passage.

#### Role words

A passage key's role is one of these words, spelled and capitalized as shown:

| Role | For |
|---|---|
| `Title` | The passage's title. |
| `Subtitle` | The passage's subtitle. |
| `Heading` | A heading inside the passage. |
| `Narrative` | Story text. |
| `Directive` | An instruction to the players at the table. |
| `Click` | A link's label. |
| `Choice` | One of the options in a choice. |
| `Prompt` | An input's label, or a question put to the players. |
| `Button` | A button's label. |
| `Timeline` | A timeline entry's label. |

A `Timeline` key belongs to the passage that holds the link or popup, not the one the entry is on. A label
that several passages use is a shared key, `Timeline_<Description>`.

### Shared keys

```text
<Role>_<Description>
<GameNoun>_<Thing>
```

A shared key starts with the string's role (`Directive_EachPlayerPays1EstateTax`,
`Click_HereToContinue`), or with the game noun it names (`Building_PetStore`,
`Faction_Separatists`). There's no fixed list of shared-key prefixes.

When near-identical strings need different keys, the suffix says what differs, never a letter or a
number: `Click_HereToContinue`, `Click_ToContinue`, `Click_ToContinue_TitleCase`. Don't merge
near-identical strings into one key, since that changes the text a player sees. A few suffixes tell a
translator something and are fine to use: `_Fragment` (the string is part of a sentence), `_Lead` (it
leads into what follows) and `_Lower` (it starts in lower case).

### Runs

Only a **run** is numbered: consecutive strings in one passage that have the same role and are read in
order, such as narration paragraphs or a list of rules.

```text
<PassageId>_<Role>_<NN>
```

- Numbers have two digits and start at `01`: `ATimeofWarIntro_Narrative_01` to `_07`.
- There's one sequence per role per passage, numbered in the order the passage reads the strings. A
  run that something else interrupts carries on: narration split by a directive goes
  `_Narrative_03`, `Directive`, `_Narrative_04`.
- No gaps. When a string is removed from the middle of a run, renumber the rest.
- A single string gets no number: `RumorCreep_Narrative`, not `RumorCreep_Narrative_01`.

### Per-player letters

A bare capital letter at the end of a key means a player, and nothing else: `BlameOut2_Directive_A`
to `_E`, matching `{playerNameA}` to `{playerNameE}`. Anything else that's lettered names its noun
instead: `Directive_PlaceTile_SpotA`, not `Directive_PlaceTile_A`.

### Random pools

The strings a random draw picks from are named after the `_rnd_` let they feed, and numbered from `1`
without padding:

```text
<PassageId>_<Pool>_<N>
```

`RumorD_TownHallScene_1` to `_4` feed `{_rnd_townHallScene}`. The pool name is a word that isn't a
role word, written in PascalCase.

## Variables

### camelCase, whole words

Variable names are camelCase, built from whole words: `sabotagedBuilding1`, not `bldg1`. A descriptive
name also tells apart names that differ only in case (`creature` and `Creature`).

### Meaning, not type

A name says what the value means, not how it's stored:

- No type markers such as `txt`, `Str` or `Arr`. The full list is under `variable-type-marker` in
  `docs/module-project.md`.
- An array is a plural noun: `eliminatedPlayers`, not `elim` or `elimArr`.
- A count ends in `Count`: `playerCount`.
- A flag reads as a statement of fact: `warDeclared`, not `war`, even where it's stored as a number.
- A word that is the meaning is fine: in `playerCountText` the value *is* the count written out in
  words.

### Families

- The player letter always comes last: `confirmedA`, `agilityA`, `playerNameA`.
- Slot digits come last too: `bar1` to `bar5`.
- An input guard is its base variable followed by `_submitted`: `agilityA_submitted`.

### Types and fields

A type's name and a record's field names follow the same rules as a variable's: camelCase, whole words,
and meaning rather than type. A type is a singular noun for one value of it: `season`, `villager`, not
`seasons` or `seasonType`.

### Logic values

A string that logic assigns or compares (a faction, an outcome, a choice remembered for later) is a word
from a declared set, listed under its type's or variable's `values:`. It isn't restext: players never see
it, and it's the same in every language (see "Text in logic" in `docs/mws-format-latest.md`).

- A value is a camelCase word for what it means, not the text shown for it: `separatists`, `witchKilled`,
  not `The Separatists`.
- One capital letter is fine where the value is a letter players know something by: `A`.
- A set used by one variable is declared on that variable. A set used by several is a type.

The text shown for a value is an ordinary restext key. A [text map](#text-maps) says which key belongs to which
value.

### Next-passage variables

A variable that holds the passage to go to next is that passage's ID, case kept, followed by `_next`:
`Feverheart_next`. A second one for the same passage is `_next2`: `EssentialSalts1_next2`.

### Generated lets

The extractor generates lets for random draws (`_rnd_`) and per-player lookups (`_rpl_`). Translators
see them inside restext values, so they get descriptive names too. The prefix stays, and the rest is a
camelCase description: `{_rnd_townHallScene}`, not `{_rnd_RumorD_0}`.

### Reserved names

A variable whose name starts with `_` is a name the system shares, such as `_ProgressRound`. Never
rename one.

## Text maps

A text map is PascalCase, which tells it apart from a variable where it's read, and is named for the text it
gives: `{BuildingName[[building]]}`, `{PlayerCountWord[[playerCount]]}`. It gets no `Text` suffix, since text is all
it can give.

When one choice is shown in several ways, each way is a text map with a name that says which: `SeasonName` for
"Spring" and `SeasonInSentence` for "in the spring".

## Seed keys

```text
<PassageId>_<What>
```

A seed key starts with the ID of the passage that holds the random call. The rest is PascalCase and names what's
drawn: the random pool it picks from, or the variable it fills. `RumorD_TownHallScene` picks from
`RumorD_TownHallScene_1` to `_4`, and `RumorD_TownHallPeople` shuffles the people in the town hall.

Each random call has a key of its own. Two calls with one key don't get the same result: they take turns
drawing from it, so changing one changes the other. To use a result twice, draw it once and store it.

A call that moves to another passage takes a key with that passage's ID. Changing a seed key changes what
it draws, so it's never a mechanical change.

## What the checks enforce

These module checks enforce the parts of the convention a tool can tell apart. The passage and seed-key
checks default to `error`. The others default to `warning`, and a module raises them to `error` in its project
file once its names follow the convention.

| Check | Enforces |
|---|---|
| `passage-id-key-form` | A passage ID is a valid key. |
| `passage-file-name` | A passage's file is `<PassageId>.mws.yaml`. |
| `duplicate-seed-key` | No two random calls share a seed key. |
| `passage-key-role` | A key that starts with a passage ID's key form (the longest one that matches) follows it with a role word, unless it has a random-pool member's shape. |
| `numbered-key` | A key that ends in digits is a run member (`<PassageId>_<Role>_<NN>`) or a random-pool member (`<PassageId>_<Pool>_<N>`, unpadded). |
| `run-numbering` | A run's numbers have two digits, start at `01`, have no gaps or repeats, and follow the order its passage reads them. |
| `variable-camel-case` | A declared variable, type or field is camelCase, apart from a variable's `_next`, `_next2` and `_submitted` suffixes and reserved `_` names. A choice's value is camelCase or one capital letter. |
| `variable-type-marker` | A declared variable, type or field doesn't end in a type marker. |
| `text-map-pascal-case` | A text map's name is PascalCase. |

These parts are left to review, because a tool can't tell them apart:

- **What a passage ID says**: its segments and their order, a chain's numbers, and player letters.
- **What a seed key says.** Nothing checks that it starts with its passage's ID or names what's drawn.
- **Capital-letter suffixes.** A player `A` and a spot `A` look the same.
- **Shared-key prefixes.** There's no fixed list.
- **What a text map's name says**, a `Text` suffix included.
- **Whole words.** `townname` is valid camelCase.
- **A passage key with a misspelled stem.** `RumourCreep_Title` doesn't start with a passage ID, so it
  looks like a shared key and isn't checked.
- **Whether a random-pool member really is one.** The checks go by the key's shape, not by whether a
  `_rnd_` let draws it, and don't compare the pool name with the let's.
- **A run of one string**, which should have no number.
- **Lets and loop variables**, generated lets included. The variable checks read only the
  declarations in `_variables.yaml` and `variables/`.
- **Near-identical shared keys**, which are shared keys like any other to a tool.

A key finding names the passage its stem is the key form of, by the passage's real ID, so that
passage's `suppress:` can exempt it, for example in a passage that's never shown in play. A variable,
type or value finding is reported at its declaration, and no passage can suppress it.
