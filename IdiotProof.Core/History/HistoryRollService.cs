using System.Data;
using System.Net;
using IdiotProof.Core.Evidence;
using IdiotProof.Core.Research.Gappers;
using IdiotProof.DataFeeds;
using IdiotProof.Models;
using IdiotProof.Scripting;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;

namespace IdiotProof.Core.History;

/// <summary>What one roll asked for: the window in years, the catch-up cap, the gapper threshold that earns minute bars, and whether to only count.</summary>
public sealed record HistoryRollRequest(int Years = HistoryRollService.DefaultYears, int MaxDays = HistoryRollService.DefaultMaxDays,
    decimal GapPct = HistoryRollService.DefaultGapPct, bool DryRun = false);

/// <summary>Rows one trim deleted (or, dry, would delete) from a table.</summary>
public sealed record HistoryTrimCount(string Table, long Rows);

/// <summary>What one roll did (or, dry, would trim): rows per table, the days filled, the calls made, and notes.</summary>
public sealed record HistoryRollResult(DateOnly Cutoff, DateOnly Through, bool DryRun, IReadOnlyList<HistoryTrimCount> Trimmed, int Requeued,
    IReadOnlyList<DateOnly> DaysFilled, int Symbols, int DailyBars, int Gappers, int MinuteBars, int NewsItems, int NewsDays,
    ReferenceTopUpResult? Reference, int Calls, IReadOnlyList<string> Notes)
{
    public string Summary =>
        $"history roll {(DryRun ? "(dry run) " : "")}window {Cutoff:yyyy-MM-dd}..{Through:yyyy-MM-dd}: trimmed {Trimmed.Sum(t => t.Rows):N0} rows" +
        $" ({string.Join(", ", Trimmed.Where(t => t.Rows > 0).Select(t => $"{t.Table} {t.Rows:N0}"))}); {DaysFilled.Count} days filled" +
        $" ({Symbols:N0} symbols, {DailyBars:N0} daily bars, {Gappers} gappers, {MinuteBars:N0} minute bars, {NewsItems:N0} news over {NewsDays} days" +
        $"{(Reference is null ? "" : $", {Reference.Splits} splits, {Reference.Filings} filings")}); {Calls:N0} calls; {Requeued} stale jobs requeued";
}

