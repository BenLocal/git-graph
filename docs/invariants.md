# Invariants and counterexamples

Scope covers the paths below at baseline `8f75d1d`. The arguments are mathematical proofs of the stated models. They have not been checked by a proof assistant.

## Weekly counts

Counterexample at UTC midnight on Sunday 2026-01-04 with a sole commit on 2026-01-11 and no lower bound. The old week list was empty and clamping to [0, −1] threw. Another counterexample starts at Sunday 2026-01-04 UTC. A commit on Sunday 2026-01-11 at +01:00 was placed in the first bucket because the elapsed time between local Sundays was only 167 hours.

Assume representable Sunday dates, nonempty filtered input and no cancellation or arithmetic overflow. Sunday calendar dates differ by a multiple of seven days. Taking the earlier of the first and current Sunday makes that difference 7k for k ≥ 0. The loop emits k+1 Sundays. Every clamped index belongs to [0, k]. Each commit belongs to one email group and increments one weekly total, one contributor bucket and one local day exactly once. Summing any partition gives the filtered count. Future weeks contribute to the current week, while daily counts keep the recorded calendar day.

## Binary detection

For payload length L, inspect [0, min(L, 8000)), further truncated at the byte cap for bounded stdout. Consecutive successful reads partition [0, L). Intersection distributes over union, so checking for a zero in each intersection is equivalent to checking the entire prefix. The batch separator is outside the payload. A single short read cannot establish absence of a zero. For example, reading one nonzero byte followed by a zero in the second read used to defeat a one-read probe.

## Regression coverage

| Fixes | Executable checks and limits |
| --- | --- |
| fe4f059, ca68435 | GitRunnerTests, GitRepositoryTests vary pipe splits, caps, worktree NUL positions, conflict paths and orphan page limits. Child lifetime checks require Linux. |
| 52a6d6a, be97117 | InvariantTests varies batch fragmentation. |
| 208f1ec, 1f7e72d | ContributionHeatmapTests crosses calendar boundaries, ages and font scales. |
| dba7340, f4e17a6 | MenuThemeTests and CompareViewTests sample badge types and document size transitions. |
| f04a71c, 3931c45 | Existing GitRepositoryTests and WindowChromeTests sample link types and themes. |

This table is partial. In particular, multi-issue commits d1b1e5c and 2979cfd include resource lifetime, virtualization and input handling that need separate oracles. A passing headless test does not establish native rendering or process lifetime on other platforms.
