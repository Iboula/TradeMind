using TradeMind.Backtesting.Application;
using TradeMind.Backtesting.Application.Strategies;
using TradeMind.Backtesting.Application.Validation;
using TradeMind.Backtesting.Domain;
using TradeMind.MarketHistory.Domain;

namespace TradeMind.Backtesting.Tests;

public sealed class ProspectiveDirectionMarkerTests
{
    private static readonly long Start = new DateTimeOffset(2027, 1, 11, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();

    private static HistoricalBar[] Wave(int count)
    {
        var bars = new HistoricalBar[count];
        long prev = 100000;
        for (var i = 0; i < count; i++)
        {
            var amplitude = i % 3000 < 2000 ? 20 : 400;
            var close = 100000 + (i / 10) + (long)(amplitude * Math.Sin(i / 37.0));
            bars[i] = new HistoricalBar(Start + i * 60L, prev, Math.Max(prev, close) + 3,
                Math.Min(prev, close) - 3, close, 10, 10, 0);
            prev = close;
        }
        return bars;
    }

    [Fact]
    public void FrozenMarkersMatchExistingStrategiesOnSyntheticContinuousM1()
    {
        var bars = Wave(20000);
        var result = ProspectiveDirectionMarkers.Extract(bars, 0.01m, bars, 0.01m);
        Assert.Equal(2, result.Markets.Count);
        Assert.Equal(("XAUUSD", "time-of-day", 60, 33),
            (result.Markets[0].Instrument, result.Markets[0].Strategy, result.Markets[0].HorizonMinutes, result.Markets[0].SpreadFloorPoints));
        Assert.Equal(("BTCUSD", "rsi2-pullback", 240, 1894),
            (result.Markets[1].Instrument, result.Markets[1].Strategy, result.Markets[1].HorizonMinutes, result.Markets[1].SpreadFloorPoints));
        Func<IReadOnlyList<HistoricalBar>, IBarStrategy>[] factories =
        [
            _ => new TimeOfDayMomentumStrategy(3, 4, 14, 1m, 1m),
            _ => new RsiPullbackStrategy(200, 5m, 14, 1m, 1m)
        ];
        for (var m = 0; m < factories.Length; m++)
        {
            var expected = LookaheadCheck.CollectSignals(factories[m], bars, 0.01m, 900)
                .Select(s => new ProspectiveDirectionMarker(s.ExecutionTime, s.Signal.Side == TradeSide.Long ? 1 : -1)).ToArray();
            Assert.NotEmpty(expected);
            Assert.Equal(expected, result.Markets[m].Markers.ToArray());
            Assert.Equal(0, result.Markets[m].SkippedAfterGap);
        }
        Assert.False(result.CoverageVerified);
        Assert.False(result.IndependentCausalityVerified);
        Assert.False(result.RegistrationVerified);
        Assert.False(result.FixedEndVerified);
        Assert.False(result.EvaluationAuthorized);
        Assert.False(result.ExecutionAuthorized);
    }

    [Fact]
    public void TruncationAndChangedFutureDoNotAlterPastDirections()
    {
        var bars = Wave(20000);
        var cut = bars[12000].Time;
        var full = ProspectiveDirectionMarkers.Extract(bars, 0.01m, bars, 0.01m);
        var prefix = bars.Take(12001).ToArray();
        var altered = bars.Select(b => b.Time < cut ? b : b with
        {
            Open = b.Open + 3000, Close = b.Close + 3000, High = b.High + 3000, Low = b.Low + 3000
        }).ToArray();
        var a = ProspectiveDirectionMarkers.Extract(prefix, 0.01m, prefix, 0.01m);
        var changed = ProspectiveDirectionMarkers.Extract(altered, 0.01m, altered, 0.01m);
        for (var m = 0; m < 2; m++)
        {
            var expected = full.Markets[m].Markers.Where(x => x.EntryTimestamp <= cut).ToArray();
            Assert.Equal(expected, a.Markets[m].Markers.ToArray());
            Assert.Equal(expected, changed.Markets[m].Markers.Where(x => x.EntryTimestamp <= cut).ToArray());
        }
    }

    [Fact]
    public void GapAfterCompleteDecisionCannotBecomeLateEntry()
    {
        var bars = Wave(6000);
        var full = ProspectiveDirectionMarkers.Extract(bars, 0.01m, [], 0.01m);
        var entry = Assert.Single(full.Markets[0].Markers.Take(1)).EntryTimestamp;
        var gapped = bars.Where(x => x.Time != entry).ToArray();
        var draft = ProspectiveDirectionMarkers.Extract(gapped, 0.01m, [], 0.01m);
        Assert.DoesNotContain(draft.Markets[0].Markers, x => x.EntryTimestamp == entry || x.EntryTimestamp == entry + 60);
        Assert.True(draft.Markets[0].SkippedAfterGap > 0);
    }

    [Fact]
    public void RefusesInvalidOrOutOfWindowRowsAndAcceptsEmptyDraft()
    {
        var bar = Wave(1)[0];
        Assert.Throws<ArgumentException>(() => ProspectiveDirectionMarkers.Extract([bar, bar], 0.01m, [], 0.01m));
        Assert.Throws<ArgumentException>(() => ProspectiveDirectionMarkers.Extract([], 0.01m, [bar with { Time = Start - 60 }], 0.01m));
        Assert.Throws<ArgumentException>(() => ProspectiveDirectionMarkers.Extract([bar with { Spread = 0 }], 0.01m, [], 0.01m));
        Assert.Throws<ArgumentException>(() => ProspectiveDirectionMarkers.Extract([], 0m, [], 0.01m));
        var result = ProspectiveDirectionMarkers.Extract([], 0.01m, [], 0.01m);
        Assert.All(result.Markets, m => Assert.Empty(m.Markers));
    }
}
