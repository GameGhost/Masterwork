# Session variables hold no localized text

A session variable holds only values that mean the same in every language: numbers, booleans, words from a fixed set that players never see (`"separatists"`), and text the players typed. A passage that shows such a word turns it into restext where it's shown, with a ternary or `switch`, usually through a `let`. Until now, modules stored the text itself (`"restext://Faction_Separatists"`), so a variable held English in an English session and French in a French one, and logic worked only within one language.

This is a rule of the module format, for every module and not only the My Father's Work ones. The tools enforce it: the `stored-text` module check is an error by default, so packing stops. The engine doesn't. A module that breaks the rule still plays correctly in one language, so refusing to load it would only hurt players, and an author can lower the check in the project file.

## Considered options

- **Keep storing text, and compare by key.** This is what `compare-by-key` enforced. Stored values still belong to one language, and the check would report the new words themselves, since many (`biology`, `good`) equal a displayed string. `stored-text` replaces it.
- **Map each value to its restext key on the variable's declaration.** Rejected, and partly reversed by the amendment below. Every assignment and display site would depend on a separate table staying in step, and one key per value doesn't fit every sentence: French often needs a different article, case or plural.

## Consequences

- A passage that shows a value converts it with a text map, or with a `let` when its sentence needs a form of its own (see the amendment).
- A variable's allowed words are declared with it, because a mistyped word fails silently, where a mistyped restext key gives a load warning.
- Changing the text language during a playthrough becomes possible, but isn't built. Timeline labels and cached renders still hold text in the language they were made in.

## Amendment, December 2026: text maps

A module can declare a **text map**: the text for each value of a choice, an int or a bool ([#109](https://github.com/GameGhost/Masterwork/issues/109)). This ADR first kept the conversion in each passage on purpose, so that a sentence could use its own form of the text. Once the modules were converted, the same few conversions were repeated about 240 times, and the common ones used the same text in every passage. The French translation had fitted its sentences to the words instead.

The rule itself doesn't change: a session variable still holds no localized text, and a text map is neither a variable nor saved. The two objections above are met this way:

- **One text per value doesn't fit every sentence.** A text map belongs to the module, not to a type or variable, so a value can have several, and a passage picks one with a conditional or still uses a `let`. Plural and gender rules aren't built in.
- **A separate table can fall out of step.** The module checks report a value with no text.

A text map is read with double brackets, `[[ ]]`, so that it never looks like a variable's map, which is read with single ones. `<key>` was rejected because it can't be told from a comparison, and `#key` because `#` can start a YAML comment.
