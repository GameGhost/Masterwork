# Naming convention for variables, types and restext keys

How to name a module's restext keys, variables, types and logic values, so an editor or translator can tell what a string
or value is for without tracing the logic. The naming checks (`docs/module-project.md`) enforce the
mechanical parts of it. The rest is left to review: see
[What the checks enforce](#what-the-checks-enforce).

## Restext keys

A key has one of two shapes:

- A **passage key** belongs to one passage and starts with that passage's ID, written as a key.
- A **shared key** isn't tied to one passage: it's used by several, or it names something that is.
  It starts with the string's role or the game noun it names.

### Passage keys

```text
<PassageId>_<Role>[_<Detail>]
```

The stem is the passage ID written as a key, case included, and never a description of what the
passage is about: `RumorCreep_Title`, not `TownRumor_Title`. A detail is optional and says what tells
this string apart from the passage's other strings of the same role: `RumorCreep_Click_Return`.

A key can hold only ASCII letters, digits and `_`, and can't start with a digit, so a passage ID that
breaks those rules is written in its **key form**: each other character becomes `_`, and an ID that
starts with a digit gets a `_` in front. `ATOW-Preparations` gives `ATOW_Preparations_Title`,
`Variable List CoD` gives `Variable_List_CoD_Title`, and `9Note` gives `_9Note_Narrative`. That's
how the extractor writes them. An ID that's already a valid key is its own key form.

Two passage IDs can have the same key form, such as `A_B` and `A-B`. The keys then belong to the ID
that's already written that way (`A_B`), or, when neither is (`A-B` and `A B`), to the first in
ordinal order (`A B`, since a space sorts before `-`). Give such passages IDs whose key forms differ.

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

The text shown for a value is an ordinary restext key, and each passage chooses it where it shows the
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

## What the checks enforce

Five module checks, each defaulting to `warning`, enforce the parts of the convention a tool can tell
apart. A module raises them to `error` in its project file once its names follow the convention.

| Check | Enforces |
|---|---|
| `passage-key-role` | A key that starts with a passage ID's key form (the longest one that matches) follows it with a role word, unless it has a random-pool member's shape. |
| `numbered-key` | A key that ends in digits is a run member (`<PassageId>_<Role>_<NN>`) or a random-pool member (`<PassageId>_<Pool>_<N>`, unpadded). |
| `run-numbering` | A run's numbers have two digits, start at `01`, have no gaps or repeats, and follow the order its passage reads them. |
| `variable-camel-case` | A declared variable, type or field is camelCase, apart from a variable's `_next`, `_next2` and `_submitted` suffixes and reserved `_` names. A choice's value is camelCase or one capital letter. |
| `variable-type-marker` | A declared variable, type or field doesn't end in a type marker. |

These parts are left to review, because a tool can't tell them apart:

- **Capital-letter suffixes.** A player `A` and a spot `A` look the same.
- **Shared-key prefixes.** There's no fixed list.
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
