using GitGraph.Core.Stats;

namespace GitGraph.Core.Tests;

public sealed class InvariantTests
{
    [Fact]
    public void Calendar_weeks_conserve_counts_across_offsets_and_clock_skew()
    {
        var sunday = new DateTime(2026, 1, 4);
        var now = new DateTimeOffset(sunday.AddDays(14), TimeSpan.Zero);
        foreach (var offset in Enumerable.Range(-12, 27))
            foreach (var day in Enumerable.Range(0, 29))
            {
                var when = new DateTimeOffset(sunday.AddDays(day), TimeSpan.FromHours(offset));
                var commit = new CommitStat("a", "A", "a@x", when, 1, 0);
                var report = ContributorStats.Build([commit], null, now);
                Assert.Equal(Math.Max(1, 3 - day / 7), report.Weeks.Count);
                Assert.Equal(1, report.WeeklyCommits[0]);
                var pair = ContributorStats.Build([commit, commit with { Hash = "b", When = new(sunday, TimeSpan.Zero) }], null, now);
                var expected = new[] { 1, 0, 0 };
                expected[Math.Min(2, day / 7)]++;
                Assert.Equal(expected, pair.WeeklyCommits);
                Assert.Equal(expected, Assert.Single(pair.Contributors).WeeklyCommits);
                Assert.Equal(pair.TotalCommits, pair.DailyCommits.Values.Sum());
            }
    }

    [Fact]
    public async Task Binary_classification_is_independent_of_batch_read_boundaries()
    {
        using var batch = new MemoryStream();
        var expected = new HashSet<string>();
        foreach (var position in new[] { 0, 1, 63, 7998, 7999, 8000, 8001, 65536 })
        {
            var hash = $"blob{position}";
            batch.Write(System.Text.Encoding.ASCII.GetBytes($"{hash} blob {position + 1}\n"));
            batch.Write(Enumerable.Repeat((byte)'x', position).ToArray());
            batch.Write("\0\n"u8);
            if (position < 8000) expected.Add(hash);
        }
        foreach (var chunk in new[] { 1, 2, 13, 512, 7999, 8000, 8192, 65536 })
        {
            using var stream = new FragmentedStream(batch.ToArray(), chunk);
            Assert.Equal(expected.Order(), (await LanguageStats.ReadBinaryBlobsAsync(stream)).Order());
        }
    }

    private sealed class FragmentedStream(byte[] data, int chunk) : MemoryStream(data)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
            => base.ReadAsync(buffer[..Math.Min(chunk, buffer.Length)], ct);
    }
}
