using IdiotProof.Core.History;
using IdiotProof.Operations.Rendering;
using Microsoft.Data.SqlClient;

namespace IdiotProof.Operations.History;

public sealed record HistoryStatusArgs;

[Operation("history status", Summary = "The permanent market history database (IP-T454): its server and size, rows per table (minute bars, daily bars, splits, news, filings), symbols covered per kind, the newest coverage, and the backfill queue.", Risk = OperationRisk.Read,
    Description = "Reads the history database (ConnectionStrings__IdiotProofHistory, default the Vault Databases entry IdiotProofHistory). Creates the schema if it is missing; never fetches data.")]
[Example("idiotproof history status")]
public sealed class HistoryStatusOperation : IOperation<HistoryStatusArgs>
{
    public async Task<OperationResult> ExecuteAsync(HistoryStatusArgs args, OperationContext ctx)
    {
        var h = ctx.Get<HistoryDatabase>();
        try
        {
            var applied = await h.EnsureSchemaAsync(ctx.CancellationToken);
            var status = await HistoryStatus.ReadAsync(h, ctx.CancellationToken);
            var kv = new KeyValueBlock()
                .Add("database", status.Database)
                .Add("size", $"{status.SizeGb:0.00} GB")
                .Add("schema", applied.Count == 0 ? $"version {status.SchemaVersion}" : $"version {status.SchemaVersion} (applied now: {string.Join("; ", applied)})");
            foreach (var (table, rows) in status.Rows) kv.Add(table, rows.ToString("N0"));
            foreach (var (kind, symbols) in status.SymbolsByKind) kv.Add($"symbols with {kind}", symbols.ToString("N0"));
            kv.Add("backfill queue", string.Join(", ", status.Jobs.Select(j => $"{j.Key} {j.Value}")), "empty");
            return OperationResult.Ok(status, kv.Render());
        }
        catch (SqlException ex)
        {
            return OperationResult.Blocked($"History database unreachable ({h.DatabaseName}): {ex.Message}");
        }
        catch (IdiotProof.Core.Hosting.DatabaseNotProvisionedException ex)
        {
            return OperationResult.Blocked(ex.Message);
        }
    }
}

public sealed record HistoryImportArgs
{
    [Option("research", Description = "Import the gapper study's research database (daily bars, splits, news, filings, coverage ranges).")]
    public bool Research { get; init; }

    [Option("research-db", Description = "Research database name on the research server (ConnectionStrings__IdiotProofResearch, default the Vault Databases entry IdiotProofResearch; default name IdiotProof_Research_GAP).")]
    public string ResearchDb { get; init; } = "IdiotProof_Research_GAP";

    [Option("app-cache", Description = "Import the app database's own bar cache (HistoricalBars) from the app's connection string.")]
    public bool AppCache { get; init; }

    [Option("minutes", Description = "Import the 1-minute file store (every covered day, zero-bar days included).")]
    public bool Minutes { get; init; }

    [Option("bar-root", Description = @"Minute-bar file store root (default D:\IdiotProofData\gapper-study\bars).")]
    public string BarRoot { get; init; } = @"D:\IdiotProofData\gapper-study\bars";

    [Option("symbols", Description = "Minute import only these symbols (comma-separated); default every symbol in the store.", Example = "AAPL,MSFT")]
    public string? Symbols { get; init; }

    [Option("parallelism", Description = "Symbols imported at once (default 4).")]
    public int Parallelism { get; init; } = 4;
}

[Operation("history import", Summary = "Move data already downloaded into the permanent history database so it is never fetched again: the gapper study's research database and its 1-minute file store. Idempotent: rows already held are skipped.", Risk = OperationRisk.Write,
    Description = "Writes only to the history database; reads the research database and the file store; makes no API call.")]
