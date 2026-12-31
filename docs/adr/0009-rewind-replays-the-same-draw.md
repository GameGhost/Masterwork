# Rewind replays the same draw; it doesn't reshuffle

Each seed key's draw comes from the session's master seed, the key, and how many times that key has drawn so far. Stepping back restores those counts with the rest of the timeline entry. So a draw undone by stepping back comes out the same the next time that key draws, even if the player plays something else first, or resumes play from an earlier point. It works like putting a card back on top of the deck, not shuffling it back in. The original Cradle app reshuffled: going back and retrying an event could give a new result.

We chose reproducibility. A rewound and replayed session shows the same results, rewind needs no draw history, and passage tests and recorded traces can pin draws by seed key. The cost: a player who steps back can find out the result of a truly random event before choosing whether to trigger it.

## Consequences

- Draws on different keys never affect each other, so cosmetic draws (alternative wording, who signs a letter) need no stream of their own to keep gameplay draws in place. Two call sites must never share a key, though. A shared key makes them share one stream, so each moves the other's draws.
- A passage that draws inline draws again on every new visit, and that is how an event gives a new result each time it's played. A result the design means to stay the same is drawn once and stored in a variable.
