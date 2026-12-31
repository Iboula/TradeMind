using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TradeMind.AI.RiskEngine.Application;
using TradeMind.AI.RiskEngine.Domain;
using TradeMind.Backtesting.Domain;
using TradeMind.Market.Abstractions;
using TradeMind.MarketHistory.Application.Quality;
using TradeMind.MarketHistory.Domain;

namespace TradeMind.Backtesting.Application;

public sealed record BacktestCosts(
    long SpreadPoints,
    decimal RoundTripCommissionPerLot,
    decimal SwapLongPointsPerNight,
    decimal SwapShortPointsPerNight,
    DayOfWeek TripleSwapDay = DayOfWeek.Wednesday);

public sealed record BacktestSettings(
    InstrumentRiskSpecification Instrument,
    decimal StartingCapital,
    RiskProfile RiskProfile,
    decimal Point,
    BacktestCosts Costs,
    int DecisionTimeframeSeconds,
    BrokerServerClock Clock);

/// <summary>
/// Replays verified bars and simulates the trades a strategy asks for (spec 009). Every trade is sized and
/// allowed by the same deterministic risk engine as live trading. Decisions use completed bars only; an
/// order fills at the open of the next base bar; stops and targets are checked on every base bar, the
/// stop first when both are touched in the same bar. No entry is made on the first bar after a data gap.
/// </summary>
public sealed class BacktestEngine
{
    private readonly IRiskEngine riskEngine;

    public BacktestEngine(IRiskEngine? riskEngine = null)
    {
        this.riskEngine = riskEngine ?? CreateDefaultRiskEngine();
    }

    public static IRiskEngine CreateDefaultRiskEngine()
    {
        var options = Options.Create(new RiskEngineOptions());
        return new RiskEngine(
            new DefaultRiskEligibilityPolicy(options),
            new DefaultPositionSizingPolicy(),
            new DefaultRiskReductionPolicy(),
            options,
            TimeProvider.System,
            NullLogger<RiskEngine>.Instance);
    }

    public async Task<BacktestResult> RunAsync(HistoricalBarDataset dataset, IBarStrategy strategy, BacktestSettings settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        ArgumentNullException.ThrowIfNull(strategy);
        ArgumentNullException.ThrowIfNull(settings);
        var bars = dataset.Bars;
        if (bars.Count < 2) throw new ArgumentException("At least two bars are needed.", nameof(dataset));
        var baseStep = HistoricalTimeframes.Seconds[dataset.Manifest.Timeframe!];
        if (settings.DecisionTimeframeSeconds < baseStep || settings.DecisionTimeframeSeconds % baseStep != 0)
            throw new ArgumentException("The decision timeframe must be a multiple of the bar timeframe.", nameof(settings));
        if (settings.Instrument.TradingCosts is null)
            throw new ArgumentException("The instrument specification must carry trading costs.", nameof(settings));

        var run = new Run(settings, riskEngine, strategy.Name);
        var aggregator = new DecisionBarAggregator(settings.DecisionTimeframeSeconds, baseStep);
        for (var index = 0; index < bars.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var bar = bars[index];
            var gapBefore = index > 0 && bar.Time - bars[index - 1].Time != baseStep;
            run.StartBar(bar);

            if (aggregator.Add(bar))
            {
                var history = aggregator.Completed;
                var signal = strategy.OnBarClose(history, new StrategyContext(settings.Point, settings.DecisionTimeframeSeconds, run.HasPosition));
                if (signal is not null && !run.HasPosition)
                {
                    signal.Validate();
                    run.Signals++;
                    if (gapBefore) run.SkippedAfterGap++;
                    else await run.TryOpenAsync(signal, history[^1].Time, bar, dataset.Manifest.Timeframe!, cancellationToken).ConfigureAwait(false);
                }
            }

            run.ProcessExits(bar);
            run.MeasureMarkToMarket(bar);
        }

        run.IncompleteDecisionBars = aggregator.IncompleteBuckets;
        run.CloseAtEnd(bars[^1]);
        run.MeasureMarkToMarket(bars[^1]);
        return run.Result(dataset, settings);
    }