[Example("idiotproof history import --research --minutes")]
public sealed class HistoryImportOperation : IOperation<HistoryImportArgs>
{
    public async Task<OperationResult> ExecuteAsync(HistoryImportArgs args, OperationContext ctx)
    {
        if (!args.Research && !args.Minutes && !args.AppCache) return OperationResult.Usage("Pass --research, --minutes, --app-cache or any of them together.");
        var h = ctx.Get<HistoryDatabase>();
        await h.EnsureSchemaAsync(ctx.CancellationToken);
        var importer = new HistoryImporter(h, m => Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] {m}"));
        var results = new List<HistoryImportResult>();
        if (args.Research)
        {
            // Server and credentials from ConnectionStrings__IdiotProofResearch / ConnectionStrings:IdiotProofResearch, the Vault Databases entry IdiotProofResearch when unset (IP-T796).
            var research = IdiotProof.Core.Hosting.ResearchDatabase.ConnectionStringFor(args.ResearchDb,
                (Microsoft.Extensions.Configuration.IConfiguration?)ctx.Services.GetService(typeof(Microsoft.Extensions.Configuration.IConfiguration)));
            results.AddRange(await importer.ImportResearchAsync(research, ctx.CancellationToken));
        }
        if (args.AppCache)
            results.AddRange(await importer.ImportAppCacheAsync(ctx.Get<IdiotProof.Core.Hosting.IdiotProofDatabase>().ConnectionString, ctx.CancellationToken));
        if (args.Minutes)
        {
            var only = string.IsNullOrWhiteSpace(args.Symbols) ? null : args.Symbols.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            results.Add(await importer.ImportMinuteFilesAsync(args.BarRoot, args.Parallelism, ctx.CancellationToken, only));
        }
        var table = new TextTable { MaxWidth = ctx.Width }.Column("step").Column("inserted", Align.Right).Column("skipped", Align.Right).Column("seconds", Align.Right).Column("note");
        foreach (var r in results) table.Row(r.Step, r.Rows.ToString("N0"), r.Skipped.ToString("N0"), r.Seconds.ToString("0.0"), r.Note ?? "");
        return OperationResult.Ok(results, table.Render());
    }
}

public sealed record HistoryBackfillArgs
{
    [Option("symbols", Description = "Tickers to queue, comma-separated. Omit with --discover to queue every ticker the app has met.")]
    public string? Symbols { get; init; }

    [Option("discover", Description = "Queue every ticker the app has met (strategies, tracked tickers, gapper candidates) that is not yet held.")]
    public bool Discover { get; init; }

    [Option("years", Description = "Years of history to hold (default 5).")]
    public int Years { get; init; } = HistoryBackfillService.Years;

    [Option("run", Description = "Also run queued jobs here, now, up to this many (default 0: leave them for the Hub worker).")]
    public int Run { get; init; }

    [Option("reference", Description = "Run the market-wide splits and EDGAR filings pass now (the Hub worker runs it nightly), catching up at most --days calendar days.")]
    public bool Reference { get; init; }

    [Option("days", Description = "With --reference: how many calendar days back the pass may catch up (default 10).")]
    public int Days { get; init; } = 10;
}

[Operation("history backfill", Summary = "Queue tickers for years of permanent history (daily and 1-minute extended-hours bars, news, splits, EDGAR filings with Form 4) and optionally run the queue here; --reference runs the nightly market-wide splits and filings pass. Data already held is never fetched again.", Risk = OperationRisk.Write,
    Description = "Writes the history database; reads market data from the configured feed, paced month by month. The Hub worker (history.backfill.enabled) drains the same queue.")]
[Example("idiotproof history backfill --symbols NVDA,TSLA --run 2")]
[Example("idiotproof history backfill --discover")]
[Example("idiotproof history backfill --reference")]
public sealed class HistoryBackfillOperation : IOperation<HistoryBackfillArgs>
{
    public async Task<OperationResult> ExecuteAsync(HistoryBackfillArgs args, OperationContext ctx)
    {
        if (string.IsNullOrWhiteSpace(args.Symbols) && !args.Discover && !args.Reference) return OperationResult.Usage("Pass --symbols, --discover or --reference.");
        if (args.Days is < 1 or > 366) return OperationResult.Usage("--days must be 1-366.");
        var h = ctx.Get<HistoryDatabase>();
        await h.EnsureSchemaAsync(ctx.CancellationToken);
        var backfill = ctx.Get<HistoryBackfillService>();
        var queued = new List<string>();
        if (!string.IsNullOrWhiteSpace(args.Symbols))
            queued.AddRange(await backfill.EnqueueAsync(args.Symbols.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), "requested", args.Years, ctx.CancellationToken));
        if (args.Discover) queued.AddRange(await backfill.DiscoverAsync(ctx.CancellationToken));
        var lines = new List<string>();
        if (!string.IsNullOrWhiteSpace(args.Symbols) || args.Discover)
            lines.Add($"queued: {(queued.Count == 0 ? "none (already held or already queued)" : string.Join(", ", queued))}");
        for (int i = 0; i < args.Run && await backfill.ClaimAsync(ctx.CancellationToken) is { } job; i++)
        {
            var r = await backfill.RunAsync(job, ctx.CancellationToken);
            lines.Add($"{job.Symbol}: {r.DailyBars:N0} daily, {r.MinuteBars:N0} minute bars over {r.MonthsFetched} months, {r.NewsItems:N0} news, {r.Splits:N0} splits, {r.Filings:N0} filings{(r.Error is null ? "" : $" — failed: {r.Error}")}");
        }
        ReferenceTopUpResult? reference = null;
        if (args.Reference)
        {
            reference = await backfill.TopUpReferenceAsync(args.Days, ctx.CancellationToken);
            lines.Add($"reference: {reference.Splits:N0} new splits (through {reference.SplitsThrough?.ToString("yyyy-MM-dd") ?? "-"}), " +
                      $"{reference.Filings:N0} new filings (through {reference.FilingsThrough?.ToString("yyyy-MM-dd") ?? "-"})");
            lines.AddRange(reference.Notes.Select(n => "  note: " + n));
        }
        return OperationResult.Ok(new { queued, reference }, string.Join("\n", lines));
    }
}

