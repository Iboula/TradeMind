namespace TradeMind.AI.RiskEngine.Tests;

// Spec 003: the Risk Engine sizes a neutral trade proposal; an AI decision is only one source of proposals.
public sealed class TradeProposalTests
{
    [Fact]
    public async Task Strategy_proposal_is_sized_exactly_like_the_equivalent_ai_decision()
    {
        var decision = RiskTestData.Decision();
        var fromDecision = await RiskTestData.Engine().AssessAsync(RiskTestData.Request(decision), CancellationToken.None);
        var proposal = Proposal(decision.Entry!.Price, decision.Stop!.Price, decision.Targets.Select(target => target.Price).ToArray());

        var fromStrategy = await RiskTestData.Engine().AssessAsync(Request(proposal), CancellationToken.None);

        Assert.Equal(fromDecision.Status, fromStrategy.Status);
        Assert.Equal(fromDecision.Verdict, fromStrategy.Verdict);
        Assert.Equal(fromDecision.PositionSize!.FinalQuantity, fromStrategy.PositionSize!.FinalQuantity);
        Assert.Equal(fromDecision.PositionSize.ActualRisk, fromStrategy.PositionSize.ActualRisk);
        Assert.Equal(fromDecision.StopDistance!.Distance, fromStrategy.StopDistance!.Distance);
        Assert.Equal(fromDecision.RMultiples.Select(item => item.Value), fromStrategy.RMultiples.Select(item => item.Value));
    }

    [Fact]
    public async Task Strategy_proposal_reports_its_own_ids_and_no_ai_annotations()
    {
        var proposal = Proposal(new Price(1.1000m), new Price(1.0900m), [new Price(1.1200m)]);

        var result = await RiskTestData.Engine().AssessAsync(Request(proposal), CancellationToken.None);

        Assert.Equal(RiskVerdict.Approved, result.Verdict);
        Assert.Equal(proposal.ProposalId, result.ProposalId);
        Assert.Equal(proposal.ContextId, result.ContextId);
    }

    [Theory]
    [InlineData(TradeProposalDirection.None, TradeProposalStatus.Ready, RiskVerdict.NoTrade)]
    [InlineData(TradeProposalDirection.Long, TradeProposalStatus.NotEligible, RiskVerdict.Rejected)]
    [InlineData(TradeProposalDirection.Long, TradeProposalStatus.InsufficientData, RiskVerdict.InsufficientData)]
    public async Task Ineligible_proposals_are_never_sized(TradeProposalDirection direction, TradeProposalStatus status, RiskVerdict expected)
    {
        var proposal = Proposal(new Price(1.1000m), new Price(1.0900m), [], direction, status);

        var result = await RiskTestData.Engine().AssessAsync(Request(proposal), CancellationToken.None);

        Assert.Equal(expected, result.Verdict);
        Assert.Null(result.PositionSize);
    }

    [Fact]
    public async Task Partially_ready_proposal_gives_a_partial_assessment()
    {
        var proposal = Proposal(new Price(1.1000m), new Price(1.0900m), [new Price(1.1200m)], status: TradeProposalStatus.PartiallyReady);

        var result = await RiskTestData.Engine().AssessAsync(Request(proposal), CancellationToken.None);

        Assert.Equal(RiskAssessmentStatus.PartiallySucceeded, result.Status);
        Assert.NotNull(result.PositionSize);
    }

    [Theory]
    [InlineData(1.1000, 1.0900, TradeProposalDirection.Short)]
    [InlineData(1.1000, 1.1100, TradeProposalDirection.Long)]
    public async Task Stop_on_the_wrong_side_is_rejected(double entry, double stop, TradeProposalDirection direction)
    {
        var proposal = Proposal(new Price((decimal)entry), new Price((decimal)stop), [], direction);

        var result = await RiskTestData.Engine().AssessAsync(Request(proposal), CancellationToken.None);

        Assert.Equal(RiskVerdict.Rejected, result.Verdict);
        Assert.Null(result.PositionSize);
    }

