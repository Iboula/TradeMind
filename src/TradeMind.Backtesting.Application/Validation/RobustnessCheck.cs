using TradeMind.Backtesting.Application.Strategies;
using TradeMind.Backtesting.Domain;
using TradeMind.MarketHistory.Domain;

namespace TradeMind.Backtesting.Application.Validation;

/// <summary>
/// Robustness of a frozen variant on the research period (spec 013): doubled costs, entry delayed by one
/// decision bar, and every numeric setting at 50% and 150%. A real edge survives all of them; one that
/// only exists at its exact settings and costs is most likely luck. Every month restarts from the capital.
/// </summary>
public sealed class RobustnessCheck(BacktestEngine engine)
{
    public async Task<RobustnessReport> RunAsync(
        HistoricalBarDataset dataset,
        string strategyName,
        StrategyVariant variant,
        BacktestSettings settings,
        BacktestSettings doubledCostSettings,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        ArgumentNullException.ThrowIfNull(variant);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(doubledCostSettings);
        var months = StrategyValidator.Months(dataset);
        var cases = new List<RobustnessCase>();

        async Task Add(string name, Func<IReadOnlyList<HistoricalBar>, IBarStrategy> factory, BacktestSettings caseSettings)
        {
            var runs = new List<BacktestResult>();
            foreach (var month in months)
                runs.Add(await engine.RunAsync(month, factory(month.Bars), caseSettings, cancellationToken).ConfigureAwait(false));
            var statistics = StrategyValidator.Combine(runs);
            cases.Add(new RobustnessCase(name, statistics, statistics.Trades > 0 && statistics.NetProfit > 0 && statistics.AverageR > 0));
        }

        await Add("as tested", variant.Factory, settings).ConfigureAwait(false);
        await Add("costs doubled", variant.Factory, doubledCostSettings).ConfigureAwait(false);
        await Add("entry one decision bar later", bars => new DelayedEntryStrategy(variant.Factory(bars)), settings).ConfigureAwait(false);
        if (variant.Scaled is { } scaled)
        {
            await Add("settings at 50%", scaled(0.5m), settings).ConfigureAwait(false);
            await Add("settings at 150%", scaled(1.5m), settings).ConfigureAwait(false);
        }

        return new RobustnessReport(
            strategyName, variant.Label, dataset.Manifest.Instrument,
            settings.Clock.ToUtc(dataset.Bars[0].Time), settings.Clock.ToUtc(dataset.Bars[^1].Time),
            cases, variant.Scaled is not null && cases.All(item => item.Passed));
    }
}

/// <summary>Passes on each signal one decision bar later, if still flat, as a late fill would.</summary>
public sealed class DelayedEntryStrategy(IBarStrategy inner) : IBarStrategy
{
    private StrategySignal? pending;

    public string Name => $"{inner.Name}, entry one bar later";

    public StrategySignal? OnBarClose(IReadOnlyList<HistoricalBar> history, StrategyContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var previous = pending;
        pending = inner.OnBarClose(history, context);
        return context.PositionOpen ? null : previous;
    }
}