/// <summary>
/// Keeps the permanent history a rolling window (IP-T793): the latest <see cref="DefaultYears"/> years through yesterday,
/// everything older dropped, everything missing filled. Daily bars are pulled market-wide (100 symbols a request) for
/// every symbol already held; 1-minute extended-hours bars only where a cause analysis needs them (each new gapper's
/// day and the session before it); news market-wide day by day; splits and filings through the nightly reference pass.
/// Every step is idempotent and resumes where the last run stopped.
/// </summary>
public sealed class HistoryRollService(
    HistoryDatabase history,
    HistoryBackfillService backfill,
    IMarketDataFeed feed,
    TimeProvider time,
    ILogger<HistoryRollService> log,
    ISplitSource? splits = null,
    IdiotProof.Core.Services.AlpacaNewsService? news = null)
{
    public const int DefaultYears = 5;
    public const int DefaultMaxDays = 60;
    public const decimal DefaultGapPct = 20m;

    /// <summary>Rows per delete statement, so a trim never holds one huge transaction on the columnstore.</summary>
    public int DeleteBatch { get; init; } = 500_000;

    /// <summary>Data API requests per minute for the market-wide daily pull.</summary>
    public int RequestsPerMinute { get; init; } = 180;

    /// <summary>Trading days before yesterday that the minute step always re-checks, so a run cut short resumes its gappers.</summary>
    public int MinuteLookbackDays { get; init; } = 5;

    /// <summary>The window [today - years, yesterday] in ET. Pure.</summary>
    public static (DateOnly Cutoff, DateOnly Through) Window(DateOnly todayEt, int years) => (todayEt.AddYears(-years), todayEt.AddDays(-1));

    /// <summary>The cutoff day's ET midnight in UTC, the bound for UTC-stamped rows (minute bars, news). Pure.</summary>
    public static DateTime CutoffUtc(DateOnly cutoff) => FileBackedBarStore.EtToUtc(cutoff, TimeOnly.MinValue);

    /// <summary>The trading days after the newest held day through <paramref name="through"/> (from the cutoff when nothing is held), the oldest <paramref name="maxDays"/> of them. Pure.</summary>
    public static List<DateOnly> DaysToFill(DateOnly? newestHeld, DateOnly cutoff, DateOnly through, int maxDays)
    {
        var from = newestHeld is { } n && n >= cutoff ? n.AddDays(1) : cutoff;
        return MarketCalendar.TradingDays(from, through).Take(Math.Max(0, maxDays)).ToList();
    }

    /// <summary>Whether a day's high is at least <paramref name="gapPct"/>% over the prior close, the prior close moved onto the day's share basis when a split went ex between them. Pure.</summary>
    public static bool IsGapper(decimal high, decimal priorClose, decimal gapPct, decimal splitOld = 1m, decimal splitNew = 1m)
    {
        if (priorClose <= 0 || splitOld <= 0 || splitNew <= 0) return false;
        return high >= priorClose * splitOld / splitNew * (1 + gapPct / 100m);
    }

    private DateOnly TodayEt => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(time.GetUtcNow().UtcDateTime, MarketTime.Eastern));

    public async Task<HistoryRollResult> RunAsync(HistoryRollRequest req, CancellationToken ct)
    {
        var (cutoff, through) = Window(TodayEt, req.Years);
        var notes = new List<string>();
        await history.EnsureSchemaAsync(ct).ConfigureAwait(false);
        var trimmed = await TrimAsync(cutoff, req.DryRun, ct).ConfigureAwait(false);

        await using var c = await history.OpenAsync(ct).ConfigureAwait(false);
        var newest = await ScalarDateAsync(c, NewestFullDaySql, ct).ConfigureAwait(false);
        var days = DaysToFill(newest, cutoff, through, req.MaxDays);
        if (req.DryRun)
        {
            notes.Add(days.Count == 0 ? "daily bars: up to date" : $"daily bars: would fill {days.Count} trading days {days[0]:yyyy-MM-dd}..{days[^1]:yyyy-MM-dd}");
            return new(cutoff, through, true, trimmed, 0, days, 0, 0, 0, 0, 0, 0, null, 0, notes);
        }

        var requeued = await backfill.RequeueStaleAsync(TimeSpan.FromHours(6), ct).ConfigureAwait(false);
        int calls = 0, dailyBars = 0, symbolCount = 0;
        if (days.Count > 0)
        {
            if (MarketFeedAlpaca(feed) is { } alpaca)
            {
                var symbols = await SymbolsAsync(c, ct).ConfigureAwait(false);
                symbolCount = symbols.Count;
                (calls, dailyBars) = await FillDailyAsync(alpaca, symbols, days[0], days[^1], ct).ConfigureAwait(false);
            }
            else
            {
                notes.Add("daily bars: no Alpaca feed (mock or no keys); nothing filled");
                days = [];
            }
        }

        var minuteFrom = MarketCalendar.PriorTradingDays(through.AddDays(1), MinuteLookbackDays).Min();
        if (days.Count > 0 && days[0] < minuteFrom) minuteFrom = days[0];
        var (gappers, minuteBars) = await FillGapperMinutesAsync(c, minuteFrom, through, req.GapPct, notes, ct).ConfigureAwait(false);
        var (newsItems, newsDays) = await FillNewsAsync(c, cutoff, through, req.MaxDays, notes, ct).ConfigureAwait(false);

        ReferenceTopUpResult? reference = null;
        try { reference = await backfill.TopUpReferenceAsync(Math.Max(1, req.MaxDays), ct).ConfigureAwait(false); }
        catch (Exception ex) when (ex is not OperationCanceledException) { notes.Add("reference: " + ex.Message); }
        if (reference is not null) notes.AddRange(reference.Notes.Select(n => "reference " + n));

        var result = new HistoryRollResult(cutoff, through, false, trimmed, requeued, days, symbolCount, dailyBars, gappers, minuteBars, newsItems, newsDays, reference, calls, notes);
        log.LogInformation("{Summary}", result.Summary);
        return result;
    }

    private static AlpacaDataFeed? MarketFeedAlpaca(IMarketDataFeed f) =>
        f is SwitchableMarketDataFeed s ? s.Feeds.Values.OfType<AlpacaDataFeed>().FirstOrDefault() : f as AlpacaDataFeed;

    // ── a. trim ───────────────────────────────────────────────────────────

    /// <summary>The trim, table by table: the predicate that selects rows older than the cutoff (@c a date, @u its ET midnight in UTC).</summary>
    private static readonly (string Table, string From)[] TrimTargets =
    [
        ("MinuteBars", "dbo.MinuteBars WHERE StartUtc < @u"),
        ("DailyBars", "dbo.DailyBars WHERE DateEt < @c"),
        ("Coverage", "dbo.Coverage WHERE DateEt < @c"),
        ("NewsSymbols", "dbo.NewsSymbols WHERE NewsId IN (SELECT Id FROM dbo.News WHERE PublishedUtc < @u)"),
        ("News", "dbo.News WHERE PublishedUtc < @u"),
        ("Filings", "dbo.Filings WHERE FiledDate < @c"),
        ("Splits", "dbo.Splits WHERE ExDate < @c"),
        ("CoverageRanges", "dbo.CoverageRanges WHERE ToEt < @c"),
        ("BackfillJobs", "dbo.BackfillJobs WHERE Status IN ('done', 'failed') AND ToEt < @c"),
    ];

    /// <summary>Delete (or, dry, count) everything older than the cutoff, in batches, then clip ranges that straddle it to start on it.</summary>
    public async Task<IReadOnlyList<HistoryTrimCount>> TrimAsync(DateOnly cutoff, bool dryRun, CancellationToken ct)
    {
        var counts = new List<HistoryTrimCount>();
        await using var c = await history.OpenAsync(ct).ConfigureAwait(false);
        foreach (var (table, from) in TrimTargets)
        {
            long total = 0;
            if (dryRun) total = await CountAsync(c, $"SELECT COUNT_BIG(*) FROM {from}", cutoff, ct).ConfigureAwait(false);
            else
                while (true)
                {
                    var n = await ExecAsync(c, $"DELETE TOP (@n) FROM {from}", cutoff, ct, DeleteBatch).ConfigureAwait(false);
                    total += n;
                    if (n < DeleteBatch) break;
                }
            counts.Add(new(table, total));
        }

        const string straddling = "dbo.CoverageRanges WHERE FromEt < @c AND ToEt >= @c";
        if (dryRun) counts.Add(new("CoverageRanges clipped", await CountAsync(c, $"SELECT COUNT_BIG(*) FROM {straddling}", cutoff, ct).ConfigureAwait(false)));
        else
            counts.Add(new("CoverageRanges clipped", await ExecAsync(c, """
                WITH dup AS (SELECT ROW_NUMBER() OVER (PARTITION BY Symbol, Kind, ToEt ORDER BY FromEt DESC) AS rn
                             FROM dbo.CoverageRanges WHERE FromEt <= @c AND ToEt >= @c)
                DELETE FROM dup WHERE rn > 1;
                UPDATE dbo.CoverageRanges SET FromEt = @c WHERE FromEt < @c AND ToEt >= @c;
                """, cutoff, ct).ConfigureAwait(false)));
        return counts;
    }

    private static SqlCommand Command(SqlConnection c, string sql, DateOnly cutoff, int? top = null)
    {
        var q = new SqlCommand(sql, c) { CommandTimeout = 0 };
        q.Parameters.Add("@c", SqlDbType.Date).Value = cutoff.ToDateTime(TimeOnly.MinValue);
        q.Parameters.Add("@u", SqlDbType.DateTime2).Value = CutoffUtc(cutoff);
        if (top is { } n) q.Parameters.Add("@n", SqlDbType.Int).Value = n;
        return q;
    }

    private static async Task<long> CountAsync(SqlConnection c, string sql, DateOnly cutoff, CancellationToken ct)
    {
        await using var q = Command(c, sql, cutoff);
        return Convert.ToInt64(await q.ExecuteScalarAsync(ct).ConfigureAwait(false));
    }

    private static async Task<int> ExecAsync(SqlConnection c, string sql, DateOnly cutoff, CancellationToken ct, int? top = null)
    {
        await using var q = Command(c, sql, cutoff, top);
        return await q.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static async Task<DateOnly?> ScalarDateAsync(SqlConnection c, string sql, CancellationToken ct)
    {
        await using var q = new SqlCommand(sql, c) { CommandTimeout = 0 };
        return await q.ExecuteScalarAsync(ct).ConfigureAwait(false) is DateTime d ? DateOnly.FromDateTime(d) : null;
    }

    // ── c. daily bars, market-wide ───────────────────────────────────────

    /// <summary>Every symbol held with a daily bar in the 30 days before the newest held day (a delisted symbol stops being asked for).</summary>
    /// <summary>
    /// The newest day held for the whole market: the latest DateEt whose symbol count is at least half the busiest day's in the
    /// last 90 days. A watchlist-only writer leaves a few hundred symbols on later days; MAX(DateEt) alone would read those as
    /// up to date and never fill the rest of the market.
    /// </summary>
    private const string NewestFullDaySql = """
        SELECT MAX(d.DateEt) FROM (SELECT DateEt, COUNT(*) AS n, MAX(COUNT(*)) OVER () AS peak FROM dbo.DailyBars
            WHERE DateEt >= DATEADD(day, -90, (SELECT MAX(DateEt) FROM dbo.DailyBars)) GROUP BY DateEt) d WHERE d.n * 2 >= d.peak
        """;

    private static async Task<List<string>> SymbolsAsync(SqlConnection c, CancellationToken ct)
    {
        await using var q = new SqlCommand("SELECT DISTINCT Symbol FROM dbo.DailyBars WHERE DateEt >= DATEADD(day, -30, (" + NewestFullDaySql + ")) ORDER BY Symbol", c) { CommandTimeout = 0 };
        var list = new List<string>();
        await using var r = await q.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await r.ReadAsync(ct).ConfigureAwait(false)) list.Add(r.GetString(0));
        return list;
    }

    /// <summary>
    /// Daily bars for [from, to], 100 symbols a request; a 4xx on a chunk retries symbol by symbol so one bad ticker never
    /// blocks 99 good ones. Each symbol's whole span is saved with its 1Day coverage (days with no bar included), so the
    /// read-through store treats those days as held.
    /// </summary>
    private async Task<(int Calls, int Bars)> FillDailyAsync(AlpacaDataFeed alpaca, List<string> symbols, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var gate = new AlpacaDataRateGate(RequestsPerMinute, time);
        var cache = new SqlHistoryBarCache(history);
        var start = from.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var end = to.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var span = Enumerable.Range(0, to.DayNumber - from.DayNumber + 1).Select(from.AddDays).ToList();
        int calls = 0, bars = 0, done = 0;
        foreach (var chunk in symbols.Chunk(AlpacaDataFeed.MaxSymbolsPerRequest))
        {
            MultiSymbolBars result;
            try
            {
                result = await alpaca.GetHistoricalCandlesForSymbolsAsync(chunk, TimeSpan.FromDays(1), start, end, 10000, gate.WaitAsync, ct).ConfigureAwait(false);
                calls += result.Pages;
            }
            catch (HttpRequestException ex) when (ex.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity or HttpStatusCode.NotFound)
            {
                var perSymbol = new Dictionary<string, IReadOnlyList<Candle>>(StringComparer.OrdinalIgnoreCase);
                foreach (var sym in chunk)
                {
                    try
                    {
                        var one = await alpaca.GetHistoricalCandlesForSymbolsAsync([sym], TimeSpan.FromDays(1), start, end, 10000, gate.WaitAsync, ct).ConfigureAwait(false);
                        calls += one.Pages;
                        perSymbol[sym] = one.Bars.TryGetValue(sym, out var list) ? list : [];
                    }
                    catch (HttpRequestException inner) when (inner.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity or HttpStatusCode.NotFound)
                    {
                        calls++;
                        perSymbol[sym] = [];
                    }
                }
                result = new MultiSymbolBars(perSymbol, 0, alpaca.FeedTier);
            }

            var now = time.GetUtcNow().UtcDateTime;
            foreach (var sym in chunk)
            {
                var got = result.Bars.TryGetValue(sym, out var l) ? l : [];
                var byDay = got.GroupBy(b => DateOnly.FromDateTime(b.StartUtc)).ToDictionary(g => g.Key, g => (IReadOnlyList<Candle>)g.Take(1).ToList());
                var daysOfSym = span.Select(d => (d, byDay.TryGetValue(d, out var b) ? b : (IReadOnlyList<Candle>)[])).ToList();
                await cache.SaveDaysAsync(sym, BarTimeframe.Day1, daysOfSym, alpaca.FeedName, now, ct).ConfigureAwait(false);
                bars += byDay.Count;
            }
            done += chunk.Length;
            if (done % 5000 < AlpacaDataFeed.MaxSymbolsPerRequest)
                log.LogInformation("History roll daily bars {From}..{To}: {Done}/{Total} symbols, {Calls} calls, {Bars} bars.", from, to, done, symbols.Count, calls, bars);
        }
        return (calls, bars);
    }

    // ── d. minute bars for gappers ───────────────────────────────────────

    /// <summary>For each trading day in [from, to], every symbol whose high reached the threshold over its prior close gets 1-minute extended-hours bars for the day and the session before (the read-through skips what is held).</summary>
    private async Task<(int Gappers, int MinuteBars)> FillGapperMinutesAsync(SqlConnection c, DateOnly from, DateOnly to, decimal gapPct, List<string> notes, CancellationToken ct)
    {
        var candidates = new List<(string Symbol, DateOnly Day)>();
        await using (var q = new SqlCommand("""
            SELECT d.Symbol, d.DateEt, d.High, p.[Close], ISNULL(s.OldRate, 1), ISNULL(s.NewRate, 1)
            FROM dbo.DailyBars d
            CROSS APPLY (SELECT TOP (1) x.[Close], x.DateEt FROM dbo.DailyBars x WHERE x.Symbol = d.Symbol AND x.DateEt < d.DateEt ORDER BY x.DateEt DESC) p
            OUTER APPLY (SELECT TOP (1) y.OldRate, y.NewRate FROM dbo.Splits y WHERE y.Symbol = d.Symbol AND y.ExDate > p.DateEt AND y.ExDate <= d.DateEt ORDER BY y.ExDate DESC) s
            WHERE d.DateEt BETWEEN @a AND @b
            """, c) { CommandTimeout = 0 })
        {
            q.Parameters.Add("@a", SqlDbType.Date).Value = from.ToDateTime(TimeOnly.MinValue);
            q.Parameters.Add("@b", SqlDbType.Date).Value = to.ToDateTime(TimeOnly.MinValue);
            await using var r = await q.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await r.ReadAsync(ct).ConfigureAwait(false))
                if (IsGapper(r.GetDecimal(2), r.GetDecimal(3), gapPct, r.GetDecimal(4), r.GetDecimal(5)))
                    candidates.Add((r.GetString(0), DateOnly.FromDateTime(r.GetDateTime(1))));
        }

        var store = new HistoricalBarStore(new SqlHistoryBarCache(history), feed, time, splits: splits);
        int minute = 0;
        foreach (var (sym, day) in candidates)
        {
            try { minute += (await store.GetBarsAsync(sym, MarketCalendar.PreviousTradingDay(day), day, BarTimeframe.Minute1, ct).ConfigureAwait(false)).Count; }
            catch (Exception ex) when (ex is not OperationCanceledException) { notes.Add($"minute {sym} {day:yyyy-MM-dd}: {ex.Message}"); }
        }
        return (candidates.Count, minute);
    }

    // ── e. news, market-wide ─────────────────────────────────────────────

    /// <summary>Every news item of each uncovered day (no symbol filter), marked covered under <see cref="HistoryBackfillService.AllSymbols"/>; a day read short stops the pass so the next run resumes there.</summary>
    private async Task<(int Items, int Days)> FillNewsAsync(SqlConnection c, DateOnly cutoff, DateOnly through, int maxDays, List<string> notes, CancellationToken ct)
    {
        if (news is null) { notes.Add("news: no news service"); return (0, 0); }
        var newest = await HeldNewsThroughAsync(c, cutoff, ct).ConfigureAwait(false);
        var first = newest is { } n && n >= cutoff ? n.AddDays(1) : through.AddDays(1 - maxDays);
        if (first < cutoff) first = cutoff;
        int items = 0, days = 0;
        for (var day = first; day <= through && days < maxDays; day = day.AddDays(1))
        {
            var (got, complete) = await news.GetNewsRangeCheckedAsync([], FileBackedBarStore.EtToUtc(day, TimeOnly.MinValue), FileBackedBarStore.EtToUtc(day.AddDays(1), TimeOnly.MinValue), ct: ct).ConfigureAwait(false);
            if (!complete || (got.Count == 0 && MarketCalendar.IsTradingDay(day)))
            {
                notes.Add($"news {day:yyyy-MM-dd}: {(complete ? "empty on a trading day" : "read cut short")}; resumes next run");
                break;
            }
            await using var tx = (SqlTransaction)await c.BeginTransactionAsync(ct).ConfigureAwait(false);
            items += await HistoryWrites.InsertNewsAsync(c, tx, got, ct).ConfigureAwait(false);
            await SqlHistoryBarCache.AddRangeAsync(c, tx, HistoryBackfillService.AllSymbols, HistoryDatabase.Kinds.News, day, day, got.Count, time.GetUtcNow().UtcDateTime,
                IdiotProof.Core.Catalysts.CatalystIntake.AlpacaNews + " market", ct).ConfigureAwait(false);
            await tx.CommitAsync(ct).ConfigureAwait(false);
            days++;
        }
        return (items, days);
    }

    /// <summary>The last day of market-wide news coverage, else the newest news item already held (the per-symbol backfills), so the first run starts where the store ends.</summary>
    private static async Task<DateOnly?> HeldNewsThroughAsync(SqlConnection c, DateOnly cutoff, CancellationToken ct)
    {
        await using var q = new SqlCommand("SELECT MAX(ToEt) FROM dbo.CoverageRanges WHERE Symbol = @s AND Kind = @k", c);
        q.Parameters.Add("@s", SqlDbType.VarChar, 16).Value = HistoryBackfillService.AllSymbols;
        q.Parameters.Add("@k", SqlDbType.VarChar, 16).Value = HistoryDatabase.Kinds.News;
        if (await q.ExecuteScalarAsync(ct).ConfigureAwait(false) is DateTime d) return DateOnly.FromDateTime(d);
        await using var p = new SqlCommand("SELECT MAX(PublishedUtc) FROM dbo.News", c);
        return await p.ExecuteScalarAsync(ct).ConfigureAwait(false) is DateTime u
            ? DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(u, DateTimeKind.Utc), MarketTime.Eastern)).AddDays(-1)
            : null;
    }
}
