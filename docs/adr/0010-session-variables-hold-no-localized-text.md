# Session variables hold no localized text

A session variable holds only values that mean the same in every language: numbers, booleans, words from a fixed set that players never see (`"separatists"`), and text the players typed. A passage that shows such a word turns it into restext where it's shown, with a ternary or `switch`, usually through a `let`. Until now, modules stored the text itself (`"restext://Faction_Separatists"`), so a variable held English in an English session and French in a French one, and logic worked only within one language.

This is a rule of the module format, for every module and not only the My Father's Work ones. The tools enforce it: the `stored-text` module check is an error by default, so packing stops. The engine doesn't. A module that breaks the rule still plays correctly in one language, so refusing to load it would only hurt players, and an author can lower the check in the project file.

## Considered options

- **Keep storing text, and compare by key.** This is what `compare-by-key` enforced. Stored values still belong to one language, and the check would report the new words themselves, since many (`biology`, `good`) equal a displayed string. `stored-text` replaces it.
- **Map each value to its restext key on the variable's declaration.** Rejected. Every assignment and display site would depend on a separate table staying in step, and one key per value doesn't fit every sentence: French often needs a different article, case or plural.

## Consequences

- The same conversion is repeated in each passage that shows a value. That's deliberate: it's local, and each passage can pick the form its sentence needs.
- A variable's allowed words are declared with it, because a mistyped word fails silently, where a mistyped restext key gives a load warning.
- Changing the text language during a playthrough becomes possible, but isn't built. Timeline labels and cached renders still hold text in the language they were made in.
