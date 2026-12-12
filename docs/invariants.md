# Invariants and counterexamples

Scope covers the paths below at baseline `8f75d1d`. The arguments are mathematical proofs of the stated models. They have not been checked by a proof assistant.

## Fuzzy search

For a fixed text and query, let E(i, s) be the earliest position matching query character i strictly after s, with infinity for a miss. Matching uses the same invariant lowercase comparison as `FuzzyMatch`. E is monotone in s because increasing s only removes candidates. Define E(i, infinity) = infinity.

For each matching start a, put P(0, a) = a and P(i+1, a) = E(i+1, P(i, a)). If a ≤ b then P(0, a) ≤ P(0, b). Monotonicity of E preserves this inequality at every step by induction. Thus if P reaches infinity for a, every later start also fails. Stopping at this first failed alignment preserves the set of successful scores and their maximum. Prefix and exact bonuses depend only on the inputs. The empty query returns before the loop.

For text consisting of n copies of a and query az, the original scans n + (n−1) + … + 2 positions. The new loop scans n. Successful alignments can still take quadratic time, for example when the last character is z. `InvariantTests` checks all strings of length 0–6 and queries of length 0–3 over a, A and underscore against an independent enumeration of starts.

## Weekly counts

Counterexample at UTC midnight on Sunday 2026-01-04 with a sole commit on 2026-01-11 and no lower bound. The old week list was empty and clamping to [0, −1] threw. Another counterexample starts at Sunday 2026-01-04 UTC. A commit on Sunday 2026-01-11 at +01:00 was placed in the first bucket because the elapsed time between local Sundays was only 167 hours.

Assume representable Sunday dates, nonempty filtered input and no cancellation or arithmetic overflow. Sunday calendar dates differ by a multiple of seven days. Taking the earlier of the first and current Sunday makes that difference 7k for k ≥ 0. The loop emits k+1 Sundays. Every clamped index belongs to [0, k]. Each commit belongs to one email group and increments one weekly total, one contributor bucket and one local day exactly once. Summing any partition gives the filtered count. Future weeks contribute to the current week, while daily counts keep the recorded calendar day.

## Binary detection

For payload length L, inspect [0, min(L, 8000)), further truncated at the byte cap for bounded stdout. Consecutive successful reads partition [0, L). Intersection distributes over union, so checking for a zero in each intersection is equivalent to checking the entire prefix. The batch separator is outside the payload. A single short read cannot establish absence of a zero. For example, reading one nonzero byte followed by a zero in the second read used to defeat a one-read probe.

## Regression coverage

| Fixes | Executable checks and limits |
| --- | --- |
| fe4f059, ca68435 | GitRunnerTests, GitRepositoryTests vary pipe splits, caps, worktree NUL positions, conflict paths and orphan page limits. Child lifetime checks require Linux. |
| 52a6d6a, be97117 | InvariantTests varies batch fragmentation. IndexSyncTests crosses tracked and untracked paths, Git and plain folders, and NUL positions. |
| 208f1ec, 1f7e72d | ContributionHeatmapTests crosses calendar boundaries, ages and font scales. |
| dba7340, f4e17a6 | MenuThemeTests and CompareViewTests sample badge types and document size transitions. |
| f04a71c, 3931c45 | Existing GitRepositoryTests and WindowChromeTests sample link types and themes. |

This table is partial. In particular, multi-issue commits d1b1e5c and 2979cfd include resource lifetime, virtualization and input handling that need separate oracles. A passing headless test does not establish native rendering or process lifetime on other platforms.

## Reproduce the fuzzy search microbenchmark

From the repository root on a machine with .NET 10, run the same harness on both sources. It reports median nanoseconds per call over seven batches after two warmups. The last column consumes the results and should agree across versions. The repeated-character case is adversarial. The short strings are controls. This does not measure UI latency.

```sh
work=$(mktemp -d)
dotnet new console --framework net10.0 --output "$work"
cat > "$work/Program.cs" <<'CS'
using GitGraph.Core.Navigation;
using System.Diagnostics;

foreach (var (query, text, count) in new[] {
    ("az", new string('a', 2048), 100),
    ("gg", "GitGraph.Core", 1000000),
    ("zz", "GitGraph.Core", 1000000) })
{
    long sum = 0;
    var samples = new List<double>();
    for (var batch = 0; batch < 9; batch++)
    {
        var timer = Stopwatch.StartNew();
        for (var i = 0; i < count; i++) sum += FuzzyMatch.Score(query, text) ?? -1;
        samples.Add(timer.Elapsed.TotalNanoseconds / count);
    }
    Console.WriteLine($"{query} {samples.Skip(2).Order().ElementAt(3)} ns {sum}");
}
CS
source_file=src/GitGraph.Core/Navigation/FuzzyMatch.cs
git show "8f75d1d:$source_file" > "$work/FuzzyMatch.cs"
DOTNET_TieredCompilation=0 dotnet run -c Release --project "$work"
cp "$source_file" "$work/FuzzyMatch.cs"
DOTNET_TieredCompilation=0 dotnet run -c Release --project "$work"
```
