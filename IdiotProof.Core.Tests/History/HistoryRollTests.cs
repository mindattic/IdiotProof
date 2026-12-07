using IdiotProof.Core.Evidence;
using IdiotProof.Core.History;
using IdiotProof.DataFeeds;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace IdiotProof.Core.Tests.History;

/// <summary>IP-T793: the rolling window's date math, the gapper test that earns minute bars, and which days a run fills.</summary>
[TestFixture]
public class HistoryRollWindowTests
{
    [Test]
    public void Window_IsYearsBeforeTodayThroughYesterday()
    {
        var (cutoff, through) = HistoryRollService.Window(new DateOnly(2026, 12, 7), 5);
        Assert.Multiple(() =>
        {
            Assert.That(cutoff, Is.EqualTo(new DateOnly(2021, 12, 7)));
            Assert.That(through, Is.EqualTo(new DateOnly(2026, 12, 6)));
        });
    }

    [Test]
    public void Window_OnALeapDay_ClampsToFebruaryTwentyEighth()
    {
        var (cutoff, _) = HistoryRollService.Window(new DateOnly(2028, 2, 29), 5);
        Assert.That(cutoff, Is.EqualTo(new DateOnly(2023, 2, 28)));
    }

    [Test]
    public void CutoffUtc_IsEtMidnight()
    {
        Assert.Multiple(() =>
        {
            Assert.That(HistoryRollService.CutoffUtc(new DateOnly(2021, 12, 7)), Is.EqualTo(new DateTime(2021, 12, 7, 5, 0, 0)), "EST");
            Assert.That(HistoryRollService.CutoffUtc(new DateOnly(2021, 7, 7)), Is.EqualTo(new DateTime(2021, 7, 7, 4, 0, 0)), "EDT");
        });
    }

    [Test]
    public void DaysToFill_StartsAfterTheNewestHeldDay_TradingDaysOnly_Capped()
    {
        var cutoff = new DateOnly(2021, 12, 7);
        var through = new DateOnly(2026, 12, 6); // a Sunday
        var days = HistoryRollService.DaysToFill(new DateOnly(2026, 11, 20), cutoff, through, 60);
        var capped = HistoryRollService.DaysToFill(new DateOnly(2026, 11, 20), cutoff, through, 3);
        var none = HistoryRollService.DaysToFill(new DateOnly(2026, 12, 4), cutoff, through, 60);
        Assert.Multiple(() =>
        {
            Assert.That(days[0], Is.EqualTo(new DateOnly(2026, 11, 23)), "the Monday after the newest held Friday");
            Assert.That(days[^1], Is.EqualTo(new DateOnly(2026, 12, 4)));
            Assert.That(days, Does.Not.Contain(new DateOnly(2026, 11, 26)), "Thanksgiving");
            Assert.That(days.All(MarketCalendar.IsTradingDay));
            Assert.That(capped, Is.EqualTo(days.Take(3)), "the oldest days first, so the next run resumes");
            Assert.That(none, Is.Empty, "already through the last session");
        });
    }

    [Test]
    public void DaysToFill_WithNothingHeld_StartsAtTheCutoff()
    {
        var days = HistoryRollService.DaysToFill(null, new DateOnly(2021, 12, 7), new DateOnly(2026, 12, 6), 2);
        Assert.That(days, Is.EqualTo(new[] { new DateOnly(2021, 12, 7), new DateOnly(2021, 12, 8) }));
    }

    [Test]
    public void IsGapper_ComparesTheHighToThePriorClose_SplitAware()
    {
        Assert.Multiple(() =>
        {
            Assert.That(HistoryRollService.IsGapper(1.20m, 1.00m, 20m), Is.True);
            Assert.That(HistoryRollService.IsGapper(1.19m, 1.00m, 20m), Is.False);
            Assert.That(HistoryRollService.IsGapper(12.00m, 1.00m, 20m, splitOld: 10m, splitNew: 1m), Is.False, "a 1-for-10 reverse split is not a gap");
            Assert.That(HistoryRollService.IsGapper(12.00m, 1.00m, 20m, splitOld: 1m, splitNew: 1m), Is.True);
            Assert.That(HistoryRollService.IsGapper(5m, 0m, 20m), Is.False, "no prior close");
        });
    }
}

/// <summary>IP-T793 against a real SQL Server (opt-in through TestSqlServer): a dry run counts what the trim would delete and changes nothing; a real trim deletes and clips.</summary>
[TestFixture]
[Category(TestSqlServer.Category)]
[NonParallelizable]
public class HistoryRollDatabaseTests
{
    private HistoryDatabase db = null!;
    private string name = "";

