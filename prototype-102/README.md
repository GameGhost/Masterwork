# Prototype for Masterwork-Modules#102: how are intent changes reviewed?

Throwaway. Never merged.

`intent-review` (ModulePacker, `src/Masterwork.Authoring/Prototype102/`) loads the module before and
after a change, walks both, keeps every distinct state the walks reach (one-snapshot saves), and
renders each state on both modules under the walk's master seed and three extra ones. Differences
are grouped by passage, shown as word-level edits, and split into passages declared as changed
(`--expect`) and passages that changed without being declared.

The change reviewed is on Masterwork-Modules branch `prototype/102-intent-review`: commit 79c289f
joins Sabotage1Now's directive into whole sentences (fixing the missing space); commit 16f255f adds
two deliberate accidents (a dropped "!" in Sabotage1Now, a typo in Player1BeenSabotaged).

- `baseline-replay.txt`: today's record/replay on the intent change alone: no differences, since the
  three walks that reached Sabotage1Now all drew the branch the change doesn't touch.
- `baseline-replay-with-accidents.txt`: today's replay with the accidents: each walk stops at the
  dropped "!", and the intended edit never shows.
- `review-intent-only.md`, `review-with-accidents.md`: the prototype's reports.

    intent-review <before-module> <before-pack> <after-module> <after-pack> --expect Sabotage1Now --out report.md