    private sealed class Run(BacktestSettings settings, IRiskEngine riskEngine, string strategyName)
    {
        private readonly List<BacktestTrade> trades = [];
        private readonly List<RejectedSignal> rejections = [];
        private readonly List<BacktestOpportunity> opportunities = [];
        private readonly List<EquityPoint> equity = [];
        private readonly decimal startingCapital = settings.StartingCapital > 0 ? settings.StartingCapital : throw new ArgumentOutOfRangeException(nameof(settings), "The starting capital must be positive.");
        private readonly CurrencyCode currency = settings.Instrument.TickValue.Currency;
        private OpenPosition? position;
        private decimal realized;
        private decimal peak;
        private decimal markPeak = settings.StartingCapital;
        private decimal markDrawdown;
        private decimal markDrawdownPercent;
        private long currentDay = long.MinValue;
        private long currentWeek = long.MinValue;
        private decimal dayResult;
        private decimal weekResult;
        private int consecutiveLossesToday;
        private BacktestTrade? lastTrade;

        public int Signals { get; set; }
        public int SkippedAfterGap { get; set; }
        public int IncompleteDecisionBars { get; set; }
        public bool HasPosition => position is not null;

        private decimal Equity => startingCapital + realized;

        private decimal PointValuePerLot => settings.Point / settings.Instrument.TickSize * settings.Instrument.TickValue.Amount;

        public void StartBar(HistoricalBar bar)
        {
            if (peak == 0)
            {
                peak = startingCapital;
                equity.Add(new EquityPoint(bar.Time, settings.Clock.ToUtc(bar.Time), startingCapital));
            }

            var day = bar.Time / 86400;
            if (day != currentDay)
            {
                if (position is not null && currentDay != long.MinValue) ChargeSwap(currentDay, day);
                currentDay = day;
                dayResult = 0;
                consecutiveLossesToday = 0;
            }

            // Broker weeks start on Monday (server time); 1970-01-01 was a Thursday.
            var week = (day + 3) / 7;
            if (week != currentWeek)
            {
                currentWeek = week;
                weekResult = 0;
            }
        }