    [Fact]
    public async Task Proposal_without_stop_or_for_another_instrument_is_rejected()
    {
        var withoutStop = Proposal(new Price(1.1000m), null, []);
        var otherInstrument = new TradeProposal(Guid.NewGuid(), TradeProposalSource.Strategy, Guid.NewGuid(), new Instrument("XAUUSD"), RiskTestData.Timeframe,
            TradeProposalDirection.Long, TradeProposalStatus.Ready, new Price(1.1000m), new Price(1.0900m));
        var otherTimeframe = new TradeProposal(Guid.NewGuid(), TradeProposalSource.Strategy, Guid.NewGuid(), RiskTestData.Instrument, RiskTestData.Timeframe,
            TradeProposalDirection.Long, TradeProposalStatus.Ready, new Price(1.1000m), new Price(1.0900m), stopTimeframe: Timeframe.M1);

        foreach (var proposal in new[] { withoutStop, otherInstrument, otherTimeframe })
        {
            var result = await RiskTestData.Engine().AssessAsync(Request(proposal), CancellationToken.None);
            Assert.Equal(RiskVerdict.Rejected, result.Verdict);
        }
    }

    [Fact]
    public void Ai_decision_maps_to_an_equivalent_neutral_proposal()
    {
        var decision = RiskTestData.Decision();

        var proposal = decision.ToTradeProposal();

        Assert.Equal(TradeProposalSource.AiDecision, proposal.Source);
        Assert.Equal(decision.DecisionId.Value, proposal.ProposalId);
        Assert.Equal(decision.MarketContextId.Value, proposal.ContextId);
        Assert.Equal(TradeProposalDirection.Long, proposal.Direction);
        Assert.Equal(TradeProposalStatus.Ready, proposal.Status);
        Assert.Equal(decision.Entry!.Price, proposal.Entry);
        Assert.Equal(decision.Stop!.Price, proposal.Stop);
        Assert.Equal(decision.Targets.Count, proposal.Targets.Count);
    }

    [Fact]
    public async Task Unsupported_decision_schema_is_rejected_with_its_own_code()
    {
        var proposal = new TradeProposal(Guid.NewGuid(), TradeProposalSource.AiDecision, Guid.NewGuid(), RiskTestData.Instrument, RiskTestData.Timeframe,
            TradeProposalDirection.Long, TradeProposalStatus.Ready, new Price(1.1000m), new Price(1.0900m), sourceSchemaSupported: false);

        var result = await RiskTestData.Engine().AssessAsync(Request(proposal), CancellationToken.None);

        Assert.Contains(result.Errors, error => error.Code == RiskRejectionCode.UnsupportedDecisionVersion.ToString());
    }

    [Theory]
    [InlineData(typeof(RiskAssessmentResult))]
    [InlineData(typeof(RiskAssessmentRequest))]
    [InlineData(typeof(IRiskEngine))]
    public void Risk_engine_assemblies_reference_no_ai_module(Type type)
    {
        var references = type.Assembly.GetReferencedAssemblies().Select(name => name.Name ?? string.Empty);

        Assert.DoesNotContain(references, name => name.StartsWith("TradeMind.AI.", StringComparison.Ordinal) && !name.StartsWith("TradeMind.AI.RiskEngine.", StringComparison.Ordinal));
    }

    [Fact]
    public void Trade_proposal_exposes_no_ai_type()
    {
        var types = typeof(TradeProposal).GetProperties().Select(property => property.PropertyType)
            .Concat(typeof(TradeProposal).GetConstructors().SelectMany(constructor => constructor.GetParameters()).Select(parameter => parameter.ParameterType))
            .Concat(typeof(TradeProposalTarget).GetProperties().Select(property => property.PropertyType))
            .Select(type => Nullable.GetUnderlyingType(type) ?? type)
            .Select(type => type.IsGenericType ? type.GetGenericArguments()[0] : type)
            .Distinct();

        Assert.All(types, type => Assert.False(
            type.Namespace is not null && type.Namespace.StartsWith("TradeMind.AI.", StringComparison.Ordinal) && type.Namespace != "TradeMind.AI.RiskEngine.Domain",
            $"{type.FullName} couples the trade proposal to an AI module."));
    }

    private static TradeProposal Proposal(Price entry, Price? stop, IReadOnlyCollection<Price> targets, TradeProposalDirection direction = TradeProposalDirection.Long, TradeProposalStatus status = TradeProposalStatus.Ready) =>
        new(Guid.NewGuid(), TradeProposalSource.Strategy, Guid.NewGuid(), RiskTestData.Instrument, RiskTestData.Timeframe, direction, status, entry, stop,
            targets.Select((price, index) => new TradeProposalTarget(price, index + 1)).ToArray());

    private static RiskAssessmentRequest Request(TradeProposal proposal) =>
        new(RiskAssessmentId.New(), proposal, RiskTestData.Profile(), RiskTestData.Account(), RiskTestData.Specification());
}
