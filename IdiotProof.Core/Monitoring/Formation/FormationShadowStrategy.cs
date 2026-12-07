using IdiotProof.Models;
using IdiotProof.Scripting;

namespace IdiotProof.Core.Monitoring.Formation;

/// <summary>
/// The Paper Gapper the formation recorder arms for the 20-day paper shadow (IP-T634, IP-T661). It is the gapper
/// study's H12 train-selected configuration <c>pmVolRatio&gt;=10 v3&gt;=0.5 death3m stop10% sellBy09:28 vwapoff</c>,
/// chosen by the owner on 2026-12-07 because it is the one rule with a backtest to compare the shadow against.
/// H12 was <b>refuted</b> (about -3.5%/trade net on train and validation); it is armed to measure live-vs-backtest
/// fidelity, not because it is expected to pay. The volume half of the entry is the formation trigger itself
/// (<c>formation-trigger.json</c> minVolRatioTod 10 on the study's time-of-day profile), so the strategy re-checks only
/// v3 &gt;= 0.5 when the Monitor evaluates it. The study's death is two consecutive negative v3 readings after v3
/// reached 0.5; the DSL's velocity-exhaustion exit sells on the first v3 reading under 0, a stated approximation.
/// Always one share, always premarket, flat by 09:28 ET.
/// </summary>
public static class FormationShadowStrategy
{
    public const string RuleLabel = "H12 pmVolRatio>=10 v3>=0.5 death3m stop10% sellBy09:28 vwapoff";
    public const string Author = "IdiotProof Formation Shadow";
    public const int Shares = 1;
    public const double EntryVelocity3m = 0.5;
    public const double StopLossPercent = 10;
    public const string EntryWindowStartEt = "04:00";
    public const string EntryWindowEndEt = "09:25";
    public const string SellByEt = "09:28";

    public static StrategyBuilder Compose(string symbol) =>
        Stock.Ticker(symbol)
            .Name(Title(symbol))
            .Session(TradingSession.Premarket)
            .RequireEntryWindow(EntryWindowStartEt, EntryWindowEndEt)
            .VelocityAbove(EntryVelocity3m, 3)
            .Long()
            .Quantity(Shares)
            .StopLossPercent(StopLossPercent)
            .VelocityExhaustion(0, 3)
            .SellBy(SellByEt);

    public static string Title(string symbol) => $"{symbol.ToUpperInvariant()} Formation Shadow (H12)";
}