        public async Task TryOpenAsync(StrategySignal signal, long decisionTime, HistoricalBar bar, string timeframe, CancellationToken cancellationToken)
        {
            var open = bar.Open;
            var isLong = signal.Side == TradeSide.Long;
            if ((signal.RequiredEntryTime is { } requiredTime && bar.Time != requiredTime) ||
                (signal.EntryPriceLimit is { } limit && (isLong ? open > limit : open < limit)))
            {
                Reject(bar, signal.Side, "STALE_FORECAST", "The fill time or bid price no longer satisfies the signal entry constraint.");
                return;
            }
            var entryChart = open;
            var spread = SpreadAt(bar);
            var stopChart = signal.AbsoluteStopPrice ?? (isLong ? open - signal.StopPoints : open + signal.StopPoints);
            var targetChart = signal.AbsoluteTargetPrice ?? (isLong ? open + signal.TargetPoints : open - signal.TargetPoints);
            // Never relocate a structural level after a gap. Reject a setup that no longer brackets the entry.
            if (stopChart <= 0 || targetChart <= 0 ||
                (isLong ? stopChart >= open || targetChart <= open : stopChart <= open || targetChart >= open))
            {
                Reject(bar, signal.Side, "INVALID_LEVELS", "The stop and target must be positive and bracket the entry chart price.");
                return;
            }

            // Capture geometry as actually resolved at the prospective fill, before any capital/risk rejection.
            opportunities.Add(new BacktestOpportunity(decisionTime, bar.Time, signal.Side,
                Math.Abs(open - stopChart), Math.Abs(targetChart - open), signal.MaxHoldingSeconds));

            var proposal = new TradeProposal(
                Guid.NewGuid(), TradeProposalSource.Strategy, Guid.NewGuid(), settings.Instrument.Instrument, Timeframe.Parse(timeframe),
                isLong ? TradeProposalDirection.Long : TradeProposalDirection.Short, TradeProposalStatus.Ready,
                new Price(entryChart * settings.Point), new Price(stopChart * settings.Point),
                [new TradeProposalTarget(new Price(targetChart * settings.Point), 1)]);
            var drawdown = Math.Max(0, peak - Equity);
            var account = new AccountRiskContext(
                Money(Equity), Money(Equity), Money(Math.Max(0, -dayResult)), Money(Math.Max(0, -weekResult)), Money(drawdown), Money(0), Money(0));
            // Size against the same spread and commission that the simulator uses at entry.
            var spec = settings.Instrument;
            var entryInstrument = new InstrumentRiskSpecification(
                spec.Instrument, spec.QuoteCurrency, spec.TickSize, spec.TickValue,
                spec.QuantityStep, spec.MinimumQuantity, spec.MaximumQuantity, spec.ExposurePerQuantity,
                new InstrumentTradingCosts(spread * settings.Point / spec.TickSize, Money(settings.Costs.RoundTripCommissionPerLot)));
            var request = new RiskAssessmentRequest(RiskAssessmentId.New(), proposal, settings.RiskProfile, account, entryInstrument)
            {
                TradingHistory = new TradingHistoryContext(
                    settings.Instrument.Instrument, 0, consecutiveLossesToday,
                    lastTrade is { NetProfit: < 0 }, lastTrade?.Quantity)
            };
            var assessment = await riskEngine.AssessAsync(request, cancellationToken).ConfigureAwait(false);
            if (assessment.Verdict is not (RiskVerdict.Approved or RiskVerdict.Reduced) || assessment.PositionSize is not { FinalQuantity: > 0 } size)
            {
                var error = assessment.Errors.FirstOrDefault();
                Reject(bar, signal.Side, error?.Code ?? assessment.Verdict.ToString(), error?.Message ?? string.Join("; ", assessment.Limitations));
                return;
            }

            position = new OpenPosition(
                signal, decisionTime, bar.Time, size.FinalQuantity, size.ActualRisk.Amount,
                EntryFill: isLong ? open + spread : open,
                EntrySpread: spread,
                StopLevel: isLong ? stopChart : stopChart + spread,
                TargetLevel: isLong ? targetChart : targetChart + spread);
        }

        public void ProcessExits(HistoricalBar bar)
        {
            if (position is not { } open) return;
            var spread = SpreadAt(bar);
            if (open.Signal.MaxHoldingSeconds is { } hold && bar.Time >= open.EntryTime + hold)
            {
                // Time exit at the open of this minute, on the bid for a long and the ask for a short.
                if (open.Signal.Side == TradeSide.Long) Close(bar, bar.Open, ExitReason.Time, 0);
                else Close(bar, bar.Open + spread, ExitReason.Time, spread);
                return;
            }

            if (open.Signal.Side == TradeSide.Long)
            {
                // A long position closes on the bid.
                if (bar.Open <= open.StopLevel && bar.Time != open.EntryTime) Close(bar, bar.Open, ExitReason.Stop, 0);
                else if (bar.Low <= open.StopLevel) Close(bar, open.StopLevel, ExitReason.Stop, 0);
                else if (bar.High >= open.TargetLevel) Close(bar, open.TargetLevel, ExitReason.Target, 0);
            }
            else
            {
                // A short position closes on the ask (bid + spread).
                if (bar.Open + spread >= open.StopLevel && bar.Time != open.EntryTime) Close(bar, bar.Open + spread, ExitReason.Stop, spread);
                else if (bar.High + spread >= open.StopLevel) Close(bar, open.StopLevel, ExitReason.Stop, spread);
                else if (bar.Low + spread <= open.TargetLevel) Close(bar, open.TargetLevel, ExitReason.Target, spread);
            }
        }

