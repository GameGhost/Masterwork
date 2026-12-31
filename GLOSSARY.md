# Masterwork

A companion app that plays scenario modules for a narrative board game, plus the format and tools those modules are built with.

## Language

### Languages

**UI language**:
The language of the app's own screens, separate from any module's content. Labelled "App Language" in Settings on the main menu.
_Avoid_: app language, locale (on its own)

**Text language**:
The language a playthrough's module text is shown in. It is fixed for the whole playthrough. Chosen on the New Game screen, preselected by "Preferred Module Language" in Settings (default "Same as app"), so the voice language's "Same as module" means the text language.
_Avoid_: content language, module language, display language

**Voice language**:
The language of a module's spoken narration, or None. It never applies to music or sound effects.
_Avoid_: audio language

**Voice track**:
One reader's (or one generated voice's) recordings of a module's narration in a single voice language. It may cover only some of the narrated passages.
_Avoid_: voice, narrator, reading, VO set

**Voice pack**:
An optional package that adds voice tracks to one specific module. The module doesn't depend on it.
_Avoid_: audio pack, VO module, narration pack

**Asset pack**:
A package of shared content (styles, fonts, images, music, effects) that modules depend on by exact version.
_Avoid_: common assets, shared module

### Passage structure

**Hub**:
A passage the players come back to between events, which offers what they can do next.
_Avoid_: menu, home

**Path**:
One of the alternative routes a scenario can take through one part of it. A playthrough follows one path.
_Avoid_: branch, track (that's a board track)

**Chain**:
Passages played one after another for a single event.
_Avoid_: sequence, flow

**One-time popup**:
A popup that shows itself the first time players reach a passage, and not when they come back to it. Stepping back to that first arrival shows it again.
_Avoid_: setup popup (that's a layout), auto popup, first-visit popup

### Module data

**Variable path**:
What an `assign` or `input` writes to when it isn't a whole variable: one field, item or entry inside a session variable, such as `harvest[currentSeason]`.
_Avoid_: path (on its own, where a scenario's paths could be meant), field path

### Module text

**Passage key**:
A restext key for a string that belongs to one passage. It starts with that passage's ID.
_Avoid_: local key, numbered key

**Shared key**:
A restext key for a string used by several passages. It starts with the string's role.
_Avoid_: common key, global key

**Run**:
Consecutive strings in one passage that have the same role and are read in order, such as narration paragraphs or a list of rules. Only a run's keys are numbered.
_Avoid_: block, sequence, group

**Rename map**:
One batch of renames, from old names of passages, variables, restext keys, types, record fields, choice values and text maps to new ones, applied to every module together and kept afterwards. An entry can also delete a passage, variable, key or text map that nothing uses. Within a module, each old name has exactly one new name, so the map also reads backwards, from a current name to the one in the original script. A variable or passage that means different things in different modules can get a different new name in each.
_Avoid_: rename event, rename list, alias table

**Naming vocabulary**:
The word choices every rename map follows: how each game noun is spelled in a name, and recurring choices such as which suffix marks a count. It grows as names are drafted.
_Avoid_: term base (that's translation's), dictionary, style guide

### Module values

**Choice value**:
One of a fixed set of words a variable can hold, such as which faction won. It is the same in every language and players never see it: a passage chooses the text to show for it.
_Avoid_: enum (that's code's), option, key, label

**Text map**:
The text shown for each value of a choice, a number or a yes/no, declared once for the module. Players never change it and saves never hold it, so it's always in the current text language.
_Avoid_: text mapping, lookup, map (on its own, that's a variable)

### Playthrough

**Timeline entry**:
A point in a playthrough the players can step back to, shown with a label in the timeline on the pause bar. Not every screen is one: screens inside a chain belong to the chain's first entry.
_Avoid_: snapshot (that's the format's field and the engine's record), bookmark, undo point, history step

### Saves

**Save metadata**:
The values shown with a save in the saves list, captured when the save is written and never re-evaluated. It is either well-known metadata or module metadata.
_Avoid_: save info, save details, save summary

**Well-known metadata**:
Save metadata the app records for every module: the save's name (optional, set by the player), date, passage, module and language.
_Avoid_: built-in metadata, engine metadata

**Module metadata**:
Save metadata a module declares in its manifest, such as the town's name or the current generation.
_Avoid_: custom metadata, save fields

**Blocked save**:
A save made by a module or app version older than the oldest one the module or the app still reads. It stays in the saves list, where it can be exported and deleted but not resumed.
_Avoid_: incompatible save, expired save, broken save

### Verifying content

**Trace**:
Recorded playthroughs of a module: for each seeded walk, each choice made and what was shown and stored after each one, plus every passage shown once on its own. A trace recorded before a content change and replayed after it shows whether the change altered what a player sees.
_Avoid_: snapshot (that's the timeline's), log, golden file

**Mechanical change**:
A change to a module's content that no player can see, such as renaming a passage or deleting one no game can reach. A trace replays identically across it, which is how it is checked. It is always committed apart from changes players can see.
_Avoid_: refactor, no-op change, cosmetic change

**Passage test**:
A scripted check of a module's logic: it sets up the state and the outcome of each random draw it cares about, plays one or more passages by taking the links and popups they show, and checks what is shown and stored along the way. It runs in every language the module ships.
_Avoid_: unit test, walkthrough, scenario test

**Passage capture**:
Screenshots of one passage in a chosen state, taken in the real app in every language the module ships and at a phone and a desktop size, for a person to look through. Each module lists the passages worth capturing.
_Avoid_: snapshot (that's the timeline's), visual test, golden image

**Play check**:
Playing modules through automatically, by their passage tests and by random walks in every language, to show that nothing fails and no screen is a dead end.
_Avoid_: smoke test, soak test, fuzzing

**Dead end**:
A screen with no way forward that isn't an ending.
_Avoid_: stuck screen, softlock

**Module check**:
One rule run over a module's source, such as "numbered keys only in runs". The module turns each check on and gives it a severity. A passage can suppress named checks for itself.
_Avoid_: analyzer, lint, rule

**Project file**:
A module's design-time configuration, such as which module checks it runs, kept with its source and never packed.
_Avoid_: module config, settings file

**Module note**:
A markdown file kept with a module's source for its designers, about the module or about one passage, and not packed unless asked for.
_Avoid_: authors' note (that's an original passage in the Cradle scripts), comment, documentation

### Translation

**Reconciliation**:
The one-time import that pairs an official scenario's translated script with the current English keys and produces that language's starting text.
_Avoid_: merge, re-extraction, sync

**String origin**:
Where a translated string came from: the official script (`official`), official text the agent corrected or rewrote (`official, revised`), Unity app text the agent revised (`unity, revised`), or the agent alone (`agent`).
_Avoid_: source, provenance (that's licensing)

**Term base**:
The agreed renderings of the game's terms in one language: the shared terms plus each scenario's own terms.
_Avoid_: glossary, terminology, term list

**Shared terms**:
The part of a term base common to every scenario: the game's own vocabulary, taken from the publisher's edition in that language where there is one.
_Avoid_: game term list, common terms

**Scenario terms**:
The part of a term base belonging to one scenario: its card, place and character names, mined from its existing translation.
_Avoid_: term list, scenario glossary
