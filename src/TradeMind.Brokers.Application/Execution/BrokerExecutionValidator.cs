using Microsoft.Extensions.Options;
using TradeMind.AI.RiskEngine.Domain;
using TradeMind.AI.TradingPlans.Domain;
using TradeMind.Brokers.Application.Abstractions;
using TradeMind.Brokers.Application.Options;
using TradeMind.Brokers.Application.LiveSafety;
using TradeMind.Brokers.Domain;
using TradeMind.Market.Abstractions;

namespace TradeMind.Brokers.Application.Execution;

public sealed class BrokerExecutionValidator(
    IBrokerAuthorizationPolicy authorizationPolicy,
    IBrokerClock clock,
    IOptions<BrokerOptions> options,
    ILiveTradingSafetyGate? liveSafetyGate = null,
    IRiskApprovalStore? approvalStore = null,
    IKillSwitchStore? killSwitchStore = null)
{
    public async Task<BrokerEligibilityResult> ValidateAsync(
        BrokerExecutionContext context,
        BrokerOrderExecutionCommand command,
        IBrokerConnector connector,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(connector);
        var request = command.Order;
        var authorization = authorizationPolicy.Evaluate(context, command.RequestedMode, "SubmitOrder");
        if (!authorization.IsAllowed) return Reject(authorization.Code, BrokerErrorCategory.Authorization, authorization.SafeReason!, context, request);
        if (!options.Value.Enabled) return Reject("BROKERS_DISABLED", BrokerErrorCategory.ConnectorUnavailable, "Broker execution is disabled.", context, request);
        if (!string.Equals(context.TenantId, request.TenantId, StringComparison.Ordinal)) return Reject("TENANT_MISMATCH", BrokerErrorCategory.TenantMismatch, "The request is outside the current tenant.", context, request);
        if (!string.Equals(context.ExecutionSessionId, request.ExecutionSessionId, StringComparison.Ordinal)) return Reject("EXECUTION_SESSION_MISMATCH", BrokerErrorCategory.Validation, "The request is outside the current execution session.", context, request);
        if (request.ActorId is not null && !string.Equals(context.ActorId, request.ActorId, StringComparison.Ordinal)) return Reject("ACTOR_MISMATCH", BrokerErrorCategory.Authorization, "The request actor does not match the authenticated actor.", context, request);
        if (options.Value.AllowedConnectors.Length > 0 && !options.Value.AllowedConnectors.Contains(request.ConnectorId.Value, StringComparer.Ordinal)) return Reject("CONNECTOR_NOT_ALLOWED", BrokerErrorCategory.Authorization, "The connector is not enabled for this deployment.", context, request);
        if (request.ConnectorId != connector.Descriptor.ConnectorId) return Reject("CONNECTOR_MISMATCH", BrokerErrorCategory.Validation, "The connector does not match the request.", context, request);
        if (connector.Descriptor.Mode != command.RequestedMode) return Reject("MODE_MISMATCH", BrokerErrorCategory.Validation, "The requested execution mode is not supported by this connector.", context, request);
        if (request.Quantity > options.Value.MaximumOrderQuantity) return Reject("MAXIMUM_QUANTITY", BrokerErrorCategory.InvalidQuantity, "The requested quantity exceeds the configured limit.", context, request);
        if (request.StopLoss is null) return Reject("STOP_LOSS_REQUIRED", BrokerErrorCategory.Validation, "A stop loss is required to open a position.", context, request);
        if (command.RequestedMode == BrokerExecutionMode.Live && !connector.Descriptor.SupportsLive) return Reject("LIVE_UNSUPPORTED", BrokerErrorCategory.UnsupportedCapability, "The connector does not support live trading.", context, request);
        if (command.RequestedMode == BrokerExecutionMode.Demo && !connector.Descriptor.SupportsDemo) return Reject("DEMO_UNSUPPORTED", BrokerErrorCategory.UnsupportedCapability, "The connector does not support demo trading.", context, request);
        var killSwitchRejection = await ValidateKillSwitchesAsync(context, request, cancellationToken).ConfigureAwait(false);
        if (killSwitchRejection is not null) return killSwitchRejection;

        RiskApproval? approval = null;
        if (options.Value.RequireTradingPlanAndRiskApproval)
        {
            // Spec 002: the approval is reloaded from the store by id; plan and risk objects supplied by the caller are ignored.
            if (!Guid.TryParse(request.TradingPlanId, out var planId) || !Guid.TryParse(request.RiskAssessmentId, out var riskAssessmentId))
                return Reject("PLAN_AND_RISK_REQUIRED", BrokerErrorCategory.Validation, "An approved trading plan and risk assessment are required.", context, request);
            if (approvalStore is null) return Reject("RISK_APPROVAL_STORE_UNAVAILABLE", BrokerErrorCategory.ConnectorUnavailable, "Risk approvals cannot be verified.", context, request);
            approval = await approvalStore.FindAsync(context.TenantId ?? string.Empty, riskAssessmentId, cancellationToken).ConfigureAwait(false);
            if (approval is null) return Reject("RISK_APPROVAL_NOT_FOUND", BrokerErrorCategory.Authorization, "No stored risk approval matches the order.", context, request);
            if (!approval.IsIntact()) return Reject("RISK_APPROVAL_TAMPERED", BrokerErrorCategory.Authorization, "The stored risk approval no longer matches its content hash.", context, request);
            if (approval.PlanId != planId || approval.PlanRiskAssessmentId != approval.RiskAssessmentId || approval.PlanDecisionId != approval.RiskDecisionId)
                return Reject("RISK_APPROVAL_MISMATCH", BrokerErrorCategory.Authorization, "The risk assessment does not belong to the trading plan and order.", context, request);
            if (approval.ConsumedBy is not null && !string.Equals(approval.ConsumedBy, RiskApproval.ConsumerKey(request), StringComparison.Ordinal))
                return Reject("RISK_APPROVAL_ALREADY_USED", BrokerErrorCategory.Authorization, "The risk approval was already used by another order.", context, request);
            if (!approval.IsPlanExecutable) return Reject("PLAN_NOT_ELIGIBLE", BrokerErrorCategory.Validation, "The trading plan is not eligible for broker execution.", context, request);
            if (approval.PlanExpiresAtUtc <= clock.UtcNow) return Reject("PLAN_EXPIRED", BrokerErrorCategory.Validation, "The trading plan has expired.", context, request);
            if (!approval.IsRiskApproved) return Reject("RISK_NOT_APPROVED", BrokerErrorCategory.Authorization, "The risk assessment is not approved for execution.", context, request);
            if (!string.Equals(approval.PlanInstrument, request.Instrument, StringComparison.OrdinalIgnoreCase)) return Reject("INSTRUMENT_MISMATCH", BrokerErrorCategory.Validation, "The request instrument does not match the trading plan.", context, request);
            var approvalRejection = ValidateRiskApproval(approval, request, context);
            if (approvalRejection is not null) return approvalRejection;
        }

        var accounts = await connector.GetAccountsAsync(context, cancellationToken).ConfigureAwait(false);
        var account = accounts.SingleOrDefault(item => item.AccountId == request.AccountId);
        if (account is null) return Reject("ACCOUNT_UNAVAILABLE", BrokerErrorCategory.AccountUnavailable, "The broker account is not available.", context, request);
        if (!account.TradingEnabled || account.ReadOnly || account.Status != BrokerAccountStatus.Active) return Reject("ACCOUNT_DISABLED", BrokerErrorCategory.Authorization, "The broker account is not enabled for trading.", context, request);
        if (account.Metadata.TryGetValue("tenant_id", out var accountTenant) && !string.Equals(accountTenant, context.TenantId, StringComparison.Ordinal)) return Reject("TENANT_MISMATCH", BrokerErrorCategory.TenantMismatch, "The broker account is outside the current tenant.", context, request);

        var instrument = await connector.GetInstrumentAsync(context, new BrokerInstrumentQuery(request.Instrument), cancellationToken).ConfigureAwait(false);
        if (instrument is null) return Reject("INSTRUMENT_UNAVAILABLE", BrokerErrorCategory.InstrumentUnavailable, "The broker instrument is not available.", context, request);
        if (instrument.MarketStatus != BrokerMarketStatus.Open) return Reject("MARKET_CLOSED", BrokerErrorCategory.MarketClosed, "The market is not open.", context, request);
        if (!instrument.SupportedOrderTypes.Contains(request.OrderType)) return Reject("ORDER_TYPE_UNSUPPORTED", BrokerErrorCategory.UnsupportedCapability, "The order type is not supported by the instrument.", context, request);
        if (!instrument.IsQuantityValid(request.Quantity)) return Reject("INVALID_QUANTITY", BrokerErrorCategory.InvalidQuantity, "The quantity does not satisfy the instrument rules.", context, request);
        var stopLossRejection = ValidateStopLoss(command, approval, request, instrument, context);
        if (stopLossRejection is not null) return stopLossRejection;
        var capability = request.OrderType switch
        {
            BrokerOrderType.Market => BrokerCapability.SubmitMarketOrders,
            BrokerOrderType.Limit => BrokerCapability.SubmitLimitOrders,
            BrokerOrderType.Stop or BrokerOrderType.StopLimit => BrokerCapability.SubmitStopOrders,
            _ => BrokerCapability.None
        };
        if (!connector.Descriptor.Capabilities.HasFlag(capability)) return Reject("UNSUPPORTED_CAPABILITY", BrokerErrorCategory.UnsupportedCapability, "The connector does not support this order operation.", context, request);
        if (request.StopLoss is not null && !connector.Descriptor.Capabilities.HasFlag(BrokerCapability.StopLoss)) return Reject("STOP_LOSS_UNSUPPORTED", BrokerErrorCategory.UnsupportedCapability, "Stop loss is not supported.", context, request);
        if (request.TakeProfits.Count > 0 && !connector.Descriptor.Capabilities.HasFlag(BrokerCapability.TakeProfit)) return Reject("TAKE_PROFIT_UNSUPPORTED", BrokerErrorCategory.UnsupportedCapability, "Take profit is not supported.", context, request);

        if (command.RequestedMode == BrokerExecutionMode.Live && liveSafetyGate is not null)
        {
            var liveDecision = await liveSafetyGate.EvaluateAsync(new LiveTradingSafetyRequest(
                context.TenantId!,
                connector.Descriptor.ConnectorId.Value,
                account.AccountId.Value,
                request.Instrument,
                request.ExecutionSessionId,
                allowLive: true,
                liveSafetyEnabled: true,
                account.Environment,
                connector.Descriptor.SupportsLive,
                account.Environment == BrokerEnvironment.Production,
                tenantAuthorized: true,
                actorAuthorized: context.HasPermission(BrokerPermissionNames.ExecuteLive),
                approval?.IsRiskApproved == true,
                approval?.IsPlanExecutable == true,
                workspaceClear: false,
                reconciliationClean: false,
                hasOrphanPositions: true,
                heartbeatFresh: false,
                brokerHealthy: false,
                idempotencyAvailable: true,
                distributedLockAvailable: false,
                operatorConfirmed: !string.IsNullOrWhiteSpace(context.ConfirmationToken),
                activationWindowValid: false,
                killSwitchDisabled: true,
                dualConfirmationComplete: false,
                drawdownWithinLimit: false,
                exposureWithinLimit: false,
                configurationEnvironment: "Production"), cancellationToken).ConfigureAwait(false);
            if (!liveDecision.IsAllowed)
            {
                var cause = liveDecision.Causes.FirstOrDefault();
                return Reject(cause?.Code ?? "LIVE_SAFETY_BLOCKED", BrokerErrorCategory.Authorization, cause?.Message ?? "Live execution is blocked by the independent safety gate.", context, request);
            }
        }

        return BrokerEligibilityResult.Success();
    }

    // Spec 005: every new order, demo or live, is blocked by any active kill switch on its scopes. Fails closed.
    private async Task<BrokerEligibilityResult?> ValidateKillSwitchesAsync(BrokerExecutionContext context, BrokerOrderRequest request, CancellationToken cancellationToken)
    {
        if (killSwitchStore is null) return Reject("KILL_SWITCH_UNAVAILABLE", BrokerErrorCategory.ConnectorUnavailable, "The kill switch state cannot be verified.", context, request);
        KillSwitchSnapshot? active = null;
        try
        {
            foreach (var key in KillSwitchKey.ForOrder(request.TenantId ?? context.TenantId, request.ConnectorId.Value, request.AccountId.Value, request.Instrument, request.ExecutionSessionId))
            {
                var snapshot = await killSwitchStore.GetAsync(key, cancellationToken).ConfigureAwait(false);
                if (snapshot.State == KillSwitchState.EmergencyStopped) { active = snapshot; break; }
                if (snapshot.State == KillSwitchState.Enabled) active ??= snapshot;
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return Reject("KILL_SWITCH_UNAVAILABLE", BrokerErrorCategory.ConnectorUnavailable, "The kill switch state cannot be verified.", context, request);
        }

        if (active is null) return null;
        return active.State == KillSwitchState.EmergencyStopped
            ? Reject("EMERGENCY_STOP_ACTIVE", BrokerErrorCategory.Authorization, $"Trading is emergency-stopped (scope: {active.Key.Scope}). Only an audited reactivation can resume it.", context, request)
            : Reject("KILL_SWITCH_ACTIVE", BrokerErrorCategory.Authorization, $"A kill switch is active (scope: {active.Key.Scope}).", context, request);
    }

    // Spec 002: the order may only carry what the risk engine approved, never more.
    private BrokerEligibilityResult? ValidateRiskApproval(RiskApproval approval, BrokerOrderRequest request, BrokerExecutionContext context)
    {
        if (approval.RiskCompletedAtUtc + TimeSpan.FromSeconds(options.Value.RiskApprovalTtlSeconds) <= clock.UtcNow)
            return Reject("RISK_APPROVAL_EXPIRED", BrokerErrorCategory.Authorization, "The risk approval is older than the allowed validity period.", context, request);
        if (!string.Equals(approval.RiskInstrument, request.Instrument, StringComparison.OrdinalIgnoreCase)) return Reject("PLAN_MISMATCH", BrokerErrorCategory.Validation, "The order differs from the approval (field: instrument).", context, request);
        if (approval.PlanSide != request.Side) return Reject("PLAN_MISMATCH", BrokerErrorCategory.Validation, "The order differs from the approval (field: side).", context, request);
        if (approval.ApprovedQuantity is not { } approvedQuantity || approvedQuantity <= 0 || approval.ApprovedStop is not { } approvedStop || approval.ApprovedEntry is null)
            return Reject("RISK_APPROVAL_INCOMPLETE", BrokerErrorCategory.Authorization, "The risk approval carries no approved quantity or stop.", context, request);
        if (approval.StopSide != request.Side) return Reject("PLAN_MISMATCH", BrokerErrorCategory.Validation, "The order differs from the approval (field: side).", context, request);
        if (request.Quantity > approvedQuantity)
            return Reject("QUANTITY_EXCEEDS_RISK_APPROVAL", BrokerErrorCategory.InvalidQuantity, "The quantity exceeds the quantity approved by the risk engine.", context, request);
        var stopLoss = request.StopLoss!.Value;
        var widerThanApproved = request.Side == BrokerOrderSide.Buy ? stopLoss < approvedStop : stopLoss > approvedStop;
        if (widerThanApproved) return Reject("STOP_LOSS_MISMATCH", BrokerErrorCategory.Validation, "The stop loss is further away than the stop approved by the risk engine.", context, request);
        return null;
    }

    private BrokerEligibilityResult? ValidateStopLoss(BrokerOrderExecutionCommand command, RiskApproval? approval, BrokerOrderRequest request, BrokerInstrumentSpecification instrument, BrokerExecutionContext context)
    {
        var stopLoss = request.StopLoss!.Value;
        var reference = ResolveReferencePrice(command, approval, request);
        if (reference is not { } referencePrice) return Reject("REFERENCE_PRICE_UNAVAILABLE", BrokerErrorCategory.Validation, "No reference price is available to validate the stop loss.", context, request);
        var wrongSide = request.Side == BrokerOrderSide.Buy ? stopLoss >= referencePrice : stopLoss <= referencePrice;
        if (wrongSide) return Reject("STOP_LOSS_WRONG_SIDE", BrokerErrorCategory.Validation, "The stop loss is on the wrong side of the reference price.", context, request);
        if (Math.Abs(referencePrice - stopLoss) < instrument.MinimumStopDistance) return Reject("STOP_LOSS_TOO_CLOSE", BrokerErrorCategory.Validation, "The stop loss is closer than the broker minimum stop distance.", context, request);
        return null;
    }

    // Market orders have no requested price; until a broker quote contract exists, the entry approved by the risk engine is the reference.
    // When approvals are required, only the stored approval is trusted.
    private decimal? ResolveReferencePrice(BrokerOrderExecutionCommand command, RiskApproval? approval, BrokerOrderRequest request) => request.OrderType switch
    {
        BrokerOrderType.Limit => request.RequestedPrice,
        BrokerOrderType.Stop or BrokerOrderType.StopLimit => request.StopPrice,
        _ => options.Value.RequireTradingPlanAndRiskApproval ? approval?.ApprovedEntry : command.RiskAssessment?.StopDistance?.Entry.Value
    };

    private BrokerEligibilityResult Reject(string code, BrokerErrorCategory category, string message, BrokerExecutionContext context, BrokerOrderRequest request) =>
        BrokerEligibilityResult.Reject(new BrokerError(code, category, message, false, false, null, new BrokerTraceReference(context.CorrelationId, null, request.ExecutionSessionId), clock.UtcNow));
}