        public void MeasureMarkToMarket(HistoricalBar bar)
        {
            var value = Equity;
            if (position is { } open)
            {
                var points = open.Signal.Side == TradeSide.Long
                    ? bar.Close - open.EntryFill : open.EntryFill - (bar.Close + SpreadAt(bar));
                value += Round(points * PointValuePerLot * open.Quantity
                    - settings.Costs.RoundTripCommissionPerLot * open.Quantity + open.Swap);
            }
            markPeak = Math.Max(markPeak, value);
            var drop = markPeak - value;
            markDrawdown = Math.Max(markDrawdown, drop);
            markDrawdownPercent = Math.Max(markDrawdownPercent, drop / markPeak * 100m);
        }

        public void CloseAtEnd(HistoricalBar last)
        {
            if (position is not { } open) return;
            var spread = SpreadAt(last);
            if (open.Signal.Side == TradeSide.Long) Close(last, last.Close, ExitReason.EndOfData, 0);
            else Close(last, last.Close + spread, ExitReason.EndOfData, spread);
        }

        private void Close(HistoricalBar bar, long exitFill, ExitReason reason, long exitSpread)
        {
            var open = position!;
            var isLong = open.Signal.Side == TradeSide.Long;
            var netPoints = isLong ? exitFill - open.EntryFill : open.EntryFill - exitFill;
            var spreadPoints = isLong ? open.EntrySpread : exitSpread;
            var value = PointValuePerLot * open.Quantity;
            var commission = settings.Costs.RoundTripCommissionPerLot * open.Quantity;
            var net = Round(netPoints * value - commission + open.Swap);
            realized += net;
            dayResult += net;
            weekResult += net;
            peak = Math.Max(peak, Equity);
            consecutiveLossesToday = net < 0 ? consecutiveLossesToday + 1 : 0;
            var trade = new BacktestTrade(
                trades.Count + 1, open.Signal.Side, open.Quantity, open.DecisionTime, open.EntryTime, settings.Clock.ToUtc(open.EntryTime),
                open.EntryFill, open.StopLevel, open.TargetLevel, bar.Time, settings.Clock.ToUtc(bar.Time), exitFill, reason,
                open.RiskAtEntry, Round((netPoints + spreadPoints) * value), Round(spreadPoints * value), Round(commission), Round(open.Swap), net,
                open.RiskAtEntry > 0 ? Math.Round(net / open.RiskAtEntry, 4) : 0, Equity, open.Signal.Reason);
            trades.Add(trade);
            equity.Add(new EquityPoint(bar.Time, trade.ExitTimeUtc, Equity));
            lastTrade = trade;
            position = null;
        }

        private void ChargeSwap(long fromDay, long toDay)
        {
            var open = position!;
            var perNight = open.Signal.Side == TradeSide.Long ? settings.Costs.SwapLongPointsPerNight : settings.Costs.SwapShortPointsPerNight;
            var nights = 0;
            for (var day = fromDay; day < toDay; day++)
            {
                var weekday = (DayOfWeek)(((day % 7) + 4) % 7);
                if (weekday is DayOfWeek.Saturday or DayOfWeek.Sunday) continue;
                nights += weekday == settings.Costs.TripleSwapDay ? 3 : 1;
            }

            position = open with { Swap = open.Swap + (perNight * nights * PointValuePerLot * open.Quantity) };
        }

        private long SpreadAt(HistoricalBar bar) => Math.Max(bar.Spread, settings.Costs.SpreadPoints);

        private void Reject(HistoricalBar bar, TradeSide side, string code, string message) =>
            rejections.Add(new RejectedSignal(bar.Time, settings.Clock.ToUtc(bar.Time), side, code, message));

        private Money Money(decimal amount) => new(amount, currency);

        private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

