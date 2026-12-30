using TradeMind.Backtesting.Domain;

namespace TradeMind.Backtesting.Application.Validation;

/// <summary>Effective values passed to the robustness runner (not raw CLI defaults).</summary>
public sealed record ResearchExecutionEvidence(
    string Instrument, string Strategy, string Variant, string GitCommit,
    decimal Capital, long SpreadPoints, decimal CommissionPerLot, int DecisionTimeframeSeconds,
    int Seed, int MinimumTrades, long FirstBarServerTime, long LastBarServerTime,
    string Clock, bool MonthlyRestart)
{
    public ExperimentDefinition Definition(IReadOnlyList<ExperimentArtifact> artifacts) =>
        new ExperimentDefinition(Instrument, Strategy, Variant, GitCommit, Capital, SpreadPoints, CommissionPerLot,
            DecisionTimeframeSeconds, Seed, MinimumTrades, artifacts).Normalize();

    public void ValidateReport(RobustnessReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        if (!string.Equals(report.Instrument, Instrument, StringComparison.OrdinalIgnoreCase)
            || report.Strategy != Strategy || report.Variant != Variant || MonthlyRestart || report.CapitalMode != CapitalReplayMode.Continuous)
            throw new InvalidDataException("Robustness report does not match the frozen execution.");
        var expected = new[] { "as tested", "costs doubled", "entry one decision bar later", "settings at 50%", "settings at 150%" };
        if (!report.Passed || report.Cases is null || !report.Cases.Select(item => item.Name).SequenceEqual(expected)
            || report.Cases.Any(item => !item.Passed || item.Statistics.Trades < MinimumTrades
                || item.Statistics.NetProfit <= 0 || item.Statistics.AverageR <= 0
                || item.Statistics.StartingCapital != Capital || item.Statistics.FinalEquity != Capital + item.Statistics.NetProfit))
            throw new InvalidDataException("All five stress cases must be profitable and meet the registered minimum trade count.");
    }
}

public sealed record ResearchBuildEvidence(string GitCommit, string InformationalVersion, IReadOnlyList<string> AssemblyRoles);