    [SetUp]
    public async Task SetUp()
    {
        TestSqlServer.Require();
        name = TestSqlServer.NewDatabaseName("IdiotProof_History_Roll_Test");
        db = new HistoryDatabase(TestSqlServer.ConnectionStringFor(name, connectTimeoutSeconds: 3));
        await db.EnsureSchemaAsync(CancellationToken.None);
        await ExecAsync("""
            INSERT dbo.DailyBars VALUES ('ABC', '2021-12-06', 1, 1, 1, 1, 100, 'sip'), ('ABC', '2021-12-07', 1, 1, 1, 1, 100, 'sip');
            INSERT dbo.MinuteBars VALUES ('ABC', '2021-12-07 04:59:00', 1, 1, 1, 1, 10, 1, 1, 'sip'), ('ABC', '2021-12-07 05:00:00', 1, 1, 1, 1, 10, 1, 1, 'sip');
            INSERT dbo.Coverage VALUES ('ABC', '1Min', '2021-12-06', 1, SYSUTCDATETIME()), ('ABC', '1Min', '2021-12-07', 1, SYSUTCDATETIME());
            INSERT dbo.CoverageRanges VALUES ('ABC', '1Day', '2021-01-01', '2021-06-30', 1, SYSUTCDATETIME(), NULL), ('ABC', '1Day', '2021-07-01', '2026-11-20', 1, SYSUTCDATETIME(), NULL);
            INSERT dbo.Splits VALUES ('ABC', '2021-01-04', 1, 2, 'alpaca');
            INSERT dbo.BackfillJobs (Symbol, Reason, FromEt, ToEt, Status, RequestedUtc) VALUES ('ABC', 'old', '2020-01-01', '2021-01-01', 'done', SYSUTCDATETIME()), ('XYZ', 'old', '2020-01-01', '2021-01-01', 'pending', SYSUTCDATETIME());
            """);
    }

    [TearDown]
    public async Task TearDown()
    {
        if (!TestSqlServer.IsConfigured || name.Length == 0) return;
        try { await TestSqlServer.DropDatabaseAsync(name); }
        catch (SqlException) { }
    }

    private async Task ExecAsync(string sql)
    {
        await using var c = await db.OpenAsync(CancellationToken.None);
        await using var q = new SqlCommand(sql, c);
        await q.ExecuteNonQueryAsync();
    }

    private async Task<long> CountAsync(string table)
    {
        await using var c = await db.OpenAsync(CancellationToken.None);
        await using var q = new SqlCommand($"SELECT COUNT_BIG(*) FROM dbo.{table}", c);
        return (long)(await q.ExecuteScalarAsync())!;
    }

    private HistoryRollService Service()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 7, 17, 0, 0, TimeSpan.Zero));
        var backfill = new HistoryBackfillService(db, new MockDataFeed(), null!, clock, NullLogger<HistoryBackfillService>.Instance);
        return new HistoryRollService(db, backfill, new MockDataFeed(), clock, NullLogger<HistoryRollService>.Instance) { DeleteBatch = 1 };
    }

    private static long Rows(HistoryRollResult r, string table) => r.Trimmed.Single(t => t.Table == table).Rows;

    [Test]
    public async Task DryRun_CountsWhatWouldGo_AndChangesNothing()
    {
        var r = await Service().RunAsync(new HistoryRollRequest(DryRun: true), CancellationToken.None);
        long daily = await CountAsync("DailyBars"), minute = await CountAsync("MinuteBars"), ranges = await CountAsync("CoverageRanges");
        Assert.Multiple(() =>
        {
            Assert.That(r.DryRun, Is.True);
            Assert.That(r.Cutoff, Is.EqualTo(new DateOnly(2021, 12, 7)));
            Assert.That(Rows(r, "DailyBars"), Is.EqualTo(1));
            Assert.That(Rows(r, "MinuteBars"), Is.EqualTo(1), "04:59 UTC is before ET midnight");
            Assert.That(Rows(r, "Coverage"), Is.EqualTo(1));
            Assert.That(Rows(r, "CoverageRanges"), Is.EqualTo(1));
            Assert.That(Rows(r, "CoverageRanges clipped"), Is.EqualTo(1));
            Assert.That(Rows(r, "Splits"), Is.EqualTo(1));
            Assert.That(Rows(r, "BackfillJobs"), Is.EqualTo(1), "a pending job is left alone");
            Assert.That(r.DaysFilled, Is.Not.Empty, "nothing newer than the seeded 2021 bars is held");
            Assert.That(daily, Is.EqualTo(2));
            Assert.That(minute, Is.EqualTo(2));
            Assert.That(ranges, Is.EqualTo(2));
        });
    }

    [Test]
    public async Task Trim_DeletesInBatches_AndClipsStraddlingRanges()
    {
        var trimmed = await Service().TrimAsync(new DateOnly(2021, 12, 7), dryRun: false, CancellationToken.None);
        await using var c = await db.OpenAsync(CancellationToken.None);
        await using var q = new SqlCommand("SELECT MIN(FromEt) FROM dbo.CoverageRanges", c);
        var from = DateOnly.FromDateTime((DateTime)(await q.ExecuteScalarAsync())!);
        long daily = await CountAsync("DailyBars"), minute = await CountAsync("MinuteBars"), splits = await CountAsync("Splits"),
            ranges = await CountAsync("CoverageRanges"), jobs = await CountAsync("BackfillJobs");
        Assert.Multiple(() =>
        {
            Assert.That(trimmed.Single(t => t.Table == "MinuteBars").Rows, Is.EqualTo(1));
            Assert.That(daily, Is.EqualTo(1));
            Assert.That(minute, Is.EqualTo(1));
            Assert.That(splits, Is.Zero);
            Assert.That(ranges, Is.EqualTo(1));
            Assert.That(from, Is.EqualTo(new DateOnly(2021, 12, 7)));
            Assert.That(jobs, Is.EqualTo(1));
        });
    }
}