        public BacktestResult Result(HistoricalBarDataset dataset, BacktestSettings runSettings)
        {
            var wins = trades.Where(trade => trade.NetProfit > 0).ToArray();
            var losses = trades.Where(trade => trade.NetProfit <= 0).ToArray();
            var grossProfit = wins.Sum(trade => trade.NetProfit);
            var grossLoss = losses.Sum(trade => trade.NetProfit);
            decimal maximumDrawdown = 0, maximumDrawdownPercent = 0, high = startingCapital;
            foreach (var point in equity)
            {
                high = Math.Max(high, point.Equity);
                var drop = high - point.Equity;
                maximumDrawdown = Math.Max(maximumDrawdown, drop);
                maximumDrawdownPercent = Math.Max(maximumDrawdownPercent, drop / high * 100m);
            }

            int streak = 0, worst = 0;
            foreach (var trade in trades)
            {
                streak = trade.NetProfit < 0 ? streak + 1 : 0;
                worst = Math.Max(worst, streak);
            }

            var statistics = new BacktestStatistics(
                trades.Count, wins.Length, losses.Length,
                trades.Count == 0 ? 0 : Math.Round((decimal)wins.Length / trades.Count * 100, 2),
                Round(realized), Round(grossProfit), Round(grossLoss),
                grossLoss == 0 ? null : Math.Round(grossProfit / -grossLoss, 3),
                trades.Count == 0 ? 0 : Round(realized / trades.Count),
                trades.Count == 0 ? 0 : Math.Round(trades.Average(trade => trade.RMultiple), 3),
                wins.Length == 0 ? 0 : Round(grossProfit / wins.Length),
                losses.Length == 0 ? 0 : Round(grossLoss / losses.Length),
                Round(maximumDrawdown), Math.Round(maximumDrawdownPercent, 2), worst,
                Round(trades.Sum(trade => trade.SpreadCost)), Round(trades.Sum(trade => trade.Commission)), Round(trades.Sum(trade => trade.Swap)),
                startingCapital, Round(Equity), Math.Round(realized / startingCapital * 100, 2),
                Signals, rejections.Count, SkippedAfterGap)
            {
                MarkToMarketDrawdown = Round(markDrawdown),
                MarkToMarketDrawdownPercent = Math.Round(markDrawdownPercent, 2),
                IncompleteDecisionBars = IncompleteDecisionBars
            };
            var costs = runSettings.Costs;
            string[] assumptions =
            [
                "Decisions use only completely observed aligned buckets; partial buckets are discarded. Orders fill at the open of the next bar.",
                "Bars are bid prices; longs buy at the ask and sell at the bid, shorts the reverse.",
                "Absolute bid-chart levels are preserved at entry; short triggers convert them to ask using the entry spread. Later spread changes can affect triggering.",
                "Position sizing uses the simulated entry spread and round-trip commission; gaps can still exceed the planned risk.",
                $"Spread: the larger of the bar spread and {costs.SpreadPoints} points; commission {costs.RoundTripCommissionPerLot} per lot round trip.",
                $"Swap per night: long {costs.SwapLongPointsPerNight}, short {costs.SwapShortPointsPerNight} points per lot, triple on {costs.TripleSwapDay}; charged at the server day change.",
                "When a bar touches both the stop and the target, the stop is assumed first.",
                "A stop gapped through fills at the next bar's open.",
                "No entry on the first bar after a data gap; missing data is never filled in.",
                "Mark-to-market drawdown samples the simulated liquidation value after exits at each observed bar close, including commission and swap; risk policies still use realized balance and no intrabar mark is inferred.",
                "Every trade is sized and allowed by the deterministic risk engine (1 position per instrument, daily loss, drawdown, consecutive losses).",
                $"Tick value is constant ({runSettings.Instrument.TickValue.Amount} {currency.Value} per tick and lot), as read with the contract specification."
            ];
            return new BacktestResult(
                strategyName, dataset.Manifest.Instrument, currency.Value, $"{runSettings.DecisionTimeframeSeconds / 60}m",
                runSettings.Clock.ToUtc(dataset.Bars[0].Time), runSettings.Clock.ToUtc(dataset.Bars[^1].Time),
                trades, rejections, equity, statistics, assumptions)
            {
                Opportunities = opportunities.ToArray()
            };
        }
    }

    private sealed record OpenPosition(
        StrategySignal Signal,
        long DecisionTime,
        long EntryTime,
        decimal Quantity,
        decimal RiskAtEntry,
        long EntryFill,
        long EntrySpread,
        long StopLevel,
        long TargetLevel,
        decimal Swap = 0);
}