public sealed record HistoryRollArgs
{
    [Option("dry-run", Description = "Only report what the trim would delete and which days would be filled; writes and fetches nothing.", Short = 'n')]
    public bool DryRun { get; init; }

    [Option("years", Description = "Years of history to keep, through yesterday (default 5). Everything older is deleted.")]
    public int Years { get; init; } = HistoryRollService.DefaultYears;

    [Option("max-days", Description = "Most trading days of daily bars (and calendar days of news) one run catches up (default 60).")]
    public int MaxDays { get; init; } = HistoryRollService.DefaultMaxDays;

    [Option("gap-pct", Description = "A day whose high is at least this % over the prior close gets 1-minute bars for it and the session before (default 20).")]
    public decimal GapPct { get; init; } = HistoryRollService.DefaultGapPct;
}

[Operation("history roll", Summary = "Keep the permanent history a rolling window (IP-T793): delete everything older than --years (default 5) before today, then fill what is missing through yesterday: daily bars market-wide, 1-minute bars for each new gapper day and the session before, market-wide news, splits and EDGAR filings. Idempotent; resumes where the last run stopped.", Risk = OperationRisk.Write,
    Description = "Deletes from and writes to the history database; reads market data and news from Alpaca (100 symbols a request) and filings from EDGAR. Run nightly by MindAttic.Scheduler's IdiotProof.HistoryRoll job (tools/history-roll.ps1).")]
[Example("idiotproof history roll --dry-run")]
[Example("idiotproof history roll")]
[Example("idiotproof history roll --years 5 --max-days 30")]
public sealed class HistoryRollOperation : IOperation<HistoryRollArgs>
{
    public async Task<OperationResult> ExecuteAsync(HistoryRollArgs args, OperationContext ctx)
    {
        if (args.Years is < 1 or > 30) return OperationResult.Usage("--years must be 1-30.");
        if (args.MaxDays is < 1 or > 2000) return OperationResult.Usage("--max-days must be 1-2000.");
        if (args.GapPct <= 0) return OperationResult.Usage("--gap-pct must be above 0.");
        var h = ctx.Get<HistoryDatabase>();
        try
        {
            var r = await ctx.Get<HistoryRollService>().RunAsync(new HistoryRollRequest(args.Years, args.MaxDays, args.GapPct, args.DryRun), ctx.CancellationToken);
            if (!r.DryRun && ctx.Services.GetService(typeof(IdiotProof.Core.Services.AuditLogRepository)) is IdiotProof.Core.Services.AuditLogRepository audit)
                await audit.LogAsync("history", r.Summary, ct: CancellationToken.None);
            var table = new TextTable { MaxWidth = ctx.Width }.Column("table").Column(r.DryRun ? "would delete" : "deleted", Align.Right);
            foreach (var t in r.Trimmed) table.Row(t.Table, t.Rows.ToString("N0"));
            var lines = new List<string> { r.Summary, "", table.Render() };
            lines.AddRange(r.Notes.Select(n => "note: " + n));
            return OperationResult.Ok(r, string.Join("\n", lines));
        }
        catch (SqlException ex)
        {
            return OperationResult.Blocked($"History database unreachable ({h.DatabaseName}): {ex.Message}");
        }
        catch (IdiotProof.Core.Hosting.DatabaseNotProvisionedException ex)
        {
            return OperationResult.Blocked(ex.Message);
        }
    }
}
